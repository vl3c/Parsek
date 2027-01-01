using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What OnLoad should do with the captured fresh-launch UT used as the editor-revert
    /// orphan-prune boundary. See <see cref="ParsekScenario.DecideFreshLaunchUtAction"/>.
    /// </summary>
    internal enum FreshLaunchUtAction
    {
        /// <summary>Leave the captured UT untouched (revert load, non-flight load).</summary>
        Leave,
        /// <summary>Capture loadedUT as the launch instant (fresh launch from editor).</summary>
        Capture,
        /// <summary>Clear the captured UT (non-fresh flight load, e.g. quickload-resume).</summary>
        Clear,
    }

    /// <summary>
    /// ScenarioModule that persists committed recordings to save games.
    /// Handles OnSave/OnLoad to serialize trajectory data into ConfigNodes.
    /// Also manages crew reservation for deferred vessel spawns.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames,
        GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public partial class ParsekScenario : ScenarioModule
    {
        internal const string RewindSpawnSuppressionReasonSameRecording = "same-recording";
        internal const string RewindSpawnSuppressionReasonSameTreeFutureRecording = "same-tree-future-recording";

        private const double RewindSpawnSuppressionUTEpsilon = 1e-3;
        private const double ChainPredecessorRepairUTEpsilon = 1e-3;

        private GameStateRecorder stateRecorder;

        // These collections are persistence-only in Phase 1. Behavior wiring (RP
        // creation, reap, session lifecycle, merge journal finisher) lands in
        // later phases; Phase 1 only guarantees OnSave/OnLoad round-trip and
        // the empty-default on pre-feature saves.
        public List<RewindPoint> RewindPoints = new List<RewindPoint>();
        public List<RecordingSupersedeRelation> RecordingSupersedes = new List<RecordingSupersedeRelation>();
        public List<RecordingRewindRetirement> RecordingRewindRetirements = new List<RecordingRewindRetirement>();
        public List<LedgerTombstone> LedgerTombstones = new List<LedgerTombstone>();

        /// <summary>
        /// The contexts of the rewind points whose one-frame-deferred quicksave coroutine runs
        /// on this instance (<see cref="RewindPointAuthor.RegisterPendingWrite"/>). Not
        /// persisted: it dies with this instance, as the coroutines do. Null until the first
        /// rewind point of this instance.
        /// </summary>
        internal List<RewindPointAuthorContext> PendingRewindPointWrites;

        /// <summary>Singleton; non-null only during an active re-fly session.</summary>
        public ReFlySessionMarker ActiveReFlySessionMarker;

        /// <summary>Singleton; non-null only while an in-game test batch is in
        /// progress. Persisted into persistent.sfs so a mid-batch crash leaves it on
        /// disk for the next OnLoad crash-reconcile finisher. See
        /// <see cref="TestBatchMarker"/> and <see cref="RunTestBatchCrashReconcile"/>.</summary>
        public TestBatchMarker ActiveTestBatchMarker;

        /// <summary>
        /// [M-A3 correction G3] Read-only observable for the H1 autorun settle gate:
        /// true from the moment a crash-reconcile schedules its deferred real reload
        /// (set on the reloadable branch of <see cref="RunTestBatchCrashReconcileCore"/>)
        /// until that reload completes (cleared at the end of
        /// <see cref="DeferredReloadAfterTestBatchCrashReconcile"/>). H1 holds fire
        /// while this is true so an autorun batch never captures its baseline against a
        /// half-reverted save. Static so the DDOL TestRunnerShortcut addon can read it
        /// across the reconcile reload; a failed reload deliberately leaves it set (the
        /// reconcile did not complete, so H1 correctly keeps waiting). The flag only
        /// EXPOSES existing in-flight state; it changes no crash-reconcile behavior.
        /// </summary>
        internal static bool CrashReconcileInProgress { get; private set; }

        /// <summary>Singleton; non-null only during a staged-commit merge.</summary>
        public MergeJournal ActiveMergeJournal;

        // ---------------------------------------------------------------------
        // Switch-segment auto-record (segment-scoped Fly / Switch-To). Phase A.3
        // wires only the storage + serialization; arming sites (Harmony patches
        // in Phase B) and consume sites (Phase C) land later. See
        // docs/dev/plans/segment-scoped-switch-fly-autorecord.md.
        // ---------------------------------------------------------------------

        private StockActionIntentMarker activeStockActionIntent;
        private SwitchSegmentSession activeSwitchSegmentSession;

        // Phase 2 (Rewind-to-Staging): state-version counters consumed by
        // <see cref="EffectiveState"/> to invalidate ERS/ELS caches. Production
        // code bumps these whenever <see cref="RecordingSupersedes"/>,
        // <see cref="RecordingRewindRetirements"/>, or <see cref="LedgerTombstones"/> mutate; the OnLoad path bumps on load
        // (every load invalidates caches). Public field so test helpers can
        // read the counter value for cache-invalidation assertions.
        public int SupersedeStateVersion;
        public int TombstoneStateVersion;

        /// <summary>
        /// Bumps <see cref="SupersedeStateVersion"/>. Called by any code path
        /// that adds / removes / clears entries in <see cref="RecordingSupersedes"/>
        /// or <see cref="RecordingRewindRetirements"/>
        /// so <see cref="EffectiveState.ComputeERS"/> knows to rebuild.
        ///
        /// <para>
        /// Also triggers <see cref="RouteStore.RevalidateSources"/> so route
        /// statuses cannot drift mid-session: every ERS-invalidating bump
        /// implicitly drives route revalidation. The dispatch evaluator's
        /// defensive <c>RouteHasValidSourcesInErs</c> gate would still block
        /// incorrect dispatches if this call were missing — but the UI route
        /// panel would show stale Active / InTransit until save/load. New
        /// callers of <c>BumpSupersedeStateVersion</c> get route reactivity
        /// for free; <see cref="ComputeERS"/> recursion is impossible because
        /// <see cref="RouteStore.RevalidateSources"/> never bumps the version
        /// counter.
        /// </para>
        /// <para>
        /// <paramref name="routeLiveEmitUT"/> (route-timeline events): the
        /// caller-gated live UT for the revalidation pass's auto-pause /
        /// auto-resume ledger markers. The default (-1) keeps the pass silent
        /// (no ledger row), which every load-context and bookkeeping bump site
        /// must use; only a confirmed-live bump (currently the re-fly supersede
        /// commit in <c>SupersedeCommit.FlipMergeStateAndClearTransient</c>)
        /// resolves the UT defensively and passes it so the auto-flip lands on
        /// the timeline. See <see cref="RouteStore.RevalidateSources(string, double)"/>.
        /// </para>
        /// </summary>
        public void BumpSupersedeStateVersion(double routeLiveEmitUT = -1.0)
        {
            unchecked { SupersedeStateVersion++; }

            // Route subsystem reactivity: every ERS-invalidating bump must
            // trigger route revalidation so cached Route.Status doesn't lie
            // until next OnLoad. Wrapped in try/catch so a route-side bug
            // cannot crash the bump path — supersede / retirement bookkeeping
            // is load-bearing for many subsystems.
            try
            {
                RouteStore.RevalidateSources("SupersedeStateVersion-bump", routeLiveEmitUT);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Route",
                    $"RevalidateSources from BumpSupersedeStateVersion threw " +
                    $"{ex.GetType().Name}: {ex.Message}; route statuses may be stale until next OnLoad");
            }
        }

        // Route-timeline events: true while ParsekScenario.OnLoad is on the
        // stack (set/cleared with try/finally). Static because the live-bump
        // helper below may be reached through static seams during load.
        private static bool onLoadInProgress;

        /// <summary>True while <see cref="OnLoad"/> is executing (route-marker load guard).</summary>
        internal static bool IsOnLoadInProgress => onLoadInProgress;

        /// <summary>Test seam for the OnLoad route-marker guard. Tests must reset to false in Dispose.</summary>
        internal static void SetOnLoadInProgressForTesting(bool value)
        {
            onLoadInProgress = value;
        }

        /// <summary>
        /// LIVE variant of <see cref="BumpSupersedeStateVersion(double)"/> for
        /// player-driven ERS mutations (re-fly merge commit, tree discard,
        /// revert/discard handlers, unfinished-flight seal/stash): resolves the
        /// live UT defensively and passes it so the revalidation pass can stamp
        /// auto-pause / auto-resume route-timeline markers. Central load guard:
        /// while <see cref="OnLoad"/> is on the stack the resolved UT is forced
        /// to -1 (silent), so a live site that turns out to be reachable from a
        /// load path can never write a ledger row from load context - on a
        /// scene-change load Planetarium reports a stale nonzero UT, so the UT
        /// resolution alone is not a sufficient guard. Any flip silenced this
        /// way is repaired by the catch-up net on the next genuinely-live pass
        /// (<c>RouteStore.AutoResumeCatchUpReason</c>).
        /// </summary>
        public void BumpSupersedeStateVersionLive()
        {
            BumpSupersedeStateVersion(TryResolveLiveUniversalTimeForRouteMarkers());
        }

        /// <summary>
        /// Defensive live-UT read for route-timeline marker emission: -1 while
        /// OnLoad is in progress or when Planetarium is unavailable (off-Unity
        /// test context), the live UT otherwise. -1 keeps the revalidation
        /// pass silent (the OnLoad shape).
        /// </summary>
        internal static double TryResolveLiveUniversalTimeForRouteMarkers()
        {
            if (onLoadInProgress)
                return -1.0;
            try
            {
                return Planetarium.GetUniversalTime();
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose("Route",
                    $"BumpSupersedeStateVersionLive: live UT resolution threw {ex.GetType().Name}; " +
                    "revalidation runs without timeline markers");
                return -1.0;
            }
        }

        /// <summary>
        /// Bumps <see cref="TombstoneStateVersion"/>. Called by any code path
        /// that adds / removes / clears entries in <see cref="LedgerTombstones"/>
        /// so <see cref="EffectiveState.ComputeELS"/> knows to rebuild.
        /// </summary>
        public void BumpTombstoneStateVersion()
        {
            unchecked { TombstoneStateVersion++; }
        }

        // Phase 2 (Rewind-to-Staging): static accessor for the live scenario
        // module. EffectiveState reads <see cref="RecordingSupersedes"/>,
        // <see cref="RecordingRewindRetirements"/>, <see cref="LedgerTombstones"/>, and <see cref="ActiveReFlySessionMarker"/>
        // through this field. Maintained by OnAwake / OnDestroy so the value
        // tracks whichever ScenarioModule KSP currently owns.
        private static ParsekScenario s_instance;

        /// <summary>
        /// Live scenario module instance (if any). Null outside FLIGHT / KSC /
        /// tracking-station, or during early initialization before
        /// <see cref="OnAwake"/> fires. Consumers must null-check.
        /// </summary>
        public static ParsekScenario Instance => s_instance;

        /// <summary>What kind of load this instance came from; null before its OnLoad knows.</summary>
        internal LoadKind? LoadedAs { get; private set; }

        /// <summary>Clears the <see cref="Instance"/> back-reference. Unit tests only.</summary>
        internal static void ResetInstanceForTesting()
        {
            s_instance = null;
            CurrentTimelineUTProviderForTesting = null;
            currentFlightLaunchUT = double.NaN;
            flightEntryLedgerActionIds = null;
            prelaunchEntryLedgerActionIds = null;
            freshLaunchEntryPending = false;
            lastLoadDroppedRecordingIds = null;
            pendingFreshRecordingAfterDiscard = null;
            SessionEndWorldForTesting = null;
        }

        internal static Func<double> CurrentTimelineUTProviderForTesting;

        internal static void SetCachedAutoMergeForTesting(bool value)
        {
            cachedAutoMerge = value;
        }

        /// <summary>
        /// Installs a test fixture as <see cref="Instance"/>. Unit tests that
        /// exercise <see cref="EffectiveState"/> use this to inject a scenario
        /// carrying the supersede / tombstone / marker state without needing
        /// the full KSP ScenarioModule lifecycle.
        /// </summary>
        internal static void SetInstanceForTesting(ParsekScenario scenario)
        {
            s_instance = scenario;
        }


        // Vessel switch detection: FLIGHT→FLIGHT transitions from vessel switching
        // are NOT reverts and must not trigger orphan strip/cleanup.
        //
        // The flag is set by <see cref="OnVesselSwitching"/> from KSP's
        // <c>onVesselSwitching</c> GameEvent, which fires on EVERY vessel focus
        // change — including EVAs that stay in the same scene. Tracking-station-
        // style vessel switches trigger a FLIGHT→FLIGHT scene reload within 1-2
        // frames of the event, so the flag's truth at scene-load time correctly
        // identifies those. EVA events, by contrast, set the flag and then
        // leave it sticky for thousands of frames until the next unrelated
        // scene change (quickload, revert, etc.) — at which point the stale
        // flag mis-identifies the quickload as a vessel switch and routes the
        // pending-Limbo tree into FinalizeLimboForRevert instead of the
        // restore-and-resume path. Observed 2026-04-09 playtest (PR #164).
        //
        // Staleness check: capture the frame count on set. In OnLoad, consider
        // the flag "fresh" only if it was set within the last few frames (the
        // maximum between onVesselSwitching and OnLoad for a legitimate
        // tracking-station reload is small — the scene reload is dispatched
        // immediately after the switching event). A stale flag (many frames
        // old, typical of EVA leakage) is ignored.
        private static bool vesselSwitchPending;
        private static int vesselSwitchPendingFrame = -1;

        // FRESH-LAUNCH-JOINS-RESTORED-COMMITTED-TREE: KSP fires onVesselSwitching for the
        // scene's INITIAL focus while a flight scene is still starting up (after OnLoad,
        // before onFlightReady; from=null on a cold boot, from=the previous scene's
        // vessel after a FLIGHT->FLIGHT reload). That event is not a player switch, but
        // it used to arm vesselSwitchPending, so any FLIGHT->FLIGHT scene change within
        // VesselSwitchPendingMaxAgeFrames of scene entry (a mod-driven launch from
        // FLIGHT, an F9 spam) read as a tracking-station switch. The flag now arms only
        // once the current flight scene has reached onFlightReady. Cleared at every
        // OnLoad (which runs before the new scene's initial focus); set by
        // ParsekFlight.OnFlightReady.
        private static bool flightSceneReadyForVesselSwitchFlag;

        /// <summary>
        /// Maximum age (in frames) for <see cref="vesselSwitchPending"/> to be
        /// considered "fresh" in OnLoad. Tracking-station vessel switches
        /// dispatch the scene reload in the same or next frame, so a tight cap
        /// covers the scene-load duration without letting older EVA flag
        /// leakage through. Lowered from 300 to 60 in the Bug A fix: at low
        /// render FPS (~12 fps under loaded KSC), a 24-second EVA walk only
        /// advances ~288 frames and slipped under the old 300-frame cap,
        /// mis-classifying an EVA-then-F9 sequence as a fresh vessel switch.
        /// The tighter cap is the primary defense; <see cref="lastSceneChangeRequestedUT"/>
        /// UT-backwards detection is the secondary defense.
        /// </summary>
        internal const int VesselSwitchPendingMaxAgeFrames = 60;

        /// <summary>
        /// UT captured in <see cref="ParsekFlight.OnSceneChangeRequested"/> just
        /// before the scene tears down. Compared against <c>Planetarium.GetUniversalTime()</c>
        /// in OnLoad — if the loaded UT is strictly less, the player F5/F9
        /// quickloaded (or reverted) and any pending/limbo recording stashed
        /// during this transition must be discarded, regardless of the
        /// vessel-switch flag state. <c>-1.0</c> = unset / already consumed.
        /// Bug A (2026-04-09 playtest).
        /// </summary>
        private static double lastSceneChangeRequestedUT = -1.0;

        /// <summary>
        /// UT at which the current flight launched, captured when OnLoad enters a FLIGHT scene
        /// via a fresh launch (NEW_FROM_FILE / NEW_FROM_CRAFT_NODE) where <c>loadedUT</c> is the
        /// launch instant. This is the launch-boundary the editor-revert orphan prune uses,
        /// independent of launch site (KSC pad/runway, Making History Desert/Woomerang) and game
        /// mode, unlike the vessel's <c>launchTime</c>/<c>missionTime</c> (KSP churns them during
        /// PRELAUNCH) or a VesselRollout ledger action (not recorded at Making History alt sites).
        /// Cleared to NaN on a non-fresh flight load (quickload-resume) so a stale value can't
        /// over-prune. <c>NaN</c> = not captured this session.
        /// </summary>
        private static double currentFlightLaunchUT = double.NaN;

        /// <summary>
        /// Epsilon for the UT-backwards quickload signal. A single physics
        /// tick is 0.02 s; 0.1 s is 5 ticks of slack — large enough to ignore
        /// any legitimate sub-tick rounding, small enough to fire for any
        /// real quickload (which regresses UT by seconds at minimum).
        /// </summary>
        internal const double UtBackwardsEpsilon = 0.1;

        public override void OnAwake()
        {
            base.OnAwake();
            // Phase 2 (Rewind-to-Staging): publish the live scenario module so
            // EffectiveState can read RecordingSupersedes / LedgerTombstones /
            // ActiveReFlySessionMarker through <see cref="Instance"/>. OnAwake
            // fires before OnLoad, so the Instance is available throughout the
            // load path.
            // A predecessor still registered here was not torn down before this instance woke:
            // take the in-session handoff from it now (its OnDestroy will no longer be Instance).
            var predecessor = s_instance;
            if (!ReferenceEquals(predecessor, null) && !ReferenceEquals(predecessor, this))
            {
                try
                {
                    predecessor.CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnAwake);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(InSessionStagedStateHandoff.Tag,
                        $"Staged-list handoff capture from the predecessor threw in OnAwake: {ex.GetType().Name}: {ex.Message}");
                }
            }
            s_instance = this;

            // Drawdown-guard signal 5 fail-safe (MINOR-A, plan §3.2): clear the deferred
            // rewind-resource-adjustment flag here, NOT on onGameSceneSwitchRequested.
            // OnAwake of this fresh instance runs only after the previous (SPACECENTER)
            // ParsekScenario instance and its ApplyRewindResourceAdjustment coroutine were
            // destroyed, so old and new hosts never coexist - it cannot race a live
            // coroutine's ~2s singleton wait, and it runs BEFORE this instance's own OnLoad
            // so it never clears a flag the same instance is about to set. If the coroutine
            // completed normally the finally already cleared the flag (no-op here); if the
            // host was destroyed mid-wait the deferred patch never fired (nothing to
            // mis-guard) and this clears the stranded flag before any new-scene recalc reads
            // it. EndRewindResourceAdjustment is idempotent.
            RewindContext.EndRewindResourceAdjustment();

            // The Hack Gravity cheat is refused in a Parsek game (owner ruling 2026-12-07): a
            // hack made in a game Parsek leaves alone (it is session-wide, never saved) is put
            // back to factor 1 before this game's first physics frame.
            if (!ParsekGameModeGate.CheckInert("ParsekScenario.OnAwake"))
                GravityHackDetector.RestoreActiveHack("ParsekScenario.OnAwake");
        }

        /// <summary>
        /// UT at which the last <see cref="RouteOrchestrator.Tick(double)"/>
        /// fired. Sentinel <c>-1.0</c> means "no tick yet this session" — the
        /// first Update merely seeds the accumulator and skips the tick body
        /// so the very first tick does not see a zero-length delta. Advanced by
        /// <see cref="RouteTickClock.Advance"/>, which also re-seeds it when the
        /// clock moves behind it.
        /// </summary>
        private double lastRouteTickUT = -1.0;

        /// <summary>
        /// Unity MonoBehaviour Update hook driven by the live ScenarioModule.
        /// Drives the route dispatch orchestrator at the cadence defined by
        /// <see cref="RouteOrchestrator.CurrentTickIntervalSec"/> (one second of game time,
        /// every Update while a catch-up backlog is open). UT-delta accumulator
        /// (not wall-clock) so time warp is respected — at 10000x the route
        /// system sees one Tick per ~100ms wall-clock instead of one per
        /// 10000s game time. Exceptions from the tick body are caught and
        /// logged so a transient KSP-state error cannot kill the scenario
        /// module.
        /// </summary>
        private void Update()
        {
            // Mission Rewatch (design-mission-rewatch.md 4): the Rewinding wait, the Entering
            // watchdog and the visit's flight notices, in every game scene.
            try
            {
                RewatchSession.Tick();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("Rewatch", "tick-threw", "Tick threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }
            // The warp to a supply route's next run (the route detail's "Warp to next...").
            try
            {
                RouteRunWarp.Tick(this);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(RouteRunWarp.Tag, "tick-threw",
                    "Tick threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }
            // The teleport test mode (design-teleport-test-mode.md 4): the confirmed entry and
            // the one replay after the entry reload, which runs while Parsek is inert.
            try
            {
                CheatTeleportTestMode.Tick(CheatTeleportTestMode.HasPendingConfirm
                    ? ReadTeleportEntryFacts()
                    : default(TeleportEntryFacts));
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(CheatTeleportTestMode.Tag, "tick-threw",
                    "Tick threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }
            if (Planetarium.fetch == null)
                return;
            // S9 game-mode gate: no route dispatch in an inert game (the static RouteStore
            // may still hold the previously loaded career's routes).
            if (ParsekGameModeGate.IsInertForCurrentGame)
                return;

            double currentUT;
            try
            {
                currentUT = Planetarium.GetUniversalTime();
            }
            catch (Exception ex)
            {
                // Defensive: Planetarium.GetUniversalTime() can throw during
                // very early load / scene teardown. A single skipped tick is
                // benign — the next Update reseeds the accumulator.
                ParsekLog.Verbose("Route",
                    $"Update: Planetarium.GetUniversalTime threw {ex.GetType().Name}: {ex.Message}; skipping tick");
                return;
            }

            ReleaseDueRescuePods(currentUT);

            // Restored-world reconcile (todo REWIND-RESTORED-WORLD-PHASE-3): register the stock
            // ground-science clusters of stations Parsek spawned, and the crew audit.
            try
            {
                float realtimeNow = ReadUnityRealtimeSinceStartupCore();
                GroundScienceClusterRestore.Tick(currentUT, realtimeNow);
                KerbalOccupancyAudit.TickAfterRestoredWorldLoad(realtimeNow, ReadLiveVesselCrewForOccupancyAuditCore,
                    ReadAssignedKerbalNamesForOccupancyAuditCore);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("RestoredWorld", "tick-threw",
                    "Restored-world tick threw " + ex.GetType().Name + ": " + ex.Message, 5.0);
            }

            // Other mods' own progress (a SCANsat map) back on its dates; never throws.
            ModProgressKeeper.Tick(currentUT, ReadUnityRealtimeSinceStartupCore());

            // Where BonVoyage drives the unloaded ships; never throws.
            BonVoyageBridge.Tick(ReadUnityRealtimeSinceStartupCore());

            // One static read per frame; the fallback runs only when an OnLoad commit left its
            // KSP patch to a load walk that did not run (ONLOAD-COMMIT-WALK-PATCHES-THE-FUTURE).
            if (LedgerOrchestrator.IsLoadCommitPatchOwed)
                TryPayOwedLoadCommitPatch(currentUT);

            // Seeds on the first Update and re-seeds when the clock is behind the baseline (the
            // go-back rewind moves the UT back after this instance's first Update).
            // The interval is 0 while a route catch-up backlog is open (a tick's budget carried
            // owed runs over), so the backlog drains every Update instead of once per game second.
            if (RouteTickClock.Advance(ref lastRouteTickUT, currentUT, RouteOrchestrator.CurrentTickIntervalSec)
                != RouteTickClockStep.Tick)
                return;

            try
            {
                RouteOrchestrator.SetClockRate(ReadClockRateCore());
                RouteOrchestrator.Tick(currentUT);
            }
            catch (Exception ex)
            {
                ParsekLog.Error("Route",
                    $"RouteOrchestrator.Tick(currentUT) threw {ex.GetType().Name}: {ex.Message}");
            }

            // (Removed) The commit-time "Create Supply Route?" modal and its
            // deferred cross-scene retry are gone. Eligible Supply Runs now
            // surface as derived candidates in the Logistics window (see
            // RouteCandidateFinder), so route creation no longer interrupts
            // gameplay with a popup.
        }

        /// <summary>
        /// Step of <see cref="OnSave"/> "safety-net": warns when HighLogic.SaveFolder no longer
        /// names the save this scenario loaded (file writes would target another save directory).
        /// </summary>
        internal void OnSavePhaseWarnOnSaveFolderMismatch()
        {
            string currentSaveFolder = HighLogic.SaveFolder;
            if (IsSaveFolderMismatch(scenarioSaveFolder, currentSaveFolder))
            {
                ParsekLog.Warn("Scenario",
                    $"OnSave: save folder mismatch — loaded for '{scenarioSaveFolder}' " +
                    $"but current is '{currentSaveFolder}'. Data may write to wrong save directory.");
            }
        }

        /// <summary>
        /// Step of <see cref="OnSave"/> "clear-nodes": adds to <paramref name="dirtyCount"/> the
        /// committed recordings and committed-tree recordings whose sidecar files are dirty, read
        /// before the recording save clears the flag.
        /// </summary>
        internal static void OnSavePhaseCountDirtyRecordings(IReadOnlyList<Recording> recordings, ref int dirtyCount)
        {
            for (int i = 0; i < recordings.Count; i++)
            {
                if (recordings[i].FilesDirty)
                    dirtyCount++;
            }
            var committedTrees = RecordingStore.CommittedTrees;
            for (int t = 0; t < committedTrees.Count; t++)
            {
                foreach (var rec in committedTrees[t].Recordings.Values)
                {
                    if (rec.FilesDirty)
                        dirtyCount++;
                }
            }
        }

        public override void OnSave(ConfigNode node)
        {
            // S9 game-mode gate: an inert game writes back exactly what it loaded (no
            // recordings, sidecars, ledger or settings writes), so a mission or scenario
            // save round-trips any Parsek node it carries unchanged.
            bool gateInert = ParsekGameModeGate.CheckInert("ParsekScenario.OnSave");
            if (DecideOnSaveRoute(gateInert, timelineAtLoad) == OnSaveRoute.InertPassthrough)
            {
                if (!gateInert)
                    ParsekLog.Info("Scenario",
                        "OnSave: this instance loaded off the Parsek timeline and the off state was cleared since"
                        + " (main menu): writing the marked node it loaded, never the timeline in memory");
                try
                {
                    WriteInertGameModeNode(node);
                }
                finally
                {
                    StripGhostMapVesselsFailClosed(
                        HighLogic.CurrentGame?.flightState, "OnSave(inert)", "inert-node", phasesCompleted: true);
                }
                return;
            }

            // The folder is put back and this memory is the rewatch's rewound world: stock's
            // Game.Updated() alone reaches here, and the body writes recordings and sidecars.
            if (RewatchHooks.CallRefusesSaves())
            {
                ParsekLog.InfoRateLimited("Rewatch", "scenario-save-refused",
                    "Parsek's part of a save skipped state=Returning: the save folder is already put back", 5.0);
                return;
            }

            var sw = Stopwatch.StartNew();
            int recordingCount = 0;
            int dirtyCount = 0;
            string savePhase = "entry";
            bool phasesCompleted = false;
            try
            {
                RecorderStateLog.RecState("OnSave:pre", CaptureScenarioRecorderState());
                savePhase = "safety-net";
                SafetyNetAutoCommitPending();

                // A just-spawned miner whose drills stock switched off before it settled.
                SpawnedHarvesterRestore.CarryIntoSavedFlightState("OnSave");

                // Before the ledger is written: this save holds the mod's progress up to now.
                ModProgressKeeper.Flush("save");
                // The same for the parts a recorded ship has just lost.
                FlushRecordedShipDamage("save");

                // Diagnostic: detect if HighLogic.SaveFolder changed since this scenario loaded.
                // Under normal KSP flow OnSave fires before the folder changes, but if it doesn't,
                // file writes (SaveRecordingFiles, GameStateStore, MilestoneStore) would target
                // the wrong save directory.
                OnSavePhaseWarnOnSaveFolderMismatch();

                // Clear any existing recording nodes
                savePhase = "clear-nodes";
                node.RemoveNodes("RECORDING");

                var recordings = RecordingStore.CommittedRecordings;
                recordingCount = recordings.Count;
                ParsekLog.Info("Scenario", $"OnSave: saving {recordings.Count} committed recordings");

                // Count dirty recordings before save (SaveRecordingFiles clears FilesDirty)
                OnSavePhaseCountDirtyRecordings(recordings, ref dirtyCount);

                savePhase = "recordings";
                SaveTreeRecordings(node);
                savePhase = "missions";
                MissionStore.Save(node);
                savePhase = "vessel-names";
                VesselNameStore.Save(node);
                // Data-loss guard: if the committed store is empty because the tree/mission load
                // did not complete (committedTreeStateLoaded==false) while stranded sidecars remain
                // on disk, preserve the on-disk save's committed trees + missions instead of
                // hollowing the .sfs. Runs AFTER the mission write so it restores both surfaces here.
                savePhase = "preserve-tree-state-guard";
                PreserveRecordingStateIfLoadFault(node);
                savePhase = "game-state";
                PersistGameStateAndMilestones(node);
                // Rewind-to-Staging Phase 1 (design sections 5.1-5.9). Persistence
                // only in Phase 1; no behavior wired to these collections yet.
                savePhase = "refly-state-persist";
                SaveRewindStagingState(node);

                // Supply routes (design §4.7). RouteStore strips any pre-existing
                // ROUTES wrapper before writing so stale entries from a prior save
                // cannot leak through. Empty store writes nothing.
                savePhase = "routes";
                RouteStore.SaveRoutesTo(node);

                // The drawdown guard's stock pool reference (committed-value rule plan 2.4):
                // saved in the same .sfs as the live pools it describes.
                savePhase = "stock-pool-reference";
                StockPoolReference.SaveTo(node);

                // The ledger held-through UT, saved with the world whose rows it holds; dropped
                // first when the clock has passed it (the clock is trusted outside OnLoad and a
                // rewind's pending UT adjustment).
                savePhase = "ledger-held-window";
                SaveLedgerHeldWindow(node);

                // The vessels the last plain rewind held back, with their rewind-time copies
                // (rewind design 10.13).
                savePhase = "rewind-vessel-holds";
                RewindVesselHold.SaveInto(node);

                // The replay-scope latch (BUG-B), so a load of this save draws and relays every
                // ghost that replays at its UT (archived todo REPLAY-SCOPE-LOST-ON-SAVE-LOAD).
                savePhase = "playback-replay-scope";
                PlaybackScopeTracker.SaveInto(node);

                // The flags the player removed, so no replay of this save plants them again
                // (todo LOOP-REPLAY-REPLANTS-REMOVED-FLAG).
                savePhase = "removed-replay-flags";
                RemovedReplayFlags.SaveInto(node);

                // The ships bases built, so one first flown after the game was closed still finds
                // the base that paid for it (todo USI-KONSTRUCTION-AND-MKS).
                savePhase = "shipyard-builds";
                ShipyardBuilds.SaveInto(node);

                // What ships drove while unloaded, until a recording shows it (BonVoyage).
                savePhase = "away-drives";
                SaveAwayDrives(node);

                // When unrecorded vessels left the world, so a later rewind never pays one twice
                // (todo REWIND-RESTORED-WORLD-PHASE-3 part B).
                savePhase = "unrecorded-departures";
                UnrecordedDepartures.SaveInto(node);

                // The kerbals and station progress a restored world still needs in a later scene.
                savePhase = "restored-world-carry";
                RestoredWorldCarry.SaveInto(node);

                // The rescues whose stranded vessel waits for the next Space Center or Tracking
                // Station visit (todo CONTRACT-REBUILD-SKIPS-ACCEPT-WORLD-EFFECTS).
                savePhase = "rescue-accept-deferrals";
                RescueAcceptDeferrals.SaveInto(node);

                // The ship of each alarm kept across a rewind (AlarmShipLinks).
                savePhase = "alarm-ships";
                AlarmShipLinks.SaveInto(node);

                // Which parts of this world are pieces of a damaged recorded ship (DamagedShips).
                savePhase = "damaged-ships";
                DamagedShips.SaveInto(node);

                // By what the looped and supply ships on their way are timed, where a station has moved since.
                savePhase = "loop-runs";
                MissionLoopUnitBuilder.SaveRuns(node, ReadLoadedFlightStateUTRaw());

                // A fresh stamp per save: an in-session load that reads another one read a
                // save no stock load announced (the canary, design 4.1).
                savePhase = "save-stamp";
                WriteSaveStamp(node);
                // The clock this save is written at, so a later cold load can tell that stock
                // saved the game on while Parsek was uninstalled (UninstallGapDetector).
                savePhase = "saved-at-ut";
                SavedAtUTStamp.Write(node, ReadLoadedFlightStateUTRaw());
                // Only a save written inside a Mission Rewatch says so (design-mission-rewatch.md 6.4).
                RewatchVisitStamp.Write(node, RewatchHooks.CallVisitStampTicks());
                // The save-wide format (SaveFormat.CurrentSaveFormat) and the writer's version.
                savePhase = "save-format";
                SaveFormat.StampScenarioNode(node);

                lastOnSaveScene = HighLogic.LoadedScene;
                RecorderStateLog.RecState("OnSave:post", CaptureScenarioRecorderState());
                phasesCompleted = true;
            }
            catch (Exception ex)
            {
                LogScenarioLifecycleException("OnSave", savePhase, ex);
                throw;
            }
            finally
            {
                // Fail closed: ghost map ProtoVessels are stripped whether or not a phase threw.
                StripGhostMapVesselsFailClosed(
                    HighLogic.CurrentGame?.flightState, "OnSave", savePhase, phasesCompleted);
                if (sw.IsRunning)
                    sw.Stop();
                WriteSaveTiming(sw, recordingCount, dirtyCount);
            }
        }

        /// <summary>Campaign save file whose tree/mission state the load-fault guard preserves.</summary>
        internal const string PersistentSaveFileName = "persistent.sfs";

        /// <summary>
        /// Testing seam for <see cref="PreserveRecordingStateIfLoadFault"/>: when non-null,
        /// the guard reads this path instead of resolving the campaign persistent.sfs via
        /// <see cref="RecordingPaths.ResolveSaveScopedPath"/> (which needs a live Unity save
        /// context). Production leaves it null.
        /// </summary>
        internal static string PersistentSavePathOverrideForTesting;

        internal const string CommittedTreeKind = "committed tree";
        internal const string ActiveTreeKind = "active tree";

        /// <summary>Deferred reload of the reverted persistent.sfs so the in-memory
        /// game + ledger come from the .bak + the restored Parsek/ sidecar snapshot.
        /// Runs one frame after OnLoad settles (NEVER calls SaveGame). Loads via
        /// GamePersistence.LoadGame + Game.Start() into the current scene (or
        /// FLIGHT->StartAndFocusVessel), mirroring CommitNonFlightSceneLoad. The
        /// reload's OnLoad fires on the COLD branch (RunTestBatchCrashReconcile set
        /// initialLoadDone=false), so LoadExternalFiles -> LedgerOrchestrator.OnLoad
        /// re-loads the ledger from the now-clean events.pgse. The batch artifacts
        /// (.bak + slot + snapshot) are swept ONLY AFTER the reload has been issued
        /// (the snapshot was consumed by the pre-reload sidecar restore + this reload
        /// reads the now-clean live dir). Best-effort; a failure leaves the disk
        /// correct (.bak + snapshot already applied) and preserves the artifacts.</summary>
        private IEnumerator DeferredReloadAfterTestBatchCrashReconcile(
            string saveFolder, TestBatchMarker marker)
        {
            yield return null; // let OnLoad + ScenarioRunner settle before reloading
            if (string.IsNullOrEmpty(saveFolder))
                yield break;
            Game game = null;
            try
            {
                game = GamePersistence.LoadGame("persistent", saveFolder, true, false);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("TestBatch",
                    $"crash-reconcile deferred reload: LoadGame threw: {ex.Message} (disk is correct; "
                    + "load the save manually to recover in-memory state). Preserving artifacts.");
                yield break;
            }
            if (game == null || game.flightState == null)
            {
                ParsekLog.Warn("TestBatch",
                    "crash-reconcile deferred reload: LoadGame returned null/no flightState "
                    + "(disk is correct; load the save manually). Preserving artifacts.");
                yield break;
            }
            ParsekLog.Info("TestBatch",
                $"crash-reconcile deferred reload: loading clean '{saveFolder}/persistent' "
                + $"into {HighLogic.LoadedScene}");
            if (HighLogic.LoadedScene == GameScenes.FLIGHT
                && game.flightState.activeVesselIdx >= 0
                && game.flightState.activeVesselIdx < game.flightState.protoVessels.Count)
            {
                FlightDriver.StartAndFocusVessel(game, game.flightState.activeVesselIdx);
            }
            else
            {
                HighLogic.CurrentGame = game;
                GamePersistence.UpdateScenarioModules(HighLogic.CurrentGame);
                HighLogic.CurrentGame.startScene = HighLogic.LoadedScene;
                HighLogic.CurrentGame.Start();
            }

            // Reload issued and the clean disk consumed: NOW sweep the batch
            // artifacts (.bak + slot + .loadmeta + -parsek snapshot). Deferring the
            // delete to here (rather than before the reload) keeps the snapshot
            // available right up until the clean reload, so a reload failure above
            // leaves every artifact intact for manual recovery.
            TryDeletePersistentBackupAndSnapshotArtifacts(marker);

            // [M-A3 G3] Reconcile has fully completed: release the H1 settle gate.
            // A failed reload above returns early WITHOUT reaching here, so the flag
            // stays set and H1 keeps waiting (the reconcile did not complete).
            CrashReconcileInProgress = false;
            ParsekLog.Info("TestBatch", "crash-reconcile complete; cleared");
        }

        // Static flag: only load from save once per KSP session.
        // On revert, the launch quicksave has stale data — the in-memory
        // static list is the real source of truth within a session.
        // Reset on main menu transition to prevent stale data leaking between saves.
        private static bool initialLoadDone = false;
        // Set true ONLY after a cold load's committed tree + mission state finishes loading
        // (LoadRecordingTrees + MissionStore.Load). Distinct from initialLoadDone, which is
        // flipped true at cold-start ENTRY — before the trees load — for branch-decision reasons
        // and therefore does NOT distinguish a completed load from one that threw mid-load. The
        // load-fault guard (PreserveRecordingStateIfLoadFault) gates on THIS: a throw during
        // tree/mission load leaves it false so the guard fires, while a successful load or an
        // intentional wipe leaves it true so the guard stays silent. Reset everywhere
        // initialLoadDone is reset (each precedes a fresh cold load). A cold load that throws
        // before its last store loads also arms the load-fault hold, whose inert OnSave writes
        // the loaded node back and returns before that guard runs; the guard is the fallback
        // when the hold could not arm (no save folder).
        private static bool committedTreeStateLoaded = false;
        private static string lastSaveFolder = null;
        private static bool budgetDeductionApplied = false;

        // Tracks the scene from which the last OnSave fired.
        // Used to detect FLIGHT→FLIGHT transitions (Revert to Launch / quickload)
        // that aren't caught by epoch/recording-count comparison.
        private static GameScenes lastOnSaveScene = GameScenes.MAINMENU;

        // Cached autoMerge setting — ParsekSettings.Current can be null during early
        // scene loads (OnLoad fires before GameParameters are available). This is set
        // from ParsekSettings.Current whenever it's accessible, and used as fallback.
        // The seed is deliberately false and does NOT track the ParsekSettings.autoMerge
        // shipping default (ON since 0.10.4): it only governs the window before any read
        // of a real settings instance has happened, and there the conservative answer is
        // the right one — falling back to OFF shows a confirmation dialog the player can
        // still answer, while falling back to ON would silently commit against a player
        // who has explicitly turned auto-merge off.
        private static bool cachedAutoMerge = false;

        // True while a merge dialog popup is up: set by MergeDialog when it spawns the
        // popup, cleared by its buttons and teardown (MergeDialog.ClearPendingFlag) and by
        // the session reset.
        private static bool mergeDialogPending = false;
        internal static bool MergeDialogPending
        {
            get => mergeDialogPending;
            set => mergeDialogPending = value;
        }

        /// <summary>A flight still waits for the player to keep or discard it.</summary>
        internal static bool IsFlightUndecided => mergeDialogPending || PendingTreeSlot.HasPendingTree;

        /// <summary>
        /// Reads the autoMerge setting reliably. ParsekSettings.Current can be null
        /// during early scene loads — falls back to the cached value in that case.
        /// </summary>
        internal static bool IsAutoMerge
        {
            get
            {
                var settings = ParsekSettings.Current;
                if (settings != null)
                {
                    cachedAutoMerge = settings.autoMerge;
                    return settings.autoMerge;
                }
                return cachedAutoMerge;
            }
        }

        // Tracks which save folder this scenario instance was loaded for.
        // Used to detect OnSave firing after HighLogic.SaveFolder has changed.
        private string scenarioSaveFolder;

        // The node an inert-game-mode OnLoad received (ParsekGameModeGate). KSP builds a
        // FRESH node for every OnSave, so an inert OnSave that wrote nothing would erase
        // whatever Parsek data the save carried; it writes this copy back instead.
        private ConfigNode inertGameModePassthroughNode;
        private string inertPassthroughReason = "inert game mode";
        // Where this instance's own last OnLoad put the game: on the timeline, or off it
        // (teleport test mode). OnSave reads it beside the live gate, so an instance that
        // loaded off the timeline keeps writing its marked node after the main-menu
        // transition clears the global off state, and one that loaded on the timeline never
        // writes a marked node (design-teleport-test-mode.md 6).
        private TimelineAtLoad timelineAtLoad = TimelineAtLoad.NotLoaded;

        /// <summary>
        /// The load-time half of the pre-Parsek backup hold. While the hold names this save,
        /// a load that is NOT a fresh load from the main menu keeps Parsek inert (OnLoad then
        /// takes the inert game-mode branch: the node is stashed for the verbatim pass-through
        /// save and the in-session handoff dropped); a fresh load (the main-menu transition nulled the last save folder, so
        /// <see cref="DetectSaveFolderChange"/> resets <c>initialLoadDone</c>) clears the hold
        /// and returns false, so OnLoad runs its cold path and retries the backup.
        /// </summary>
        private const string BackupHoldInertReason = "pre-Parsek backup hold";

        private string backupHoldRetrySaveFolderBefore;
        private bool backupHoldRetryDetected;

        /// <summary>
        /// Cold-load phase "route-loop-reconcile" of <see cref="OnLoad"/>: clears the manual
        /// loop of every route-bound tree at the cold clock.
        /// </summary>
        internal static void OnLoadPhaseReconcileRouteBoundManualLoops(double reconcileUtForLoops)
        {
            var boundTreeIds = RouteTreeGuard.BoundTreeIds();
            int reconciledTreeCount = 0;
            for (int bi = 0; bi < boundTreeIds.Count; bi++)
            {
                RouteTreeGuard.ForceClearManualLoopForRouteTree(
                    boundTreeIds[bi], reconcileUtForLoops);
                reconciledTreeCount++;
            }
            ParsekLog.Info("RouteGuard",
                $"OnLoad route-loop reconcile: cleared manual loops on {reconciledTreeCount} route-bound tree(s)");
        }

        /// <summary>
        /// Cold-load phase "load-summary" of <see cref="OnLoad"/>: logs the loaded recordings
        /// bucketed against the cold clock, then the active crew reservations.
        /// </summary>
        internal static void OnLoadPhaseLogColdLoadSummary(IReadOnlyList<Recording> recordings, double loadUT)
        {
            ParsekLog.Info("Scenario",
                string.Format(CultureInfo.InvariantCulture,
                    "Scenario load summary — UT: {0:F0}, {1} recording(s)",
                    loadUT, recordings.Count));
            int futureCount = 0, inProgressCount = 0, pastCount = 0;
            List<string> inProgressDetail = null;
            for (int i = 0; i < recordings.Count; i++)
            {
                var loadedRec = recordings[i];
                double duration = loadedRec.EndUT - loadedRec.StartUT;
                if (loadUT < loadedRec.StartUT)
                {
                    futureCount++;
                }
                else if (loadUT <= loadedRec.EndUT)
                {
                    inProgressCount++;
                    if (inProgressDetail == null)
                        inProgressDetail = new List<string>();
                    string pct = duration > 0
                        ? string.Format(CultureInfo.InvariantCulture, "({0:F0}%)",
                            (loadUT - loadedRec.StartUT) / duration * 100)
                        : "";
                    inProgressDetail.Add($"  #{i}: \"{loadedRec.VesselName}\" — IN PROGRESS {pct}".TrimEnd());
                }
                else
                {
                    pastCount++;
                }
            }
            ParsekLog.Verbose("Scenario",
                $"Load summary buckets: future={futureCount} in-progress={inProgressCount} past={pastCount}");
            if (inProgressDetail != null)
            {
                foreach (var line in inProgressDetail)
                    ParsekLog.Verbose("Scenario", line);
            }

            if (CrewReservationManager.CrewReplacements.Count > 0)
            {
                ParsekLog.Info("Scenario", $"Crew reservations active ({CrewReservationManager.CrewReplacements.Count}):");
                foreach (var kvp in CrewReservationManager.CrewReplacements)
                    ParsekLog.Info("Scenario", $"  {kvp.Key} -> replacement: {kvp.Value}");
            }
        }

        /// <summary>
        /// Cold-load phase "crew-auto-unreserve" of <see cref="OnLoad"/>: outside the Space
        /// Center, unreserves the crew of every non-loop, historical recording whose EndUT
        /// passed without a spawn and marks it spawned. A recording in replay scope
        /// (<see cref="PlaybackScopeTracker.IsInReplayScope"/>, installed from the save before
        /// this phase) is kept: the player replayed it from before its start, so it still owes
        /// its end vessel (a spawn deferred by warp, held, or left for flight by the Space
        /// Center), and the playback spawn path settles it.
        /// </summary>
        internal static void OnLoadPhaseAutoUnreserveCrewPastEndUT(IReadOnlyList<Recording> recordings, double currentUT)
        {
            if (HighLogic.LoadedScene != GameScenes.SPACECENTER)
            {
                int keptOwed = 0;
                int released = 0;
                for (int i = 0; i < recordings.Count; i++)
                {
                    var rec = recordings[i];
                    if (rec.LoopPlayback) continue;
                    if (rec.VesselSnapshot != null && !rec.VesselSpawned && currentUT > rec.EndUT)
                    {
                        if (PlaybackScopeTracker.IsInReplayScope(rec.RecordingId))
                        {
                            keptOwed++;
                            ParsekLog.Verbose("Scenario",
                                $"Crew auto-unreserve skipped for recording #{i} ({rec.VesselName}): " +
                                "in replay scope, its end vessel is still owed");
                            continue;
                        }
                        CrewReservationManager.UnreserveCrewInSnapshot(rec.VesselSnapshot);
                        rec.VesselSnapshot = null;
                        rec.VesselSpawned = true;
                        released++;
                        ParsekLog.Verbose("Scenario", $"Auto-unreserved crew for recording #{i} " +
                            $"({rec.VesselName}) - EndUT passed without spawn");
                    }
                }
                if (released > 0 || keptOwed > 0)
                    ParsekLog.Info("Scenario", FormatAutoUnreserveSummary(released, keptOwed));
            }
        }

        /// <summary>
        /// The one summary line of the crew-auto-unreserve phase: how many past-end recordings
        /// it settled (crew released, marked spawned) and how many it kept for their end spawn.
        /// Pure.
        /// </summary>
        internal static string FormatAutoUnreserveSummary(int released, int keptOwed)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Crew auto-unreserve: released crew of {0} past-end recording(s) without a spawn, " +
                "kept {1} past-end recording(s) in replay scope for their end spawn",
                released, keptOwed);
        }

        /// <summary>
        /// In-session phase "revert-cleanup" of <see cref="OnLoad"/>: on a revert, keeps a
        /// pending tree stashed during this transition or a pending Limbo tree, and discards an
        /// orphaned one left over from a previous flight.
        /// </summary>
        internal static void OnLoadPhaseApplyRevertPendingTreeDisposition()
        {
            var revertDisposition = ClassifyRevertPendingTreeDisposition(
                PendingTreeSlot.PendingStashedThisTransition,
                PendingTreeSlot.HasPendingTree,
                PendingTreeSlot.PendingTreeStateValue);
            if (revertDisposition == RevertPendingTreeDisposition.KeepFreshlyStashed)
            {
                ParsekLog.Info("Scenario",
                    "Revert: keeping freshly-stashed pending (stashed this transition) — " +
                    $"tree={PendingTreeSlot.HasPendingTree}");
                PendingTreeSlot.PendingStashedThisTransition = false;
            }
            else if (revertDisposition == RevertPendingTreeDisposition.KeepLimbo)
            {
                ParsekLog.Info("Scenario",
                    $"Revert: keeping pending Limbo tree " +
                    $"'{PendingTreeSlot.PendingTree?.TreeName}' " +
                    $"(state={PendingTreeSlot.PendingTreeStateValue}) — stashed for dispatch");
            }
            else if (revertDisposition == RevertPendingTreeDisposition.DiscardOrphaned)
            {
                ParsekLog.Info("Scenario", "Clearing orphaned pending tree on revert (stale from previous flight)");
                DiscardPendingTreeAndAbandonDeferredFlightResults(
                    "orphaned pending tree discarded on revert");
            }
        }

        /// <summary>
        /// Cold-load phase "missions" of <see cref="OnLoad"/>, after the committed trees and
        /// missions loaded: prunes orphan missions, seeds defaults, reconciles selections and
        /// normalizes one loop per tree, sparing the trees the save parks for a later restore.
        /// </summary>
        internal static void OnLoadPhaseReconcileMissionsWithCommittedTrees(ConfigNode node)
        {
            List<string> parkedTreeIds = CollectParkedTreeIdsForMissionPrune(node);
            MissionStore.PruneOrphans(
                RecordingStore.CommittedTrees,
                parkedTreeIds);
            MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
            // Parked ids passed so the M-MIS-8 cross-tree link reconcile DEFERS while a
            // parked tree (possibly a link's foreign tree) is not committed yet - dropping
            // the link now would permanently lose the player's partner-journey selection.
            MissionStore.ReconcileSelections(RecordingStore.CommittedTrees, parkedTreeIds);
            // Trees passed so the one-loop invariant also covers SPANNED tree sets
            // (a cross-tree-linked loop vs a loop on its linked foreign tree).
            MissionStore.NormalizeOneLoopPerTree(RecordingStore.CommittedTrees);
        }

        /// <summary>
        /// In-session step of <see cref="OnLoad"/>, after the revert classification: captures the
        /// fresh-launch UT (the Revert-to-editor orphan-prune boundary) on a fresh launch, clears it
        /// on a non-fresh flight load, and leaves it on a revert or a non-flight load.
        /// </summary>
        internal static void OnLoadPhaseApplyFreshLaunchUtDecision(bool isRevert, bool isVesselSwitch, double loadedUT)
        {
            switch (DecideFreshLaunchUtAction(
                HighLogic.LoadedScene, isRevert, isVesselSwitch,
                ParsekFlight.IsFreshLaunchStartupBehaviour(FlightDriver.StartupBehaviour)))
            {
                case FreshLaunchUtAction.Capture:
                    currentFlightLaunchUT = loadedUT;
                    freshLaunchEntryPending = true;
                    ParsekLog.Info("Scenario",
                        $"Captured fresh-launch UT {loadedUT.ToString("R", CultureInfo.InvariantCulture)} " +
                        "for the Revert-to-editor orphan-prune boundary");
                    break;
                case FreshLaunchUtAction.Clear:
                    freshLaunchEntryPending = false;
                    if (!double.IsNaN(currentFlightLaunchUT))
                    {
                        currentFlightLaunchUT = double.NaN;
                        ParsekLog.Verbose("Scenario",
                            "Cleared captured fresh-launch UT on non-fresh flight load (quickload-resume)");
                    }
                    break;
                // FreshLaunchUtAction.Leave: revert / non-flight load keeps the captured UT.
            }
        }

        /// <summary>
        /// Cold-load step of <see cref="OnLoad"/> "cold-attempt-events": logs how a pending tree
        /// the save carried was restored (alongside an active-tree restore, or as finalized pending).
        /// </summary>
        internal static void OnLoadPhaseLogColdPendingTreeRestore(bool coldPendingTreeRestoredFromSave)
        {
            if (coldPendingTreeRestoredFromSave)
            {
                string pendingRestoreDisposition = PendingTreeSlot.HasSavedPendingTreeDuringActiveRestore
                    ? "preserved alongside active-tree restore"
                    : "restored as finalized pending";
                ParsekLog.Info("Scenario",
                    $"OnLoad: cold-start pending tree detected (state={PendingTreeSlot.PendingTreeStateValue}) — " +
                    pendingRestoreDisposition);
            }
        }

        /// <summary>
        /// Step of <see cref="OnLoad"/> "reset-dialog": drops a GUI state gallery mock scope found
        /// live at load (warn-logged; an exit path did not clear it).
        /// </summary>
        internal static void OnLoadPhaseDropLiveGuiMockSession()
        {
            if (Parsek.UI.Gallery.GuiMockSession.IsLive)
            {
                ParsekLog.Warn("Scenario",
                    "GuiMock session found LIVE at OnLoad: state="
                    + (Parsek.UI.Gallery.GuiMockSession.StateId ?? "-")
                    + " window=" + (Parsek.UI.Gallery.GuiMockSession.Window ?? "-")
                    + " - dropping it (nothing injected reaches a save, so no data is "
                    + "at risk; an exit path did not clear)");
                Parsek.UI.Gallery.GuiMockSession.ResetForTesting();
            }
        }

        /// <summary>
        /// Step of <see cref="OnLoad"/> "settings": clamps the hidden settings to their shipping
        /// values (logged when something moved), unless an automation env hook is armed.
        /// </summary>
        internal static void OnLoadPhaseClampHiddenSettingsToShippingValues()
        {
            if (!ParsekSettings.AutomationEnvPresent
                && ParsekSettings.ClampHiddenSettingsToShippingValues(ParsekSettings.Current))
            {
                ParsekLog.Info("Settings",
                    "Hidden settings clamped to shipping values (stale save-stored values overridden)");
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            // Pre-Parsek backup hold (PreParsekBackup): a save whose first-time backup failed
            // stays inert until it is loaded again from the main menu, which retries the
            // backup. Decided ahead of the game-mode gate, which reads the same hold and would
            // otherwise keep the retry load inert too.
            bool keepBackupHold = ShouldKeepBackupHold(node);
            // The teleport test mode (design-teleport-test-mode.md 5): the entry reload marks
            // the node and goes off the timeline, a marked node stays off, and an unmarked node
            // in the save that was off returns through a Cold load. Decided ahead of the gate,
            // which reads the off-timeline state as its third inert reason.
            ConfigNode offTimelineNode = null;
            bool offTimeline = !keepBackupHold && ApplyOffTimelineStateOnLoad(node, out offTimelineNode);
            // S9 game-mode gate (ParsekGameModeGate): stock never adds this scenario to a
            // mission / scenario game, but a save that already carries the node still loads
            // it. Keep the node verbatim for the inert OnSave and touch nothing else: no
            // settings, no stores, no subscriptions, no sidecar reads.
            if (keepBackupHold || ParsekGameModeGate.CheckInert("ParsekScenario.OnLoad"))
            {
                timelineAtLoad = offTimeline ? TimelineAtLoad.OffTimeline : TimelineAtLoad.OtherInert;
                if (offTimeline)
                    StashInertGameModeNode(offTimelineNode, OffTimelineMode.InertPassthroughReason);
                else
                    StashInertGameModeNode(node, keepBackupHold ? HeldSaveInertReason() : "inert game mode");
                PreParsekBackup.DropUnusedAutomationFault("an inert load makes no backup attempt");
                InSessionStagedStateHandoff.Drop(InSessionStagedStateHandoff.DropInertGameMode);
                SaveFileLoadIntent.Clear("inert-game-mode");
                DiscardReFlyLoadIntent.Clear("inert-game-mode");
                // The deferral list names the previous save's contracts; an inert game must
                // never drain it (the drain is subscribed process-wide on onContractsLoaded).
                RescueAcceptDeferrals.Clear("inert-game-mode");
                // The same for the ships of the previous save's alarms.
                AlarmShipLinks.Replace(null, "inert-game-mode");
                DamagedShips.Replace(null, "inert-game-mode");
                return;
            }
            inertGameModePassthroughNode = null;
            timelineAtLoad = TimelineAtLoad.OnTimeline;
            // Before anything of this load dates a row or reads the clock.
            KrashPractice.RestoreEditorClock(HighLogic.LoadedScene, ReadLoadedFlightStateUTRaw());
            // The pre-rewind world capture lives for the restored-world load it was armed for
            // only; the removal guard names the last scene's vessels, and the ground-science
            // spawn links name the copies this save's spawns made, kept by every load of the same
            // save and dropped by a new save session or a restored-world load (todo
            // REWIND-RESTORED-WORLD-PHASE-3). A Discard Re-fly load keeps the vessel capture its
            // handler took (part B). A load of another save folder is a new session here too:
            // DetectSaveFolderChange, which clears initialLoadDone for it, runs later.
            bool restoredWorldLoad = RewindContext.IsRewinding || RewindInvokeContext.Pending;
            bool newSaveSession = !initialLoadDone || IsSaveFolderChange(HighLogic.SaveFolder, lastSaveFolder);
            PreRewindWorldCapture.OnScenarioLoad(
                restoredWorldLoad || DiscardReFlyLoadIntent.IsArmed, "OnLoad");
            GroundScienceClusterRestore.OnScenarioLoad(
                newSaveSession, restoredWorldLoad || DiscardReFlyLoadIntent.IsArmed);
            ParsekRemovalContractGuard.ResetForLoad();
            ModProgressKeeper.OnScenarioLoad();
            // The crew audit runs after every restored-world load, the Discard Re-fly's included;
            // one still waiting from the last load runs in this scene unless this load is cold
            // (a new save session or a save-file load: the world is not the restored one).
            KerbalOccupancyAudit.OnScenarioLoad(
                ResolveRestoredWorldAuditContext(
                    RewindContext.IsRewinding, RewindInvokeContext.Pending, DiscardReFlyLoadIntent.IsArmed),
                newSaveSession || SaveFileLoadIntent.IsArmed);
            // An in-flight recovery request is consumed by the scene-exit finalize that
            // precedes this load; any leftover belongs to no live flight.
            InFlightRecoveryRequest.Clear("OnLoad");
            // No recovery scope spans a load, so a live-event recalc batch still open here
            // leaked from a scope whose close never ran (todo LEDGER-RECOVERY-RECALC-PER-SUBJECT).
            RecoveryDispatchScope.ResetLeakedLiveRecalcBatch("OnLoad");
            // Far-watch drone ids kept for the strip after a scene exit (design-far-watch.md 7.5):
            // a load starts from a stripped save and no far watch survives a scene change.
            CameraDroneIdentity.ClearOnLoad("OnLoad");
            // A Mission Rewatch flight start: its drone is focused by this load, so its identity
            // is set again before stock loads the vessels (design-mission-rewatch.md 5.3).
            RewatchSession.ReapplyDroneIdentityOnLoad(HighLogic.LoadedScene);
            // Jumped spans belong to the timeline that made them; a load starts another.
            ConverterJumpPolicy.ClearJumpedSpans("OnLoad");
            // The subject science mirror is the committed science at the last mirror pass's
            // clock in the save that ran it; a load (another save, an earlier UT) rebuilds it at
            // its own first pass, so a stale one never reaches stock's subjects.
            CommittedMilestoneReach.ClearSubjectScienceMirror("OnLoad");
            // Attempt events held for the last load's flight restore belong to that load only.
            DropHeldSaveAttemptEvents("next-load");

            DiagnosticsState.ResetSessionCounters();
            IncompleteBallisticSceneExitFinalizer.ResetLifecycleDiagnostics();
            // The looped station dock's loop-cancel transition memory is runtime only: a load
            // re-seeds it, so a load never posts a message for a state the save already had.
            StationLoopCancel.ResetForLoad();
            // The looped station dock's launch commitment belongs to the timeline that resolved
            // it; a load starts another.
            StationLaunchCommitment.ResetForLoad();
            MissionLoopUnitBuilder.ForgetDrawnUnits();
            var sw = Stopwatch.StartNew();
            var ctx = new OnLoadContext(node, sw);
            ctx.Phase = "entry";
            ctx.Status = "running";
            // Route-timeline events: while OnLoad is on the stack, every
            // BumpSupersedeStateVersionLive degrades to the silent shape
            // (ledger writes during load are unsafe, and on a scene-change
            // load Planetarium can report a stale nonzero UT that would stamp
            // a mis-placed row). Cleared in finally so an OnLoad exception
            // never leaves the guard stuck.
            onLoadInProgress = true;
            // A new game state is loading: the scene-entry initial focus that follows
            // must not arm the vessel-switch flag (FRESH-LAUNCH-JOINS-RESTORED-COMMITTED-TREE).
            ClearFlightSceneReadyForVesselSwitchFlag();
            // Every sidecar read and write of this load shares one wait budget for a file
            // another program holds for a moment (SidecarLockRetry); closed in finally.
            SidecarLockRetry.BeginScope("load");
            try
            {
                OnLoadFlowPrologue(ctx);
                if (!ctx.StoppedInPrologue)
                {
                    if (initialLoadDone)
                    {
                        // Go-back detection: must be BEFORE revert detection and BEFORE any
                        // .sfs data loading. In-memory state is the source of truth.
                        if (RewindContext.IsRewinding)
                        {
                            OnLoadFlowPlainRewind(ctx);
                            return;
                        }

                        OnLoadFlowInSession(ctx);
                        return;
                    }

                    OnLoadFlowCold(ctx);
                }
            }
            catch (Exception ex)
            {
                ctx.Status = "exception";
                LogScenarioLifecycleException("OnLoad", ctx.Phase, ex);
                // Never save over a career this load did not finish loading (todo
                // COLD-LOAD-FAULT-SAVES-EMPTY-CAREER): a Cold load that threw before its last
                // store loaded holds the save and writes its node back verbatim.
                HoldSaveAfterColdLoadFault(ctx, ex);
                throw;
            }
            finally
            {
                onLoadInProgress = false;
                LogSidecarLockSummary(SidecarLockRetry.EndScope());
                SidecarVersionResolution.End("cold-onload");
                SnapshotQuickRead.End();
                KerbalLoadRepairDiagnostics.Reset();
                // Always capture timing exactly once, even on exception.
                ctx.LoadedRecordingCount = SafeCommittedRecordingCount();
                WriteLoadTiming(sw, ctx.LoadedRecordingCount, ctx.Phase, ctx.Status);
                ParsekLog.Verbose(LoadReconcilePolicy.LogTag, ctx.FormatPhaseTrace());
                LogOffTimelineReturnCheckIfPending(ctx.Status);
            }
        }

        // The OnLoad flow reads Unity's clocks only through these. A method that calls a Unity
        // internalcall directly cannot be JIT-compiled by the Windows .NET test host
        // (SecurityException), and Harmony compiles a method it patches, so the flow methods the
        // headless step-order tests patch must keep no such call site. NoInlining stops the
        // Release JIT from folding the read back into the caller.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadUnityRealtimeSinceStartupCore() => UnityEngine.Time.realtimeSinceStartup;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadClockRateCore() => TimeWarp.CurrentRate;

        /// <summary>
        /// Pure: the restored-world context a load's occupancy audit is armed for, or null when
        /// the load is not a restored-world load. Same order as the load classification.
        /// </summary>
        internal static string ResolveRestoredWorldAuditContext(
            bool isRewinding, bool reFlyInvokePending, bool discardReFlyArmed)
        {
            if (isRewinding)
                return RewindSpawnScope.RestoredWorldContextPlainRewind;
            if (reFlyInvokePending)
                return RewindSpawnScope.RestoredWorldContextReFlyStart;
            if (discardReFlyArmed)
                return RewindSpawnScope.RestoredWorldContextDiscardReFly;
            return null;
        }

        /// <summary>Live: the roster's Assigned crew (type Crew only, never a contract's Unowned or
        /// Tourist kerbal), for the occupancy audit's Assigned-with-no-seat check.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<string> ReadAssignedKerbalNamesForOccupancyAuditCore()
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
                return null;
            var result = new List<string>();
            foreach (ProtoCrewMember pcm in roster.Kerbals())
                if (pcm != null && KerbalOccupancyAudit.IsAuditedForNoSeat(pcm.name, pcm.type, pcm.rosterStatus))
                    result.Add(pcm.name);
            return result;
        }

        /// <summary>Live: every vessel's crew for the restored-world occupancy audit
        /// (<see cref="KerbalOccupancyAudit"/>); a ghost map vessel is left out.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<KerbalOccupancyAudit.VesselCrew> ReadLiveVesselCrewForOccupancyAuditCore()
        {
            List<Vessel> vessels = FlightGlobals.Vessels;
            if (vessels == null)
                return null;
            var result = new List<KerbalOccupancyAudit.VesselCrew>();
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || GhostMapPresence.IsGhostMapVessel(v.persistentId))
                    continue;
                List<ProtoCrewMember> crew = v.loaded ? v.GetVesselCrew() : v.protoVessel?.GetVesselCrew();
                if (crew == null || crew.Count == 0)
                    continue;
                var names = new List<string>(crew.Count);
                for (int c = 0; c < crew.Count; c++)
                    if (crew[c] != null) names.Add(crew[c].name);
                result.Add(new KerbalOccupancyAudit.VesselCrew
                {
                    VesselLabel = string.Format(CultureInfo.InvariantCulture, "'{0}' pid={1}", v.vesselName, v.persistentId),
                    CrewNames = names,
                });
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadUnityFrameCountCore() => UnityEngine.Time.frameCount;

        /// <summary>
        /// OnLoad's prologue, run by every load that is not inert: settings, the load classification,
        /// the save-scoped reset of a Cold load, the staging loads and carries, the in-session handoff
        /// step A, the pre-Parsek backup and the game-state recorder. Fills <paramref name="ctx"/>.
        /// Sets <see cref="OnLoadContext.StoppedInPrologue"/> when the load stops here (the backup hold).
        /// </summary>
        private void OnLoadFlowPrologue(OnLoadContext ctx)
        {
            ConfigNode node = ctx.Node;
            // Reset deferred dialog flag and clear input lock (dialog may have been
            // destroyed by scene change without the user clicking a button)
            ctx.Phase = "reset-dialog";
            mergeDialogPending = false;
            InputLockManager.RemoveControlLock("ParsekMergeDialog");
            InputLockManager.RemoveControlLock(ReFlyRevertDialog.DialogLockId);
            InputLockManager.RemoveControlLock(UnfinishedFlightSealHandler.DialogLockId);

            // GUI state gallery (design-gui-state-gallery.md 7.5, layer 4). A mock
            // scope is a static on an automation-only type and every exit path clears
            // it, so finding one set here is UNREACHABLE across processes: a crash
            // mid-mock takes the static with the process. One bool read per load
            // turns "nothing injected can survive into a load" from an assumption
            // into an observable claim, which is the only kind of crash-safety
            // statement worth making.
            OnLoadPhaseDropLiveGuiMockSession();

            // Restore user-intent settings (tracking-station visibility, readable
            // sidecar mirrors, etc.) from the
            // external settings.cfg file, overwriting whatever stale value KSP's
            // GameParameters restored from the save. Runs before anything reads
            // ParsekSettings.Current so the rest of OnLoad sees the fresh values.
            // Survives rewind (parsek_rw_* quicksaves), save/load, and KSP restart.
            ctx.Phase = "settings";
            // scenarioNodePopulated is a BARE BOOL: "does my own SCENARIO node carry
            // real Parsek data", judged exactly as PreParsekBackup.HasParsekGameplayFootprint
            // judges it (any child node, or any value beyond the stock name+scene pair;
            // the empty node KSP injects on first AddToAllGames contact is NOT data).
            // The settings layer owns what that signal MEANS - this file deliberately
            // names no UI-mode symbol.
            bool scenarioNodePopulated = PreParsekBackup.IsPopulatedParsekScenarioNode(node);
            ParsekSettingsPersistence.ApplyTo(
                ParsekSettings.Current, scenarioNodePopulated: scenarioNodePopulated);
            // The hidden-but-kept settings (auto-record trio, autoMerge,
            // forceFaithfulLoopPlayback) have no player-facing UI since the 2026-08-27
            // settings simplification, so a stale save-stored value (e.g. autoMerge=False
            // from an older career) is clamped back to the shipping value here - unless
            // an automation env hook is armed, in which case the harness keeps authority
            // over these fields (fixture pins + SetSetting must survive scene loads).
            OnLoadPhaseClampHiddenSettingsToShippingValues();
            RecorderStateLog.RecState("OnLoad:settings-applied", CaptureScenarioRecorderState());

            // The save-wide format stamp: log what wrote this save (pre-1.0, current, newer).
            // An older 1.0+ stamp is brought to the current shape on a COPY here, the one place
            // every load kind passes (cold, plain rewind, in-session, a rewind point's or a
            // staging quicksave's node), and every reader below reads that copy; the node KSP
            // handed in stays as written (a held cold load writes it back). Each store's own
            // reader decides what it keeps of a pre-1.0 or newer node.
            ctx.Phase = "save-format";
            SaveFormatClass saveFormatClass = SaveFormat.ClassifyLoadedScenarioNode(node, scenarioNodePopulated);
            ConfigNode upgradedNode = SaveFormat.UpgradeScenarioNodeForLoad(node, saveFormatClass);
            if (!object.ReferenceEquals(upgradedNode, node))
            {
                ctx.UseUpgradedNode(upgradedNode);
                node = upgradedNode;
            }

            var recordings = RecordingStore.CommittedRecordings;
            ctx.Recordings = recordings;
            ctx.LoadedRecordingCount = recordings.Count;

            ctx.Phase = "hooks";
            RegisterMainMenuHook();
            string saveFolderBeforeDetect = backupHoldRetryDetected
                ? backupHoldRetrySaveFolderBefore
                : lastSaveFolder;
            backupHoldRetryDetected = false;
            backupHoldRetrySaveFolderBefore = null;
            DetectSaveFolderChange();

            // Load classification (LoadReconcilePolicy) before the prologue consumes any
            // state, after DetectSaveFolderChange settles initialLoadDone. An in-session
            // load is refined once the revert detector has run (below); every other kind
            // is final here and logs now.
            ctx.Phase = "load-classify";
            bool classifyInitialLoadDone = initialLoadDone;
            bool classifyRewinding = RewindContext.IsRewinding;
            bool classifyReFlyInvoke = RewindInvokeContext.Pending;
            bool classifyDiscardReFly = DiscardReFlyLoadIntent.TryConsume(
                HighLogic.LoadedScene, "ParsekScenario.OnLoad", out RevertTarget discardReFlyIntentTarget,
                out ctx.DiscardReFlyRouteState,
                HighLogic.CurrentGame?.flightState != null
                    ? HighLogic.CurrentGame.flightState.universalTime
                    : double.NaN);
            string classifyDiscardReFlyTarget = classifyDiscardReFly
                ? discardReFlyIntentTarget.ToString()
                : null;
            // A save file stock just loaded (F9, the pause-menu Load, the main-menu Load):
            // consumed by this load whatever it classifies as. The revert detector is read
            // without consuming it (the revert branch consumes it below): stock fires the
            // save-file event inside a revert too, and the revert wins.
            bool classifyRevertPending = RevertDetector.PendingKind != RevertKind.None;
            bool classifySaveFileLoad = SaveFileLoadIntent.TryConsume(
                ReadUnityRealtimeSinceStartupCore(), ReadUnityFrameCountCore(),
                "ParsekScenario.OnLoad", out double saveFileIntentNodeUT, out int saveFileIntentAgeFrames);
            string classifyHandoff = InSessionStagedStateHandoff.DescribeForClassification();
            EarlyLoadKind earlyLoadKind = LoadReconcilePolicy.ClassifyEarly(
                classifyInitialLoadDone, classifyRewinding, classifyReFlyInvoke, classifyDiscardReFly,
                classifySaveFileLoad, classifyRevertPending);
            bool classifyRewatchReturn = ConsumeRewatchColdReturn();
            bool classifyOffTimelineReturn = ConsumeOffTimelineColdReturn();
            string coldReason = LoadReconcilePolicy.ResolveColdReason(
                earlyLoadKind, classifyInitialLoadDone,
                coldLoadsThisProcess, saveFolderBeforeDetect, HighLogic.SaveFolder, classifyRewatchReturn,
                classifyOffTimelineReturn);
            var classification = new LoadClassificationFacts(
                classifyInitialLoadDone, classifyRewinding, classifyReFlyInvoke, classifyDiscardReFlyTarget,
                classifyHandoff, coldReason, classifySaveFileLoad, classifyRevertPending,
                classifySaveFileLoad ? saveFileIntentAgeFrames : -1,
                classifySaveFileLoad ? saveFileIntentNodeUT : double.NaN);
            ctx.Classify(classification, earlyLoadKind, coldReason);
            // Mission Rewatch: the rewind's Space Center, the visit's flight start and the cold
            // return each reach the session here (design-mission-rewatch.md 5.3, 6.3).
            RewatchSession.OnScenarioLoad(HighLogic.LoadedScene, coldReason);
            if (earlyLoadKind != EarlyLoadKind.InSession)
                LogLoadClassification(earlyLoadKind,
                    (LoadedAs = LoadReconcilePolicy.ToLoadKind(earlyLoadKind)).Value, classification);

            // A save-file load replaces everything from the save (design 4.1): the cold
            // branch below runs, and the handoff the torn-down scenario captured is not
            // this load's (the save's own staging nodes are).
            if (coldReason == LoadReconcilePolicy.ColdReasonSaveFile)
            {
                initialLoadDone = false;
                InSessionStagedStateHandoff.Drop(InSessionStagedStateHandoff.DropSaveFileLoad);
            }
            else if (classifySaveFileLoad)
            {
                ParsekLog.Verbose(LoadReconcilePolicy.LogTag,
                    "Save-file load intent dropped reason=consumed-by-" + earlyLoadKind
                    + (classifyRevertPending ? " (a revert is pending)" : ""));
            }

            // Every Cold load starts from nothing: the save (and, for a save written by an
            // older build, the external files) is the only source of what follows
            // (design-load-restores-the-save.md 4.2).
            if (earlyLoadKind == EarlyLoadKind.Cold)
            {
                ctx.Phase = "save-scoped-reset";
                // The node as handed to this load, before any store reads it: what a held save
                // writes back if the load throws before its last store loads.
                ctx.ColdLoadNodeCopy = ctx.OriginalNode?.CreateCopy();
                ResetSaveScopedSessionState(coldReason);
            }

            if (!RewindContext.IsRewinding)
                KerbalLoadRepairDiagnostics.Begin();
            ctx.Phase = "crew-groups";
            LoadCrewAndGroupState(node, earlyLoadKind);
            // Rewind-to-Staging Phase 1 (design sections 5.1-5.9). Load runs
            // on every OnLoad so a revert or scene change rebuilds the lists
            // from .sfs rather than reusing stale in-memory state.
            ctx.Phase = "refly-state-load";
            LoadRewindStagingState(node);

            // The drawdown guard's stock pool reference comes from the same .sfs as the
            // live pools it describes, on every load kind (LoadReconcilePolicy,
            // StockPoolReference category); a save without one starts afresh at its
            // first patch.
            ctx.Phase = "stock-pool-reference-load";
            LoadStockPoolReference(node, earlyLoadKind);

            // The ledger held-through UT says which ledger rows the loaded world already
            // holds (a save written inside a Rewind-to-Launch lead window), before any walk
            // or committed-future read of this load (LoadReconcilePolicy, LedgerHeldWindow).
            ctx.Phase = "ledger-held-window-load";
            LoadLedgerHeldWindow(node, earlyLoadKind);

            // The vessels a plain rewind held back for their committed future describe the
            // world of the save that holds them (LoadReconcilePolicy, RewindVesselHolds).
            ctx.Phase = "rewind-vessel-holds-load";
            LoadRewindVesselHolds(node, earlyLoadKind);

            // The replay-scope latch describes the timeline of the save that carries it
            // (LoadReconcilePolicy, PlaybackReplayScope): a cold load takes the save's, so a
            // save written mid-replay keeps its ghosts drawn and relaying.
            ctx.Phase = "playback-replay-scope-load";
            LoadPlaybackReplayScope(node, earlyLoadKind);

            // The flags the player removed describe the world of the save that carries them
            // (LoadReconcilePolicy, RemovedReplayFlags): a cold load takes the save's; every
            // other load keeps memory's and drops the removals after the loaded world's UT below.
            ctx.Phase = "removed-replay-flags-load";
            LoadRemovedReplayFlags(node, earlyLoadKind);

            // The ships bases built (LoadReconcilePolicy, ShipyardBuilds): a cold load takes the
            // save's, every other load keeps memory's.
            ctx.Phase = "shipyard-builds-load";
            LoadShipyardBuilds(node, earlyLoadKind);

            // What the ships of the loaded world drove while unloaded (LoadReconcilePolicy,
            // AwayDrives), by the same rule.
            ctx.Phase = "away-drives-load";
            LoadAwayDrives(node, earlyLoadKind);

            // The rescues whose stranded vessel waits for a Space Center or Tracking Station
            // visit describe the world of the save that lists them (LoadReconcilePolicy,
            // RescueAcceptDeferrals).
            ctx.Phase = "rescue-accept-deferrals-load";
            LoadRescueAcceptDeferrals(node, earlyLoadKind);

            // The ships of the alarms belong to the alarm list of the save that lists them
            // (LoadReconcilePolicy, AlarmShips).
            ctx.Phase = "alarm-ships-load";
            LoadAlarmShips(node, earlyLoadKind);

            // The damaged ships are parts of the loaded world (LoadReconcilePolicy, DamagedShips).
            ctx.Phase = "damaged-ships-load";
            LoadDamagedShips(node, earlyLoadKind);

            // The looped and supply ships on their way at the UT of the save (LoadReconcilePolicy, LoopRuns).
            ctx.Phase = "loop-runs-load";
            LoadLoopRuns(node, earlyLoadKind);

            // A rewind point always survives a plain rewind (operator ruling
            // 2026-09-23). The node above is persistent.sfs as last written, not the
            // rewind save (SpaceCenterMain.Start reloads persistent), so its RP list is
            // of unknown age: put back the in-memory list captured when the rewind
            // started. No-op on every load that is not a rewind.
            ctx.Phase = "rewind-point-carry-over";
            RewindCarry.ReinstallRewindCarriedRewindPointsAfterLoad(this);

            // Same for the supersede, rewind-retirement and tombstone lists and the merge
            // journal: the recordings and the ledger are kept from memory across a plain
            // rewind, so these must be too. A rewind keeps every supersede row, the rewound
            // tree's included (owner ruling 2026-10-24). No-op when not a rewind.
            ctx.Phase = "rewind-staged-lists-carry-over";
            RewindCarry.ReinstallRewindCarriedStagedListsAfterLoad(this);

            // In-session loads: the same lists, the journal and (on a Discard Re-fly) the marker
            // come from the scenario instance this load replaces, as the committed recordings
            // and the ledger do (InSessionStagedStateHandoff, captured in OnDestroy). Consumed
            // by every load: a cold load, a plain rewind (the carries above own its lists) and
            // a Re-Fly start (the reconciliation bundle owns them) drop it. The rewind points
            // are partitioned by owner, and a resumed tree's rows handed back to the save, once
            // the tree restores below have detached that tree (step B).
            ctx.Phase = "in-session-staged-handoff";
            ApplyInSessionStagedStateHandoffStepA(earlyLoadKind);

            // Pre-Parsek safety backup: the first time Parsek cold-loads a save with no
            // Parsek footprint, copy it (before any Parsek write, so the persistent.sfs is
            // gameplay-pristine) into a timestamped sibling folder that shows up in KSP's
            // Load menu. Cold-load-only (!initialLoadDone) so it never captures a
            // post-autosave file on a later same-session OnLoad; runs before LoadExternalFiles
            // (Parsek's first read/recalc). Idempotent via on-disk footprint + done-marker.
            ctx.Phase = "pre-parsek-backup";
            if (!initialLoadDone)
            {
                PreParsekBackup.SweepOrphanStagingDirs();
                if (PreParsekBackup.MaybeBackupOnFirstColdContact()
                    == PreParsekBackup.BackupAttemptOutcome.Failed)
                {
                    // Owner ruling 2026-11-06: never change a save Parsek could not back
                    // up. Everything above only read the (footprint-free) node into empty
                    // stores; nothing below runs, and the save's node goes back out empty.
                    // A footprint-free node carries no save-format stamp, so the save-format
                    // phase left it as loaded.
                    EnterBackupHold(node, HighLogic.SaveFolder);
                    ctx.Status = "backup-hold";
                    ctx.StoppedInPrologue = true;
                    return;
                }
            }
            else
            {
                PreParsekBackup.DropUnusedAutomationFault("an in-session load makes no backup attempt");
            }

            // Game state recorder lifecycle — re-subscribe on every OnLoad (handles reverts)
            ctx.Phase = "game-state-recorder";
            stateRecorder?.Unsubscribe();
            if (!initialLoadDone)
                LoadExternalFiles(node);
            stateRecorder = new GameStateRecorder();
            stateRecorder.SeedFacilityCacheFromCurrentState();
            stateRecorder.Subscribe();
            // Subscribe() seeds the resource baselines from whichever currency singletons
            // exist right now, and OnLoad runs from the middle of KSP's own scenario-module
            // load pass - so on some scene loads one or more baselines are left NaN, and an
            // unseeded baseline eats the first real change of the scene instead of emitting
            // it. Top them up as soon as the singletons appear.
            StartCoroutine(SeedRecorderResourceBaselinesWhenReady(stateRecorder));

            ctx.Phase = "initial-baseline";
            SubscribeVesselLifecycleEvents();
            IEnumerator installBaselineFacilityRetry = CaptureInitialBaseline();
            if (installBaselineFacilityRetry != null)
                StartCoroutine(installBaselineFacilityRetry);
        }

        /// <summary>
        /// The plain rewind (Rewind-to-Launch, Warp-to-game-start): keeps memory's recordings and
        /// ledger and loads the rewind save's stock state. Returns before the refined classification.
        /// </summary>
        /// <summary>
        /// A time-travel load (<see cref="StockShadowTakeBack.IsTimeTravelLoad"/>) loads a stock
        /// state from <paramref name="loadedWorldUT"/>: every recording's stock-held stamp
        /// (<see cref="Recording.StockHeldVesselUT"/>) later than that describes a stock state
        /// the game no longer holds and is cleared (<see cref="PredictedTouchdownStockFate"/>).
        /// Reads every recording in memory, committed (superseded ones included: the stamp is
        /// bookkeeping on the object, not an effective-state question) and pending.
        /// </summary>
        private static void ForgetStockHeldVesselsAfterTimeTravel(LoadKind kind, double loadedWorldUT)
        {
            if (!StockShadowTakeBack.IsTimeTravelLoad(kind))
                return;
            var crashesAgain = new List<Recording>();
            PredictedTouchdownStockFate.ForgetStockHeldAfterTimeTravel(
                CollectStockFateBookkeepingRecordings(), loadedWorldUT, kind.ToString(), crashesAgain);
            if (crashesAgain.Count > 0)
                RecordingStore.BumpStateVersion();
            // The load's own recalculation walks these rows. A ledger still to be read from the
            // save re-derives them itself (MigrateKerbalAssignments).
            LedgerOrchestrator.RederiveCrewRows(crashesAgain, "TimeTravelLoad:" + kind);
        }

        /// <summary>
        /// <c>onPartCouple</c> or <c>onCrewBoardVessel</c>, whatever the recorder state:
        /// <paramref name="absorbed"/> (the event's <c>from</c> vessel) stops being a vessel of its
        /// own now. Its predicted endings note it (<see cref="PredictedTouchdownStockFate.NoteMergedAway"/>).
        /// Never throws.
        /// </summary>
        internal static void NoteStockFateVesselMerged(Vessel absorbed, Vessel into, string how)
        {
            if (absorbed == null || into == null || ReferenceEquals(absorbed, into) || absorbed.id == Guid.Empty)
                return;
            try
            {
                var crashesCalledOff = new List<Recording>();
                PredictedTouchdownStockFate.NoteMergedAway(
                    CollectStockFateBookkeepingRecordings(),
                    absorbed.id.ToString("N", CultureInfo.InvariantCulture),
                    Planetarium.GetUniversalTime(), how, into.vesselName, crashesCalledOff);
                if (crashesCalledOff.Count > 0)
                    RecordingStore.BumpStateVersion();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(PredictedTouchdownStockFate.LogTag,
                    $"Merged vessel not noted: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Every recording in memory the stock-held and merged-away stamps can sit on.</summary>
        private static List<Recording> CollectStockFateBookkeepingRecordings()
        {
            var recordings = new List<Recording>(RecordingStore.CommittedRecordings);
            for (int i = 0; i < RecordingStore.CommittedTrees.Count; i++)
            {
                RecordingTree tree = RecordingStore.CommittedTrees[i];
                if (tree?.Recordings != null)
                    recordings.AddRange(tree.Recordings.Values);
            }
            RecordingTree pending = PendingTreeSlot.PendingTree;
            if (pending?.Recordings != null)
                recordings.AddRange(pending.Recordings.Values);
            return recordings;
        }

        private void OnLoadFlowPlainRewind(OnLoadContext ctx)
        {
            ConfigNode node = ctx.Node;
            var recordings = ctx.Recordings;
            // Timeline break (design 3.15 step 5): a plain rewind keeps the in-memory
            // ledger and loads the rewind save's stock state. This branch returns
            // before the refined classification below, so it records its own break.
            // Both read the rewind save's WORLD UT, not the wound-back clock: the
            // world holds everything up to the save's own UT (and the held-through
            // UT it carries), so income earned in the lead window is not forgotten
            // (todo REWIND-LEAD-WINDOW-KSC-ACTIONS-LAND-IN-THE-FUTURE).
            ctx.Phase = "timeline-break";
            double rewindWorldUT = ResolvePlainRewindWorldUT(
                KerbalsModule.ReadLoadedSaveUT(), RewindContext.RewindSaveOwnClockUT,
                RewindContext.RewindSaveLedgerHeldThroughUT);
            // Its ledger too: the node here carries the session's.
            StockShadowTakeBack.NoteLoad(
                LoadKind.PlainRewind, rewindWorldUT, CaptureSequence.CurrentHighWater(),
                RewindContext.RewindSaveLedger);
            // Live-only income (design 3.15 step 9): the rewind save's stock state
            // forgets income no ledger channel converts that was earned after its UT.
            LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, rewindWorldUT);
            // A flag the player removed after the rewind save's UT stands in its world
            // again (or replay plants it at its moment).
            ReconcileRemovedReplayFlagsAtLoad(LoadKind.PlainRewind, rewindWorldUT);
            ReconcileAwayDrivesAtLoad(LoadKind.PlainRewind, rewindWorldUT);
            // The rewind save's stock state predates every later stock-held stamp.
            ForgetStockHeldVesselsAfterTimeTravel(LoadKind.PlainRewind, rewindWorldUT);

            ctx.Phase = "rewind";
            HandleRewindOnLoad(node, recordings);
            // The clock this rewind ends on, which the deferred adjustment sets after the load.
            MissionStore.RestampLoopsAheadOfClock(
                RecordingStore.RewindUTAdjustmentPending ? RecordingStore.RewindUTAdjustmentTargetUT : rewindWorldUT,
                RewatchSession.IsActive, "onload:plain-rewind");
            DropStaleLoadedSwitchSegmentSession(plainRewind: true, site: "onload:plain-rewind");
            ReconcileReadableSidecarMirrorsOnLoadIfDisabled();
            // The rewind save's vessels carry the names of its UT: re-apply the
            // decisions (design 7.6 step 1; a rewind keeps every rename, ruling 5).
            ctx.Phase = "vessel-names-apply";
            VesselNameStore.RunSpawnLinkBackfill("onload-tail:rewind");
            VesselNameStore.ApplyAll("onload-tail:rewind", VesselNameLiveScope.ProtosOnly);
            DiagnosticsComputation.EmitSceneLoadSnapshot(recordings.Count, HighLogic.LoadedScene.ToString());
            ctx.LoadedRecordingCount = recordings.Count;
            ctx.Status = "returned";
        }

        /// <summary>
        /// Every in-session load that is not a plain rewind: refines the kind (StockRevert,
        /// QuickloadFlight, InSessionOther; ReFlyStart and DiscardReFly keep their early kind) and
        /// reconciles memory's recordings and ledger with the loaded save.
        /// </summary>
        private void OnLoadFlowInSession(OnLoadContext ctx)
        {
            ConfigNode node = ctx.Node;
            var recordings = ctx.Recordings;
            EarlyLoadKind earlyLoadKind = ctx.EarlyLoadKind;
            var classification = ctx.Classification;

            // Restore an in-flight tree from the save file (if OnSave wrote one).
            // This stashes it into the pending-Limbo slot so the revert-detection
            // dispatch below can decide between "restore and resume" (quickload)
            // and "finalize and commit" (real revert).
            // Runs AFTER ParsekSettingsPersistence.ApplyTo so restored settings
            // affect the rest of OnLoad, but BEFORE revert detection so the
            // pending slot is populated when it runs.
            ctx.Phase = "active-tree-restore";
            bool activeTreeRestoredFromSave = TryRestoreActiveTreeNode(
                node, earlyLoadKind, HighLogic.LoadedScene == GameScenes.FLIGHT);
            bool pendingTreeRestoredFromSave = TryRestorePendingTreeNode(
                node, activeTreeRestoredFromSave);
            RecorderStateLog.RecState("OnLoad:active-tree-restored", CaptureScenarioRecorderState());
            // A tree restored from the save holds recorded names (ruling 10): put the display
            // names back before the revert dispatch and the tail compare names (design 7.6).
            ctx.Phase = "vessel-names-restored-tree-apply";
            VesselNameStore.ApplyNamesForLoad("onload:restored-trees:in-session");

            // Step B of the in-session handoff: rewind points of trees memory still holds
            // committed come from memory, the rest from the save. After the restores
            // above, so the committed set it partitions by is the one this load keeps.
            ctx.Phase = "in-session-handoff-step-b";
            ApplyInSessionStagedStateHandoffStepB();

            ctx.Phase = "revert-classification";

            // Count tree recordings from saved tree nodes for accurate revert
            // detection. Pure node arithmetic, extracted so the rule is testable.
            int savedTreeRecCount = CountSavedCommittedRecordingNodes(node);

            // FLIGHT→FLIGHT can be a revert, a quickload, or a vessel switch.
            // The event-based revert detector below owns the distinction; the
            // FLIGHT→FLIGHT boolean alone is not enough to classify the load.
            bool isFlightToFlight = lastOnSaveScene == GameScenes.FLIGHT
                                    && HighLogic.LoadedScene == GameScenes.FLIGHT;
            // vesselSwitchPending must be BOTH set AND fresh. EVA events
            // fire onVesselSwitching without causing a scene reload, so
            // the raw flag can sit sticky for thousands of frames before
            // the next unrelated quickload consumes it — the staleness
            // check prevents an EVA-then-F9 sequence from being
            // mis-identified as a tracking-station vessel switch and
            // routed into FinalizeLimboForRevert (post-PR #163 playtest
            // bug; see CHANGELOG for full narrative).
            int currentFrame = ReadUnityFrameCountCore();
            bool vesselSwitchFlagFresh = IsVesselSwitchFlagFresh(
                vesselSwitchPending, vesselSwitchPendingFrame,
                currentFrame, VesselSwitchPendingMaxAgeFrames);
            bool isVesselSwitch = isFlightToFlight && vesselSwitchFlagFresh;
            if (vesselSwitchPending && !vesselSwitchFlagFresh)
            {
                int age = currentFrame - vesselSwitchPendingFrame;
                ParsekLog.Info("Scenario",
                    $"vesselSwitchPending flag stale ({age} frames old, " +
                    $"max {VesselSwitchPendingMaxAgeFrames}) — " +
                    "treating FLIGHT→FLIGHT as quickload, not vessel switch");
            }
            vesselSwitchPending = false; // consume the flag regardless
            int vesselSwitchFlagAgeOnConsume =
                vesselSwitchPendingFrame >= 0
                    ? currentFrame - vesselSwitchPendingFrame
                    : -1;
            vesselSwitchPendingFrame = -1;

            // UT-backwards signal (Bug A). F5 followed by flight and then F9
            // is indistinguishable from a normal FLIGHT→FLIGHT scene change
            // on every recording-count-based signal when F5 happens post-merge
            // (both sides have equal counts). The one unambiguous fingerprint
            // is that Planetarium UT regresses
            // between OnSceneChangeRequested and OnLoad — a quickload /
            // revert / rewind is the only legitimate way that happens.
            // Captured in ParsekFlight.OnSceneChangeRequested via
            // StampSceneChangeRequestedUT; consumed exactly once here.
            // Planetarium.fetch can theoretically be null during early
            // OnLoad in non-flight scenes; if so we have no clock to
            // compare and must NOT report a UT regression (would false-
            // positive a discard against any non-zero preChangeUT).
            bool planetariumReady = Planetarium.fetch != null;
            double loadedUT = planetariumReady
                ? Planetarium.GetUniversalTime()
                : 0.0;
            double preChangeUT = lastSceneChangeRequestedUT;
            lastSceneChangeRequestedUT = -1.0; // consume regardless of outcome
            bool utWentBackwards = planetariumReady && IsQuickloadOnLoad(
                preChangeUT, loadedUT, UtBackwardsEpsilon);

            // Contradict a stale-but-fresh-classified vessel-switch flag on
            // quickload: the frame-count heuristic can mis-classify under
            // low render FPS, and even when it's correct, a quickload must
            // always win over a vessel-switch interpretation.
            if (utWentBackwards && isFlightToFlight && isVesselSwitch)
            {
                ParsekLog.Info("Scenario",
                    "OnLoad: UT went backwards " +
                    $"({preChangeUT.ToString("F2", CultureInfo.InvariantCulture)} → " +
                    $"{loadedUT.ToString("F2", CultureInfo.InvariantCulture)}) — " +
                    "forcing isVesselSwitch=false for quickload classification " +
                    $"(flag was fresh at age={vesselSwitchFlagAgeOnConsume} frames; " +
                    $"cap={VesselSwitchPendingMaxAgeFrames})");
                isVesselSwitch = false;
            }

            // Bug #300: on first-ever flight (no prior commits), recording
            // counts are zero on both sides. The distinguishing signal is that
            // TryRestoreActiveTreeNode returned false (the launch quicksave
            // has no active tree) yet a Limbo tree persists from the
            // StashActiveTreeAsPendingLimbo call before this OnLoad.
            // Quickloads (F5/F9) always have an active tree in the save file
            // because OnSave writes it, so activeTreeRestoredFromSave=true.
            bool hasOrphanedLimboTree = ComputeHasOrphanedLimboTree(
                PendingTreeSlot.HasPendingTree,
                PendingTreeSlot.PendingTreeStateValue,
                activeTreeRestoredFromSave);
            // #434: event-based revert detection. GameEvents.OnRevertTo{Launch,Prelaunch}FlightState
            // fires synchronously inside FlightDriver.RevertToLaunch / RevertToPrelaunch,
            // BEFORE HighLogic.LoadScene, so by the time OnLoad runs the flag is set.
            // We consume it here; any later OnLoad (e.g. an F9 into a pre-revert flight
            // quicksave) sees RevertKind.None and classifies as a plain quickload resume.
            var revertKind = RevertDetector.Consume("ParsekScenario.OnLoad");
            // BUG-H: consume the revert-target whitelist together with the kind so the
            // captured static can never leak into a later OnLoad (e.g. a revert event that
            // this load classifies as a vessel switch). Only used below when isRevert.
            HashSet<uint> revertTargetPids = RevertDetector.ConsumeRevertTargetVesselPids();
            bool isRevert = ComputeIsRevertOnLoad(isVesselSwitch, revertKind);
            ParsekLog.Verbose("Scenario",
                $"OnLoad: revert detection — revertKind={revertKind}, " +
                $"savedTreeRecs={savedTreeRecCount}, " +
                $"memoryRecordings={recordings.Count}, lastOnSaveScene={lastOnSaveScene}, " +
                $"isFlightToFlight={isFlightToFlight}, isVesselSwitch={isVesselSwitch}, isRevert={isRevert}, " +
                $"pendingTreeState={PendingTreeSlot.PendingTreeStateValue}, " +
                $"activeTreeRestoredFromSave={activeTreeRestoredFromSave}, " +
                $"pendingTreeRestoredFromSave={pendingTreeRestoredFromSave}, " +
                $"hasOrphanedLimboTree={hasOrphanedLimboTree}");

            // Refined load kind: the revert detector has run, so an in-session load now
            // splits into StockRevert / QuickloadFlight / InSessionOther. Every consumer
            // of the refined kind sits below this line.
            LoadKind refinedLoadKind = LoadReconcilePolicy.ClassifyRefined(
                earlyLoadKind, isRevert, isFlightToFlight, utWentBackwards);
            ctx.RefinedLoadKind = refinedLoadKind;
            LoadedAs = refinedLoadKind;
            if (earlyLoadKind == EarlyLoadKind.InSession)
                LogLoadClassification(earlyLoadKind, refinedLoadKind, classification);

            // The saveStamp canary (design 4.1): an in-session read of a save this
            // process did not write last is a load no stock path announced. One Warn;
            // the classification stands.
            CheckLoadedSaveStamp(node, refinedLoadKind);

            // Timeline break (design 3.15 step 5): a load that keeps the in-memory
            // ledger and loads an earlier stock state makes stock forget every credit
            // after the loaded UT, so a later live repeat of one is a duplicate payment.
            // The loaded world's UT: the loaded clock raised to the held-through UT the
            // prologue installed from this save (a save written inside a Rewind-to-Launch
            // lead window holds everything up to it).
            double loadedWorldUT = LedgerHeldWindow.ResolveLedgerNowUT(KerbalsModule.ReadLoadedSaveUT());
            StockShadowTakeBack.NoteLoad(
                refinedLoadKind, loadedWorldUT, CaptureSequence.CurrentHighWater(), SavedLedgerNode(node));
            // Live-only income (design 3.15 step 9): the same load forgets income no
            // ledger channel converts that was earned after the loaded UT. A cheat row the
            // loaded state already held (an earlier rewind kept it) stays: a revert or a
            // backwards load undoes only the cheats made after that state was saved.
            LiveOnlyIncome.DropAfterTimeTravelLoad(refinedLoadKind, loadedWorldUT,
                ResolveRowsHeldByLoadedState(refinedLoadKind, revertKind, node));
            // And the vessels a race save noted as destroyed outside a recording since that state.
            ReconcileVesselEndsAtLoad(refinedLoadKind, loadedWorldUT,
                () => ResolveRowsHeldByLoadedState(refinedLoadKind, revertKind, node));
            // The same load forgets the player's flag removals after the loaded UT.
            ReconcileRemovedReplayFlagsAtLoad(refinedLoadKind, loadedWorldUT);
            // And what unloaded ships drove after it.
            ReconcileAwayDrivesAtLoad(refinedLoadKind, loadedWorldUT);
            // A stock revert forgets the unrecorded departures of the reverted flight.
            ReconcileUnrecordedDeparturesAtLoad(refinedLoadKind, loadedWorldUT, revertKind);
            // And it forgets every vessel stock held after the loaded UT (a predicted
            // touchdown's craft is then not in this timeline yet; its replay spawns it).
            ForgetStockHeldVesselsAfterTimeTravel(refinedLoadKind, loadedWorldUT);

            // Vessel names (design 7.6, ruling 5): a stock revert or Discard Re-fly cancels
            // the current flight epoch, and with it the stock renames made inside it.
            // Before the OnLoad tail re-applies the decisions to recordings and protos.
            if (LoadReconcilePolicy.Decide(refinedLoadKind, LoadStateCategory.VesselNames).Action
                == LoadReconcileAction.MemoryUndoRevertedFlight)
            {
                ctx.Phase = "vessel-names-revert-undo";
                VesselNameStore.UndoCurrentFlightEpoch("onload:" + refinedLoadKind);
            }

            // Capture the launch UT for the editor-revert orphan-prune boundary. A fresh
            // launch from the editor (NEW_FROM_FILE / NEW_FROM_CRAFT_NODE) enters FLIGHT
            // with loadedUT == the launch instant, regardless of launch site (KSC
            // pad/runway, Making History Desert/Woomerang) or game mode. A non-fresh
            // flight load (quickload-resume) clears the static so a stale value can't
            // over-prune a later editor revert. Revert loads (isRevert) and non-flight
            // loads leave the static untouched so the captured launch UT survives until
            // the matching Revert-to-editor reads it.
            OnLoadPhaseApplyFreshLaunchUtDecision(isRevert, isVesselSwitch, loadedUT);

            // Discard stashed-this-transition recordings on quickload (Bug A).
            // Must run BEFORE the isRevert branch at line ~580, because the
            // revert branch consumes PendingStashedThisTransition for its own
            // "keep across revert" logic. For a pure F5/F9 after a merged
            // tree, isRevert=false, so the existing revert-branch discard path
            // never runs — this is why the bug manifested in the 2026-04-09 playtest.
            //
            // #434 follow-up (2026-04-17): skip this on revert. Revert-to-Launch is
            // always `utWentBackwards && isFlightToFlight`, so without the !isRevert
            // guard the hard-discard path ran first and deleted sidecar files +
            // purged tagged events, defeating the soft-unstash invariant established
            // in the isRevert branch below. Observed in
            // `logs/2026-04-17_2158_revert-stress-test`: recording 4f2a8438's .prec /
            // _ghost.craft files were deleted before `UnstashPendingTreeOnRevert`
            // could run, which would break F9-from-flight-quicksave in any playthrough
            // where the user F5'd during the doomed flight. Gate extracted to
            // ShouldRunQuickloadDiscard so the contract is unit-testable.
            //
            // Re-Fly retry has the same quickload shape, but during the pre-marker
            // invoke window the session is represented by RewindInvokeContext.Pending.
            // The gate treats that pending invoke as active so the RP quicksave and
            // pending tree survive until RewindInvoker.ConsumePostLoad recreates the
            // marker and resumes the session.
            //
            // The pending-science half reads the policy table. Wherever this gate
            // passes, the refined kind is QuickloadFlight (Clear): an early ReFlyStart
            // keeps RewindInvokeContext.Pending set, so the gate refuses; an early
            // DiscardReFly only matches a Space Center / editor load, so
            // isFlightToFlight is false; an in-session load with the clock backwards,
            // FLIGHT->FLIGHT and no revert refines to QuickloadFlight.
            if (ShouldRunQuickloadDiscard(utWentBackwards, isFlightToFlight, isRevert))
            {
                DiscardStashedOnQuickload(preChangeUT, loadedUT,
                    clearPendingScience: LoadReconcilePolicy.Decide(
                        refinedLoadKind, LoadStateCategory.PendingScience).Action
                        == LoadReconcileAction.Clear);
            }

            RecorderStateLog.RecState(
                isRevert ? "OnLoad:revert-decided=Y" : "OnLoad:revert-decided=N",
                CaptureScenarioRecorderState());
            if (isFlightToFlight && !isRevert && !isVesselSwitch)
            {
                ParsekLog.Info("Scenario",
                    "OnLoad: FLIGHT→FLIGHT without revert indicators — treating as quickload / scene reload, not revert");
            }

            // Collect spawned vessel PIDs + names BEFORE restore resets them.
            // Only on revert — on normal scene changes the spawned vessels are
            // legitimate and must not be cleaned up.
            // Guard: if cleanup data was already set by a prior rewind path,
            // do NOT overwrite — the rewind path's data is authoritative.
            // (After rewind, ResetAllPlaybackState zeros spawn tracking, so
            // CollectSpawnedVesselInfo returns empty here and would clobber
            // the rewind data with null.)
            if (isRevert)
            {
                ctx.Phase = "revert-cleanup";
                ArmRevertCleanupData(RewindLauncher.CollectSpawnedVesselInfo);

                // Clear pending tree/recording from a PREVIOUS flight — dialog was shown
                // but user reverted before acting on it. Prevents OnFlightReady fallback
                // from showing the dialog again (#64).
                // However, if the pending was stashed during THIS scene transition
                // (OnSceneChangeRequested → StashPendingTree), it is fresh and must
                // survive long enough for the current OnLoad to classify it correctly.
                // On true revert the later soft-unstash branch below clears it again;
                // on quickload/non-revert paths other dispatch owns it.
                OnLoadPhaseApplyRevertPendingTreeDisposition();

                // The reverted flight's rewind points left the list in step B; their quicksave
                // files go now (owner ruling 2026-11-21), unless a save still names them.
                DeleteRevertedFlightRewindPointFiles(refinedLoadKind);
            }

            // Restore tree recording mutable state from RECORDING_TREE nodes.
            // First, reset ALL tree recordings' spawn-tracking fields to defaults, so
            // VesselSpawned/SpawnedPid/etc. never carry over from a flight whose
            // vessels a revert undid; the tree-state-restore loop below then puts
            // back what the saved RECORDING_TREE nodes say. Those nodes are present
            // on revert too: the launch/prelaunch GameBackup the revert loads was
            // written through OnSave, so it carries every tree committed before the
            // launch. Terminal verdicts are NOT reset here: a committed recording's
            // terminalState is recorded content (see
            // ResetTreeRecordingMutableStateForLoad).
            ctx.Phase = "tree-mutable-state";
            ResetTreeRecordingMutableStateForLoad(recordings);

            // Strip orphaned spawned vessels from flightState on revert.
            // These vessels were spawned by Parsek in a previous flight but their
            // tracking was lost when spawn flags were reset. Without stripping,
            // they contaminate the next launch quicksave and persist across reverts.
            //
            // BUG-H: this is launch-identity-aware AND scoped to the reverted flight.
            // The deletion decision matches a vessel against a recording's spawn endpoint
            // by pid+launch-Guid (never name alone) and only removes vessels that appeared
            // DURING the reverted flight (not in the revert-target launch/prelaunch
            // quicksave whitelist). A stock revert must only undo the current launch — it
            // must never delete a real, separately-launched craft from an unrelated mission
            // that merely reuses the craft-baked name/pid of a recording. The strip fails
            // closed when the scope whitelist is unavailable.
            if (isRevert)
            {
                ctx.Phase = "revert-strip";
                // Preserve for the OnFlightReady belt-and-suspenders cleanup (FLIGHT->FLIGHT
                // launch revert recovers LOADED vessels, which OnLoad's protoVessel strip
                // does not see). Null is a meaningful "fail-closed" scope there too.
                RewindLauncher.PendingRevertPreExistingPids = revertTargetPids;

                var flightState = HighLogic.CurrentGame?.flightState;
                if (flightState != null)
                {
                    var allCommitted = RecordingStore.CollectAllCommittedRecordings();
                    StripOrphanedSpawnedVessels(
                        flightState.protoVessels, allCommitted,
                        matchSource: false, skipPrelaunch: true,
                        requireWhitelist: true, preExistingWhitelist: revertTargetPids);
                }
                ReleaseRevertCleanupOutsideFlight(HighLogic.LoadedScene);
            }

            // Rescue crew orphaned by vessel stripping (#116)
            if (isRevert && HighLogic.CurrentGame?.flightState != null)
                CrewReservationManager.RescueOrphanedCrew(
                    HighLogic.CurrentGame.flightState.protoVessels);

            // Then restore from saved tree nodes (present on scene change and on revert:
            // the revert target was written through OnSave at launch).
            ctx.Phase = "tree-state-restore";
            ConfigNode[] savedTreeNodes = node.GetNodes("RECORDING_TREE");
            if (savedTreeNodes.Length > 0)
            {
                // Rebuild tree mutable state from saved tree nodes.
                // Skip active-tree (in-flight) marker nodes: their recordings live
                // in pending-Limbo and are not in `recordings` (the committed list).
                // Matching against `recordings` would harmlessly fail today, but
                // the defensive skip avoids future refactors conflating the two.
                foreach (var savedTreeNode in savedTreeNodes)
                {
                    if (IsActiveTreeNode(savedTreeNode)) continue;
                    if (IsPendingTreeNode(savedTreeNode)) continue;

                    ConfigNode[] savedTreeRecNodes = savedTreeNode.GetNodes("RECORDING");
                    foreach (var savedTreeRecNode in savedTreeRecNodes)
                    {
                        string savedRecId = savedTreeRecNode.GetValue("recordingId");
                        if (string.IsNullOrEmpty(savedRecId)) continue;

                        // Find the in-memory recording by ID and restore mutable state
                        for (int i = 0; i < recordings.Count; i++)
                        {
                            if (recordings[i].RecordingId == savedRecId)
                            {
                                string pidStr = savedTreeRecNode.GetValue("spawnedPid");
                                uint savedPid = 0;
                                if (pidStr != null)
                                    uint.TryParse(pidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out savedPid);
                                recordings[i].SpawnedVesselPersistentId = savedPid;
                                // Keep the VesselSpawned flag in sync with the spawned-pid invariant
                                // so the scene-enter resume path's filter matches after save/load.
                                recordings[i].VesselSpawned = savedPid != 0;

                                RestorePersistedSpawnDeathCount(recordings[i], savedTreeRecNode);

                                string resIdxStr = savedTreeRecNode.GetValue("lastResIdx");
                                int resIdx = -1;
                                if (resIdxStr != null)
                                    int.TryParse(resIdxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out resIdx);
                                recordings[i].LastAppliedResourceIndex = resIdx;

                                // BUG-C: re-restore the durable terminal-orbit
                                // cannot-spawn-safely abandon that the tree-mutable-state
                                // reset cleared above. This in-session ("returned-scene-
                                // change" / quickload) path reconciles the in-memory
                                // committed recordings rather than rebuilding them via
                                // RecordingTreeRecordCodec, so without this a known-dead
                                // terminal-orbit vessel re-spawns after every scene change.
                                RestorePersistedTerminalAbandon(recordings[i], savedTreeRecNode);
                                RestorePersistedSpawnedDebrisGone(recordings[i], savedTreeRecNode);

                                break;
                            }
                        }
                    }
                }
            }

            // The dock marks of a docking this load undid go with it, before the holds below read
            // which vessel each recording hands on.
            ClearDockMarksUndoneByLoad(refinedLoadKind, node, recordings);

            // Reconcile spawn state after all restore + strip operations (#168).
            // If a recording's SpawnedVesselPersistentId points to a vessel that was
            // stripped, reset the PID so the vessel can be re-spawned at the correct time.
            // BUG-H: guid-aware — a surviving same-pid vessel from a DIFFERENT launch does
            // not keep the recording's spawn state alive (it would otherwise block re-spawn).
            if (isRevert)
            {
                var flightStateForReconcile = HighLogic.CurrentGame?.flightState;
                if (flightStateForReconcile != null)
                    ReconcileSpawnStateAfterStrip(
                        CollectSurvivingVesselIdentities(flightStateForReconcile.protoVessels),
                        recordings);
            }

            // The Discard Re-fly lands in the rewind point's world: hold back what the
            // committed future uses there, as a plain rewind does (rewind design 10.13).
            // After the spawn-state restore above, so the claims the hold releases stay
            // released.
            if (refinedLoadKind == LoadKind.DiscardReFly)
            {
                ctx.Phase = "discard-refly-vessel-holds";
                ApplyDiscardReFlyVesselHolds(recordings, KerbalsModule.ReadLoadedSaveUT());
            }
            // A stock revert lands in the launch world while the committed trees stay in memory:
            // hold what a tree committed during the reverted flight uses after the reverted clock
            // (rewind design 1.8 rule 5), adding to the holds memory kept. Into FLIGHT the vessel
            // list is left alone (stock focuses by index after this OnLoad); the flight load's
            // hold restore despawns the held vessels.
            else if (refinedLoadKind == LoadKind.StockRevert)
            {
                ctx.Phase = "revert-vessel-holds";
                ApplyStockRevertVesselHolds(recordings, KerbalsModule.ReadLoadedSaveUT(), HighLogic.LoadedScene);
            }

            // The revert prune's launch boundary, read by the route reconcile below.
            double revertPruneCutoffUTForRoutes = double.NaN;
            if (isRevert)
            {
                ctx.Phase = "revert-milestones";
                // Restore milestone mutable state from .sfs.
                // resetUnmatched: true — milestones created after the launch quicksave
                // (not in the saved state) must be reset to unreplayed (-1). Hidden
                // branch exclusion now comes from recording-id visibility, not a
                // synthetic epoch bump.
                MilestoneStore.RestoreMutableState(node, resetUnmatched: true);

                // #434: Revert is a player declaration that "this mission never happened."
                // Soft-unstash the pending tree — clear the slot but preserve sidecar files
                // and event state so that a quicksave taken during the flight can still be
                // F9'd back into (the ACTIVE_TREE node in that quicksave refers to the same
                // recording ids, and both persistent.sfs and sidecars survive KSP's revert).
                // Events stay in-memory and on-disk; recording-id visibility filters
                // them out of the post-revert ledger walks until a matching quickload
                // restores the tree.
                //
                // This runs BEFORE the limbo-dispatch block below — clearing the pending
                // slot short-circuits the finalize/restore paths because the tree is gone.
                //
                // Call UnstashPendingTreeOnRevert unconditionally — even with no pending
                // tree, the method clears any in-flight PendingScienceSubjects captured
                // after the launch quicksave, which otherwise would leak onto the next
                // committed recording. (The function no-ops cleanly when both the tree and
                // the subject list are empty.) Only show the screen message when a tree
                // was actually unstashed, since the user's only observable action was the
                // revert itself.
                PendingTreeSlot.UnstashPendingTreeOnRevert();

                // Drop orphan ledger actions earned live during the reverted flight that
                // carry no recording id (e.g. launch-pad science transmitted during the
                // PRELAUNCH window before auto-record starts, their milestone rewards, and
                // the vessel rollout spend). UnstashPendingTreeOnRevert only filters
                // recording-tied actions; these untagged ones would otherwise be
                // re-applied by the recalc below, overriding stock KSP's revert. The
                // cutoff is the launch UT (see ResolveRevertPruneCutoff): Revert-to-Launch
                // uses loadedUT (the rewound clock == launch UT) and keeps the rollout on
                // the pad (exclusive); Revert-to-editor does not rewind, so it anchors on
                // the captured fresh-launch UT (site/mode independent), falling back to the
                // VesselRollout-spend UT, and refunds the rollout (inclusive).
                bool pruneInclusive;
                double editorBoundaryUT = ResolveEditorRevertBoundaryUT(
                    currentFlightLaunchUT, Ledger.GetLatestUntaggedVesselBuildUT());
                double pruneCutoffUT = ResolveRevertPruneCutoff(
                    revertKind, loadedUT, editorBoundaryUT, out pruneInclusive);
                // Route events are not ledger rows: the in-session route reconcile below
                // retires the reverted flight's at the loaded save's own clock (raised to the
                // save's route state floor); this cutoff stands in only when that clock is
                // unreadable (RouteLoadReconcile.ResolveCutoffUT).
                int prunedOrphans = PruneRevertedFlightLedgerRows(
                    pruneCutoffUT, pruneInclusive, revertKind);
                revertPruneCutoffUTForRoutes = pruneCutoffUT;
                if (prunedOrphans > 0)
                    ParsekLog.Info("Scenario",
                        $"Revert ({revertKind}): pruned {prunedOrphans} untagged ledger action(s) " +
                        $"{(pruneInclusive ? "at/after" : "after")} launchUT=" +
                        $"{pruneCutoffUT.ToString("R", CultureInfo.InvariantCulture)} " +
                        "(launch-pad/PRELAUNCH currency earned before auto-record)");
                // The reverted flight's strategy conversion rows carry its own
                // (never-committed) recording tag, so the orphan prune above skips them.
                LedgerOrchestrator.PruneRevertedFlightStrategyConversionRows(
                    pruneCutoffUT, pruneInclusive);

                // Schedule committed resource deduction (singletons may not be ready yet)
                ParsekLog.Verbose("Scenario", "Scheduling budget deduction coroutine (singletons may not be ready yet)");
                budgetDeductionApplied = false;
                StartCoroutine(ApplyBudgetDeductionWhenReady());
            }
            else
            {
                ctx.Phase = "scene-milestones";
                // Scene change — restore milestone state without resetting unmatched.
                MilestoneStore.RestoreMutableState(node);
                ParsekLog.Verbose("Scenario", "Scene change — milestone state restored (resetUnmatched=false)");
            }

            // Dispatch pending-Limbo trees (Bug C fix: quickload-resume).
            // The tree was stashed without finalization in StashActiveTreeAsPendingLimbo
            // (Limbo) or pre-transitioned for a vessel switch in
            // StashActiveTreeForVesselSwitch (LimboVesselSwitch — bug #266).
            // #434: on revert the block above already discarded the pending tree, so
            // HasPendingTree will be false here and the dispatch is skipped entirely.
            ctx.Phase = "limbo-dispatch";
            ClearPendingQuickloadResumeContext();
            if (PendingTreeSlot.HasPendingTree
                && (PendingTreeSlot.PendingTreeStateValue == PendingTreeState.Limbo
                    || PendingTreeSlot.PendingTreeStateValue == PendingTreeState.LimboVesselSwitch))
            {
                RecorderStateLog.RecState("OnLoad:limbo-dispatched", CaptureScenarioRecorderState());
                var pendState = PendingTreeSlot.PendingTreeStateValue;
                var limboOutcome = ClassifyLimboDispatch(isVesselSwitch, pendState);
                if (limboOutcome == LimboDispatchOutcome.VesselSwitchRestore)
                {
                    // Bug #266: tree was pre-transitioned at stash time. Just defer
                    // to OnFlightReady for the vessel-switch restore coroutine, which
                    // reinstalls the tree and (optionally) promotes the new active
                    // vessel from BackgroundMap.
                    ClearPendingQuickloadResumeContext();
                    ScheduleActiveTreeRestoreOnFlightReady = ActiveTreeRestoreMode.VesselSwitch;
                    ParsekLog.Info("Scenario",
                        $"OnLoad: pending-LimboVesselSwitch tree '{PendingTreeSlot.PendingTree?.TreeName}' " +
                        "deferred to OnFlightReady for vessel-switch restore (#266)");
                }
                else if (limboOutcome == LimboDispatchOutcome.SafetyNetFinalize)
                {
                    // Safety net: Limbo state (NOT LimboVesselSwitch) but the
                    // OnLoad classifier still says vessel switch. This means the
                    // stash path missed the vessel-switch detection (e.g.
                    // pendingTreeDockMerge bailed out, or vesselSwitchPending was
                    // set after FinalizeTreeOnSceneChange ran). Fall back to the
                    // pre-#266 finalize behavior — better to lose the tree than
                    // to leak a half-transitioned state into the restore path.
                    // The bug #278 fix applies here too: surviving leaves keep
                    // their real situation, since this safety-net path is the
                    // exact case where vessels ARE still loaded in FlightGlobals
                    // (it's a vessel switch, not a quickload — no scene reset).
                    FinalizePendingLimboTreeForRevert();
                    ClearPendingQuickloadResumeContext();
                    ParsekLog.Info("Scenario",
                        "OnLoad: Limbo tree finalized on vessel switch (safety-net path; " +
                        "stash didn't pre-transition — usually means a guard at stash " +
                        "time bailed out, see #266)");
                }
                else
                {
                    // Quickload or cold-start resume: defer restore to OnFlightReady.
                    // ParsekFlight.RestoreActiveTreeFromPending picks up the
                    // pending-Limbo tree and wires a fresh recorder to it.
                    ConfigurePendingQuickloadResumeContext(
                        PendingTreeSlot.PendingTree,
                        refinedLoadKind);
                    ScheduleActiveTreeRestoreOnFlightReady = ActiveTreeRestoreMode.Quickload;
                    ParsekLog.Info("Scenario",
                        $"OnLoad: pending-Limbo tree '{PendingTreeSlot.PendingTree?.TreeName}' " +
                        "deferred to OnFlightReady for quickload-resume");
                }
            }

            // Handle pending recordings on non-revert scene exits to non-flight scenes.
            // The pre-transition merge dialog (SceneExitInterceptor) is the
            // primary path; this OnLoad path commits whatever a flight-exit left
            // pending (one that bypassed our HighLogic.LoadScene prefix: KSP
            // version drift, a foreign mod patch). It never asks: leaving a flight
            // commits (owner ruling 2026-11-01), and the deferred merge dialog
            // that used to ask here under autoMerge OFF was retired 2026-11-06
            // (todo GUI-D5); AutoCommitPendingTreeOutsideFlight still reads the
            // setting to pick its commit fidelity.
            ctx.Phase = "pending-outside-flight";
            if (!isRevert && HighLogic.LoadedScene != GameScenes.FLIGHT)
            {
                {
                    // #88 folded: landed/splashed no longer forces an approval
                    // dialog under autoMerge — the silent commit is now
                    // full-fidelity (spawn-at-end preserved), so it is safe for
                    // surviving vessels.

                    // Auto-discard idle-on-pad before auto-commit. Only for
                    // Finalized trees (Limbo trees are resume-flow stashes).
                    if (PendingTreeSlot.HasPendingTree
                        && PendingTreeSlot.PendingTreeStateValue == PendingTreeState.Finalized
                        && ParsekFlight.IsTreeIdleOnPad(PendingTreeSlot.PendingTree))
                    {
                        ParsekLog.Info("Scenario", "Idle on pad at scene exit — auto-discarding tree");
                        DiscardPendingTreeAndRecalculate(
                            "scene-exit idle-on-pad auto-discard");
                        // With auto-merge on the way out of the flight asks nothing, so the
                        // discard, and its one line, come here (S12-G5).
                        SettledSceneNotices.PostAfterLoad(ParsekFlight.IdleOnPadDiscardMessage);
                    }

                    // Silent auto-commit: full-fidelity MergeCommit when the tree
                    // qualifies (Finalized, no active re-fly, real scene), else the
                    // lightweight ghost-only commit. Resources were applied live
                    // during the flight we are exiting (!isRevert checked upstream),
                    // so the tree is marked applied to disarm the lump-sum replay.
                    AutoCommitPendingTreeOutsideFlight("scene-exit");
                }
            }

            // Routes on a load back in time (LoadReconcilePolicy Routes cells): RouteStore and
            // the route event log stay in memory across an in-session load, so an F9, a stock
            // revert or the Discard Re-fly load runs the go-back rewind's reconcile keyed to the
            // loaded save, and any other in-session load does when route state lies after the
            // save. Removes events only, never adds one, so it is OnLoad-safe.
            // The Discard Re-fly's node carries the abandoned session's routes, so that load
            // reads the copy its handler took of the rewind point's.
            ctx.Phase = "route-load-reconcile";
            double loadedSaveUTForRoutes = KerbalsModule.ReadLoadedSaveUT();
            try
            {
                Logistics.RouteLoadReconcile.ReconcileAtInSessionLoad(
                    refinedLoadKind,
                    Logistics.RouteLoadReconcile.ResolveCutoffUT(
                        refinedLoadKind, loadedSaveUTForRoutes, revertPruneCutoffUTForRoutes),
                    loadedSaveUTForRoutes,
                    Logistics.RouteLoadReconcile.ResolveSavedRouteNode(
                        refinedLoadKind, node, ctx.DiscardReFlyRouteState));
            }
            catch (Exception ex)
            {
                ParsekLog.Error(LoadReconcilePolicy.LogTag,
                    $"Route reconcile at in-session load threw {ex.GetType().Name}: {ex.Message}; " +
                    $"routes left as they were (kind={refinedLoadKind})");
            }
            Logistics.RouteEventLog.LogWalkSummary();

            ctx.Phase = "ledger-recalculate";
            // The ledger walks at the LOADED save's clock: inside a Space Center OnLoad
            // Planetarium still reads the clock from before the load (QL-1 measured
            // 1000.10 against the quicksave's 409.9), which would walk the committed
            // rows the load moved back in front of the clock as if already reached.
            double ledgerClockUT = ResolveInSessionLoadLedgerClockUT(
                loadedSaveUTForRoutes, planetariumReady, loadedUT);
            double inSessionLedgerCutoffUT = double.IsNaN(ledgerClockUT) ? loadedUT : ledgerClockUT;
            // A Discard Re-fly load lands on the rewind point's pools after a session whose
            // Re-Fly start walked the whole ledger (committed future included), so its first
            // patch is a time-travel patch like the merge dialog's discard: it writes the
            // ledger at the loaded clock and re-baselines the stock pool reference instead of
            // measuring a leak (LoadReconcilePolicy, StockPoolReference category;
            // REFLY-DISCARD-AFTER-REWIND-LOSES-COMMITTED-FUTURE).
            bool inSessionLedgerUsedCutoff = RecalculateLedgerForInSessionLoad(
                isRevert, HighLogic.LoadedScene, !double.IsNaN(ledgerClockUT),
                inSessionLedgerCutoffUT,
                planetariumReady ? loadedUT : double.NaN,
                reFlyDiscard: refinedLoadKind == LoadKind.DiscardReFly);
            // KSP loads the save's SCENARIO modules in file order, and R&D and
            // Reputation usually come after this one: the patch above skipped
            // their pools, and their own OnLoad then installs the save's values.
            // Patch again once every currency module has loaded.
            CurrencySingletons expectedCurrency = CurrencyScenarioReadiness.ExpectedForCurrentGame();
            CurrencySingletons presentCurrency = CurrencyScenarioReadiness.PresentNow();
            CurrencySingletons loadedCurrency = CurrencyScenarioReadiness.LoadedNow();
            if (ShouldRepatchAfterInSessionLoad(expectedCurrency, presentCurrency, loadedCurrency))
            {
                ParsekLog.Info("Scenario",
                    $"OnLoad: in-session ledger patch ran before the currency modules loaded " +
                    $"(expected={CurrencyScenarioReadiness.Format(expectedCurrency)} " +
                    $"present={CurrencyScenarioReadiness.Format(presentCurrency)} " +
                    $"loaded={CurrencyScenarioReadiness.Format(loadedCurrency)}); " +
                    "scheduling a re-patch once they have");
                StartCoroutine(RepatchAfterInSessionLoadWhenCurrenciesLoaded(
                    inSessionLedgerUsedCutoff, inSessionLedgerCutoffUT,
                    refinedLoadKind == LoadKind.DiscardReFly));
            }
            if (KerbalLoadRepairDiagnostics.IsActive)
                KerbalLoadRepairDiagnostics.EmitAndReset();
            ParsekLog.Info("Scenario", $"{(isRevert ? "Revert" : "Scene change")} — preserving {recordings.Count} session recordings");
            OnLoadFlowTailSweep(ctx);

            // The sweep runs after this branch's ledger recalculation: when it discarded a
            // zombie attempt (rewind design section 2.12 Rule 3), walk the ledger again so
            // the patched career no longer carries its rows, nor what it earned into the
            // pools of a save written during its session (it files rows only at merge).
            if (LoadTimeSweep.SweepDiscardedAnAttempt(
                    LoadTimeSweep.LedgerRowsRemovedByLastRun, LoadTimeSweep.ZombiesDiscardedByLastRun))
            {
                ctx.Phase = "load-time-sweep-recalculate";
                ParsekLog.Info("Scenario",
                    $"OnLoad: load-time sweep discarded {LoadTimeSweep.ZombiesDiscardedByLastRun} zombie attempt recording(s) " +
                    $"and removed {LoadTimeSweep.LedgerRowsRemovedByLastRun} zombie ledger row(s) " +
                    "after the in-session recalculation; recalculating again");
                RecalculateLedgerForInSessionLoad(
                    isRevert, HighLogic.LoadedScene, !double.IsNaN(ledgerClockUT),
                    inSessionLedgerCutoffUT,
                    planetariumReady ? loadedUT : double.NaN,
                    reFlyDiscard: true);
            }

            OnLoadFlowTailReap(ctx);
            OnLoadFlowTailCollect(
                ctx, coldBranch: false,
                vesselNamesReason: isRevert ? "onload-tail:revert" : "onload-tail:scene-change");
            // The revert target of the flight that starts here (O2); a revert keeps the
            // entry it went back to.
            if (HighLogic.LoadedScene == GameScenes.FLIGHT && !isRevert)
                RememberFlightEntryLedgerRows("in-session:" + refinedLoadKind);
            ctx.LoadedRecordingCount = recordings.Count;
            ctx.Status = isRevert ? "returned-revert" : "returned-scene-change";
        }

        /// <summary>
        /// The Cold load: everything from the save (design-load-restores-the-save.md 4.2).
        /// </summary>
        private void OnLoadFlowCold(OnLoadContext ctx)
        {
            ConfigNode node = ctx.Node;
            var recordings = ctx.Recordings;
            string coldReason = ctx.ColdReason;

            ctx.Phase = "cold-start";
            initialLoadDone = true;
            // Recording hydration from here to the end of this OnLoad reads the sidecar
            // versions the save names (design-load-restores-the-save.md 4.4).
            SidecarVersionResolution.BeginColdLoad(node);
            SnapshotQuickRead.BeginColdLoad();

            // A recording file the collector quarantined goes back before hydration when
            // this save names it (design-load-restores-the-save.md 4.5).
            ctx.Phase = "quarantine-restore";
            ParsekFileCollector.RestoreQuarantinedNamedBy(node);

            // A game load ends any window in which an in-game batch's persistent.sfs
            // restore was still the intended final state of a save (the batch's own
            // baseline quickload precedes its teardown latch, so this never disarms the
            // H38-H41 teardown -> FlushAndQuit suppression).
            InGameTests.InGameTestRunner.NotifyStateMutatedAfterBatchBaselineRestore(
                "game load (cold OnLoad)");

            // The stale-pending discard below deletes the discarded tree's sidecars,
            // and its committed-overlap guard reads the in-memory committed store -
            // which LoadRecordingTrees has NOT populated yet at this point. A pending
            // tree that is a copy-on-write clone of a committed one (the
            // TryTakeCommittedTreeForSpawnedVesselRestore overlap, ids PRESERVED) would
            // therefore take the COMMITTED tree's .prec files down with it, and every
            // later save would drop that tree as unserializable. Publish the save
            // node's own committed ids for exactly this window.
            ctx.Phase = "durable-committed-id-hint";
            RecordingStore.SetDurableCommittedRecordingIdHint(
                CollectCommittedRecordingIdsFromScenarioNode(node));
            try
            {
                ctx.Phase = "stale-pending-discard";
                DiscardStalePendingState();
            }
            finally
            {
                RecordingStore.ClearDurableCommittedRecordingIdHint();
            }

            ctx.Phase = "clear-committed";
            RecordingStore.ClearCommittedInternal();

            // Validate chain integrity before any playback
            ctx.Phase = "chain-validation";
            RecordingChainQueries.ValidateChains();

            // The vessel name decisions read only their own node; loading them before the
            // trees keeps a tree-load fault from dropping them on the next save.
            ctx.Phase = "vessel-names";
            VesselNameStore.Load(node);

            ctx.Phase = "recording-trees";
            LoadRecordingTrees(node, recordings);
            ctx.LoadedRecordingCount = recordings.Count;
            // The save holds each leg's recorded name (ruling 10): put the display names back
            // before any later step compares names (design-vessel-and-mission-names.md 7.6).
            ctx.Phase = "vessel-names-load-apply";
            VesselNameStore.ApplyNamesForLoad("onload:committed-trees");
            // GC-3: one screen message per load that kept trees of another schema
            // generation inert (posted once the scene settles).
            string inertTreeNotice = InertRecordingTrees.TakeLoadNotice();
            if (inertTreeNotice != null)
                ParsekHarmony.QueueNoticeForSettledScene(inertTreeNotice);
            ctx.Phase = "sanitize-nonloopable-loop";
            RecordingStore.SanitizeNonLoopableLoopPlayback();
            ctx.Phase = "missions";
            MissionStore.Load(node);
            // The committed tree + mission state finished loading for this cold load, so the
            // load-fault guard may now trust an empty committed store as legitimate. A throw
            // in either call above leaves this false (guard fires on the next save); the later
            // reconcile steps operate on already-loaded data and do not clear the store.
            committedTreeStateLoaded = true;
            // Protect missions whose tree is parked (a quickload-resume isActive / isPending
            // node restored LATER in this OnLoad by TryRestoreActiveTreeNode, or an already
            // stashed pending tree) so PruneOrphans does not strip the mission name + loop
            // settings of a tree that survives but is not yet committed. Limbo-tree data-loss fix.
            OnLoadPhaseReconcileMissionsWithCommittedTrees(node);

            // A save played on while Parsek was uninstalled: arm its takeover before the active
            // tree restore (a pre-gap recording is not resumed) and before any ledger walk can
            // measure a pool (design-uninstall-gap-takeover.md section 1).
            ctx.Phase = "uninstall-gap-detect";
            OnLoadPhaseUninstallGapDetect(this, ctx);

            // Cold-start active-tree restore (quickload-resume cold path).
            // When the player quits KSP mid-flight and later relaunches + "Resume Saved
            // Game", OnLoad runs with initialLoadDone=false and falls through to this
            // block. TryRestoreActiveTreeNode here picks up any isActive=True tree
            // from the save and stashes it into pending-Limbo so OnFlightReady's
            // restore coroutine can resume recording — same path used by in-session
            // quickload. Without this, cold-start resume silently drops the active
            // tree and the player's in-progress mission fragments just like the
            // original Bug C scenario.
            ctx.Phase = "cold-active-tree-restore";
            ClearPendingQuickloadResumeContext();
            bool coldActiveTreeRestoredForGap = false;
            if (TryRestoreActiveTreeNode(
                    node, EarlyLoadKind.Cold, HighLogic.LoadedScene == GameScenes.FLIGHT))
            {
                if (ShouldCommitRestoredActiveTreeForUninstallGap(ctx.UninstallGapArmed != null, activeTreeRestored: true))
                {
                    coldActiveTreeRestoredForGap = true;
                    HoldRestoredActiveTreeForUninstallGapCommit(ctx);
                }
                else
                {
                    // Flag the coroutine to run on OnFlightReady so the active vessel is
                    // available for name matching. Cold start always lands in flight for
                    // a "Resume" action, so OnFlightReady will fire.
                    //
                    // Bug #266: TryRestoreActiveTreeNode picks the stash state based on
                    // whether the saved tree had an active recording. Pick the matching
                    // restore mode here:
                    //   - LimboVesselSwitch (outsider state at save time) → VesselSwitch
                    //   - Limbo (active recording present) → Quickload
                    ScheduleActiveTreeRestoreOnFlightReady =
                        PendingTreeSlot.PendingTreeStateValue == PendingTreeState.LimboVesselSwitch
                            ? ActiveTreeRestoreMode.VesselSwitch
                            : ActiveTreeRestoreMode.Quickload;
                    if (ScheduleActiveTreeRestoreOnFlightReady == ActiveTreeRestoreMode.Quickload)
                        ConfigurePendingQuickloadResumeContext(PendingTreeSlot.PendingTree, LoadKind.Cold);
                    else
                        ClearPendingQuickloadResumeContext();
                    ParsekLog.Info("Scenario",
                        $"OnLoad: cold-start active tree detected (state={PendingTreeSlot.PendingTreeStateValue}) — " +
                        $"deferred to OnFlightReady as {ScheduleActiveTreeRestoreOnFlightReady}");
                }
            }
            // The save's restore-attempt events (memory only) follow the active tree they
            // belong to; dropped otherwise (design 4.3, #866).
            ctx.Phase = "cold-attempt-events";
            ApplySaveAttemptEventsAfterActiveTreeRestore();
            bool coldActiveTreeRestoredFromSave =
                PendingTreeSlot.PendingTreeStateValue == PendingTreeState.Limbo
                || PendingTreeSlot.PendingTreeStateValue == PendingTreeState.LimboVesselSwitch;
            bool coldPendingTreeRestoredFromSave = TryRestorePendingTreeNode(
                node, coldActiveTreeRestoredFromSave, EarlyLoadKind.Cold);
            OnLoadPhaseLogColdPendingTreeRestore(coldPendingTreeRestoredFromSave);
            // The save's folder membership now lives on the loaded recordings; what stays
            // retained is the membership of recordings this build did not load (written back).
            HandFolderMembershipToLoadedRecordings();
            // The trees restored from the save carry recorded names too.
            ctx.Phase = "vessel-names-restored-tree-apply";
            VesselNameStore.ApplyNamesForLoad("onload:restored-trees:cold");

            // Restore milestone mutable state (LastReplayedEventIndex) from .sfs
            ctx.Phase = "milestones";
            MilestoneStore.RestoreMutableState(node);

            // When unrecorded vessels left the save's world (LoadReconcilePolicy,
            // UnrecordedDepartures: a cold load takes the save's copy).
            ctx.Phase = "unrecorded-departures-load";
            LoadUnrecordedDepartures(node, LoadKind.Cold);
            ctx.Phase = "restored-world-carry-load";
            LoadRestoredWorldCarry(node, LoadKind.Cold);

            // Reconcile ledger against loaded recordings (prunes orphaned actions, recalculates)
            // at the loaded save's own clock (design 4.1): never the clock from before the load.
            ctx.Phase = "ledger-load";
            var validIds = BuildValidRecordingIdsForKspLoad();
            double coldPlanetariumUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0.0;
            double coldLoadedSaveUT = ReadLoadedFlightStateUTRaw();
            double coldClockUT = ResolveColdLoadClockUT(coldLoadedSaveUT, coldPlanetariumUT);
            ParsekLog.Info("Scenario",
                "OnLoad: cold clock=" + coldClockUT.ToString("R", CultureInfo.InvariantCulture)
                + " (saveUT=" + coldLoadedSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + " planetariumUT=" + coldPlanetariumUT.ToString("R", CultureInfo.InvariantCulture)
                + " coldReason=" + (coldReason ?? "none") + ")");
            double reconcileUT = coldClockUT;
            LedgerOrchestrator.OnKspLoad(
                validIds,
                reconcileUT,
                useCurrentUtCutoffForFutureActions:
                    IsCurrentUtCutoffSupportedScene(HighLogic.LoadedScene),
                loadDroppedRecordingIds: TakeLoadDroppedRecordingIds(),
                loadedSaveUT: coldLoadedSaveUT);

            // Supply routes (design §4.7). Loads after recordings + ledger so
            // Phase 5 source-ref validation has the ERS / ELS data it needs.
            // RevalidateSources is folded into the "routes" phase: load + validate
            // is one logical operation, and missing-source / fingerprint-drift
            // transitions must run on every load before any UI / scheduler sees
            // a stale Active status.
            ctx.Phase = "routes";
            RouteStore.LoadRoutesFrom(node);
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, coldLoadedSaveUT);
            RouteLoadReconcile.ReconcileColdLoadAfterDiscard(node, coldLoadedSaveUT);
            RouteStore.RevalidateSources("OnLoad");
            // The last save-scoped store has loaded: a throw from here on no longer holds the
            // save (HoldSaveAfterColdLoadFault), the stores are this save's.
            ctx.SaveScopedStoresLoaded = true;
            ParsekLog.Verbose("Scenario", "OnLoad: every save-scoped store loaded (cold)");
            RouteRunPrompt.ResumeUnseenOffer(node);

            // Mutual-exclusion reconcile (design §0.6): a tree is EITHER a supply route
            // OR a manually looped recording/mission, never both. Runs AFTER MissionStore
            // load/normalize (above) and AFTER RouteStore load + RevalidateSources (so
            // route statuses (and thus BindsTree decisions) are final). For every
            // route-bound tree, clear both the mission loop and any per-recording loop a
            // hand-edited or legacy save might carry on that tree. Route looping wins.
            ctx.Phase = "route-loop-reconcile";
            {
                double reconcileUtForLoops = coldClockUT;
                OnLoadPhaseReconcileRouteBoundManualLoops(reconcileUtForLoops);
            }

            // Schedule deferred seeding: during OnLoad, Funding/R&D/Reputation singletons
            // may exist but have not loaded their save data yet (KSP loads scenarios in
            // parallel). The deferred coroutine waits for singletons to be ready, then
            // seeds initial balances and recalculates so the ledger has correct values.
            ctx.Phase = "deferred-seed";
            StartCoroutine(DeferredSeedAndRecalculate());

            // Diagnostic summary of loaded recordings with UT context. Per-recording
            // status used to be enumerated at Verbose, but a save with hundreds of
            // recordings (synthetic showcases, KSC eligibles, long histories) emits
            // hundreds of identical "future (starts in …s)" lines per scenario load.
            // Bucket the statuses into counts; keep IN_PROGRESS detail (rare and
            // most useful when debugging spawn timing) at Verbose.
            ctx.Phase = "load-summary";
            double loadUT = coldClockUT;
            OnLoadPhaseLogColdLoadSummary(recordings, loadUT);

            // Run recording optimization pass (merge redundant segments, split monolithic ones)
            ctx.Phase = "optimization";
            // Attach switch segments an older build left standalone to the vessel's own
            // flight before the optimizer reads the trees (topology only).
            SwitchSegmentBuilder.RelinkOrphanSegments(RecordingStore.CommittedTrees, "cold-load");
            CommittedListOptimizer.RunOptimizationPass();

            // Auto-unreserve crew for recordings whose EndUT has already passed
            // but vessel was never spawned. Skip at SpaceCenter — ParsekKSC now
            // handles spawning there (bug #99), so nulling the snapshot here would
            // pre-empt the KSC spawn.
            ctx.Phase = "crew-auto-unreserve";
            double currentUT = coldClockUT;
            OnLoadPhaseAutoUnreserveCrewPastEndUT(recordings, currentUT);

            // Handle pending recordings outside Flight (Esc > Abort Mission → Space Center path).
            // Always auto-commit on main menu (game is being unloaded).
            ctx.Phase = "pending-outside-flight";
            // R3 (design-uninstall-gap-takeover.md): the tree recorded before an uninstall gap
            // is committed ghost-only in every scene, FLIGHT included, and never idle-discarded.
            bool commitForUninstallGap = coldActiveTreeRestoredForGap && PendingTreeSlot.HasPendingTree;
            if (commitForUninstallGap
                || (HighLogic.LoadedScene != GameScenes.FLIGHT && PendingTreeSlot.HasPendingTree))
            {
                // Auto-discard idle-on-pad recordings before auto-committing.
                // ONLY for Finalized-state trees — those come from a
                // completed flight session that produced a terminal-state
                // merge-dialog candidate. For Limbo / LimboVesselSwitch
                // trees (quickload-resume stashes populated from the
                // save's ACTIVE_TREE node by `TryRestoreActiveTreeNode`),
                // the maxDist values can legitimately be near zero right
                // after a rewind reload because the provisional recording
                // was just created and hasn't moved yet. Auto-discarding
                // those would silently wipe the player's entire mission
                // tree plus its Rewind Point and quicksave on every
                // subsequent SPACECENTER load, as seen in
                // logs/2026-04-25_0103_recordings-vanish-on-load:
                //   TryRestoreActiveTreeNode: stashed active tree
                //     'Kerbal X' (8 recording(s)) into pending-Limbo slot
                //   IsTreeIdleOnPad: all 8 recordings within 30m — idle on pad
                //   Idle on pad — auto-discarding pending tree
                //   PurgeTree deleted rewind quicksave rp=... path=...
                //   Discarded pending tree 'Kerbal X' (state=Limbo)
                // The normal idle-on-pad use case (player starts recording,
                // doesn't launch, exits to KSC) produces a Finalized state
                // via CommitTreeSceneExit, so the gate still fires there.
                if (!commitForUninstallGap
                    && PendingTreeSlot.PendingTreeStateValue == PendingTreeState.Finalized
                    && ParsekFlight.IsTreeIdleOnPad(PendingTreeSlot.PendingTree))
                {
                    ScenarioLog("[Parsek Scenario] Idle on pad — auto-discarding pending tree");
                    DiscardPendingTreeAndRecalculate(
                        "outside-flight idle-on-pad auto-discard");
                }
                else if (!commitForUninstallGap
                    && PendingTreeSlot.PendingTreeStateValue != PendingTreeState.Finalized)
                {
                    ParsekLog.Verbose("Scenario",
                        $"Idle-on-pad auto-discard skipped: pending tree state is " +
                        $"{PendingTreeSlot.PendingTreeStateValue} (not Finalized), " +
                        "resume/restore flow will run instead");
                }

                // Silent auto-commit: full-fidelity MergeCommit when the tree
                // qualifies (autoMerge, Finalized, no active re-fly, real scene),
                // else the lightweight ghost-only commit. MAINMENU (game
                // unloading) and non-autoMerge always fall to ghost-only. The
                // originating flight already applied its resources live, so the
                // commit marks the tree applied to disarm the lump-sum replay.
                // Never a dialog here: the deferred merge dialog was retired
                // 2026-11-06 (todo GUI-D5).
                AutoCommitPendingTreeOutsideFlight(
                    commitForUninstallGap ? "cold-load uninstall gap" : "cold-load outside-flight",
                    uninstallGap: commitForUninstallGap,
                    cutShortSaveUT: coldLoadedSaveUT);
            }

            // A flight an earlier load held because its root could not be read comes back as its
            // own mission (design-load-restores-the-save.md 4.4). After the outside-flight commit,
            // which empties the pending slot this uses, and before the shared tail.
            ctx.Phase = "held-flight-return";
            ReturnHeldFlights(node, coldLoadedSaveUT, coldClockUT, ctx.UninstallGapArmed != null);

            OnLoadFlowTailSweep(ctx);

            OnLoadFlowTailReap(ctx);

            // Memory's lists are final: delete the files of a quit-without-saving flight
            // this load dropped (NoSaveSceneExit), then collect files no save and no memory
            // names (design-load-restores-the-save.md 4.5).
            ctx.Phase = "quit-without-saving-reap";
            NoSaveSceneExit.ReapDroppedFlightSidecars(
                RewindContext.IsRewinding,
                ActiveReFlySessionMarker != null,
                ActiveMergeJournal != null);

            OnLoadFlowTailCollect(ctx, coldBranch: true, vesselNamesReason: "onload-tail:cold");
            if (HighLogic.LoadedScene == GameScenes.FLIGHT)
                RememberFlightEntryLedgerRows("cold");
            ctx.LoadedRecordingCount = recordings.Count;
            ctx.Status = "completed";
        }

        /// <summary>
        /// The first half of the tail the in-session and Cold loads share: sidecar mirrors, the
        /// scene snapshot, the Re-Fly post-load dispatch, the merge-journal finisher and the
        /// load-time sweep. The in-session load may walk the ledger again before the second half.
        /// </summary>
        private void OnLoadFlowTailSweep(OnLoadContext ctx)
        {
            ConfigNode node = ctx.Node;
            var recordings = ctx.Recordings;
            ctx.Phase = "sidecar-reconcile";
            ReconcileReadableSidecarMirrorsOnLoadIfDisabled();
            DiagnosticsComputation.EmitSceneLoadSnapshot(recordings.Count, HighLogic.LoadedScene.ToString());

            // Phase 6 of Rewind-to-Staging (design 6.3 step 4 / 6.4): a pending re-fly
            // invocation drains the static RewindInvokeContext in the new scenario,
            // synchronously (Restore, Strip, Activate, AtomicMarkerWrite; the old scenario's
            // coroutines died with the scene). The RP quicksave always lands in FLIGHT.
            ctx.Phase = "rewind-post-load";
            DispatchRewindPostLoadIfPending(node);

            // Phase 10 of Rewind-to-Staging (design 6.9 step 2): a staged-commit merge that
            // stopped mid-way left its journal in the save; the finisher drives the remaining
            // steps forward (no phase rolls back). After Phase 6, so an interrupted re-fly
            // invocation rehydrates before the finisher decides about the session marker.
            if (ActiveMergeJournal != null)
            {
                ctx.Phase = "merge-journal";
                MergeJournalOrchestrator.RunFinisher();
            }

            // Phase 13 load-time sweep (design §6.9): validate the
            // re-fly session marker, gather + delete zombie
            // provisionals, log orphan supersedes / tombstones,
            // clear stray transient fields. Runs AFTER the Phase 6
            // re-fly dispatch (which may have populated the marker)
            // and the Phase 10 finisher (which may have cleared it),
            // and BEFORE the Phase 11 reaper (whose input is the
            // sweep's post-zombie-removal state).
            ctx.Phase = "load-time-sweep";
            LoadTimeSweep.Run();
            RefreshPendingQuickloadTrimScope();
            // After the trees are restored and the sweep settled the committed list: a saved
            // switch-segment session whose segment was committed after the save is stale.
            DropStaleLoadedSwitchSegmentSession(plainRewind: false, site: "onload:tail-sweep");
        }

        /// <summary>
        /// The second part of the shared tail: the test-batch crash reconcile and the
        /// rewind-point reaper. The Cold load runs its quit-without-saving reap after it.
        /// </summary>
        private void OnLoadFlowTailReap(OnLoadContext ctx)
        {
            ctx.Phase = "test-batch-reconcile";
            RunTestBatchCrashReconcile();

            // Phase 11 of Rewind-to-Staging (design 6.8 load-time sweep): reap RPs
            // orphaned by merges that crashed between TagRpsForReap and the reaper, or
            // whose slots went Immutable later through a non-rewind path. Runs after the
            // finisher so a live session's RPs stay put.
            ctx.Phase = "rewind-point-reap";
            RewindPointReaper.ReapOrphanedRPs();

            // Todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9: drop a chain head's given-away end
            // snapshot and take a head's duplicate spawn out of the world. After the sweep,
            // the finisher and the reaper, so it reads the settled committed list.
            ctx.Phase = "chain-head-duplicate-repair";
            RunChainHeadDuplicateRepairOnLoad(ctx.Recordings);
        }

        /// <summary>
        /// The last part of the shared tail: the file collector and the vessel name re-apply,
        /// with the branch's own collector mode and vessel-name reason.
        /// </summary>
        private void OnLoadFlowTailCollect(OnLoadContext ctx, bool coldBranch, string vesselNamesReason)
        {
            EarlyLoadKind earlyLoadKind = ctx.EarlyLoadKind;
            // Memory's lists are final: collect files no save and no memory names
            // (design-load-restores-the-save.md 4.5; rate-limited in-session).
            ctx.Phase = "file-collection";
            ParsekFileCollector.RunAtLoad(earlyLoadKind, coldBranch: coldBranch, scenario: this,
                rewatchActive: RewatchSession.IsActive);

            MissionStore.RestampLoopsAheadOfClock(
                KerbalsModule.ReadLoadedSaveUT(), RewatchSession.IsActive, "onload-tail");

            ctx.Phase = "vessel-names-apply";
            VesselNameStore.RunSpawnLinkBackfill(vesselNamesReason);
            VesselNameStore.ApplyAll(vesselNamesReason, VesselNameLiveScope.ProtosOnly);
        }

        /// <summary>
        /// The values OnLoad's phases share, built in its prologue: the save node, the
        /// committed list, the load classification (early kind, cold reason, facts; the refined
        /// kind once the in-session branch has it) and the skeleton's phase, status and count,
        /// which the try / catch / finally in OnLoad reads. Every phase assignment is kept, so
        /// the load ends with one trace line naming each phase and when it started.
        /// </summary>
        internal sealed class OnLoadContext
        {
            private readonly Stopwatch stopwatch;
            private readonly List<string> phases = new List<string>();
            private readonly List<long> phaseStartMs = new List<long>();
            private string phase;

            internal OnLoadContext(ConfigNode node, Stopwatch stopwatch)
            {
                Node = node;
                OriginalNode = node;
                this.stopwatch = stopwatch;
                // The automation seam's one-shot load fault (LoadGame loadFault=<phase>) belongs
                // to this load: taken here whether or not the load reaches its phase.
                InjectedFaultPhase = PreParsekBackup.TakeAutomationLoadFault();
            }

            /// <summary>The phase this load throws entering (the seam's one-shot load fault), or null.</summary>
            internal string InjectedFaultPhase { get; }

            /// <summary>Whether the injected load fault fired.</summary>
            internal bool InjectedFaultFired { get; private set; }

            /// <summary>The message of the exception the injected load fault throws.</summary>
            internal const string InjectedLoadFaultMessagePrefix =
                "load fault injected by the automation seam (LoadGame loadFault=";

            // The node every reader reads: the one KSP handed in, or its upgraded copy.
            internal ConfigNode Node { get; private set; }
            // The node KSP handed in, as written.
            internal ConfigNode OriginalNode { get; }

            internal void UseUpgradedNode(ConfigNode upgraded)
            {
                if (upgraded != null)
                    Node = upgraded;
            }
            internal IReadOnlyList<Recording> Recordings;
            // The uninstall gap takeover this cold load armed, or null (OnLoadPhaseUninstallGapDetect).
            internal GapTakeoverRecord UninstallGapArmed;
            internal bool Classified { get; private set; }
            internal EarlyLoadKind EarlyLoadKind { get; private set; }
            internal string ColdReason { get; private set; }
            internal LoadClassificationFacts Classification { get; private set; }
            internal LoadKind? RefinedLoadKind;
            internal string Status;
            internal int LoadedRecordingCount;
            internal bool StoppedInPrologue;
            // Discard Re-fly: the routes of the world this load lands in (the node's own are the
            // abandoned session's), or null.
            internal ConfigNode DiscardReFlyRouteState;
            // A Cold load's copy of the node it was handed, taken before the save-scoped reset.
            internal ConfigNode ColdLoadNodeCopy;
            // Set once the Cold load's last save-scoped store (the routes) has loaded.
            internal bool SaveScopedStoresLoaded;

            /// <summary>The phase the load is in; every assignment is appended to the trace.</summary>
            internal string Phase
            {
                get => phase;
                set
                {
                    phase = value;
                    phases.Add(value);
                    phaseStartMs.Add(stopwatch != null ? stopwatch.ElapsedMilliseconds : 0L);
                    if (InjectedFaultPhase != null && !InjectedFaultFired
                        && string.Equals(value, InjectedFaultPhase, StringComparison.Ordinal))
                    {
                        InjectedFaultFired = true;
                        ParsekLog.Warn("Scenario",
                            "Load fault fired by the automation seam: OnLoad throws entering phase=" + value);
                        throw new InvalidOperationException(InjectedLoadFaultMessagePrefix + value + ")");
                    }
                }
            }

            internal void Classify(LoadClassificationFacts facts, EarlyLoadKind early, string coldReason)
            {
                Classified = true;
                EarlyLoadKind = early;
                ColdReason = coldReason;
                Classification = facts;
            }

            /// <summary>
            /// The once-per-load phase trace: the load kind (refined when known), the status and
            /// every phase in order with the millisecond it started.
            /// </summary>
            internal string FormatPhaseTrace()
            {
                string kind = !Classified
                    ? "unclassified"
                    : (RefinedLoadKind.HasValue ? RefinedLoadKind.Value.ToString() : EarlyLoadKind.ToString());
                var sb = new System.Text.StringBuilder();
                sb.Append("Load phases: kind=").Append(kind)
                    .Append(" status=").Append(Status ?? "<none>")
                    .Append(" count=").Append(phases.Count.ToString(CultureInfo.InvariantCulture))
                    .Append(" [");
                for (int i = 0; i < phases.Count; i++)
                {
                    if (i > 0) sb.Append(" > ");
                    sb.Append(phases[i]).Append('@')
                        .Append(phaseStartMs[i].ToString(CultureInfo.InvariantCulture)).Append("ms");
                }
                sb.Append(']');
                if (InjectedFaultPhase != null)
                    sb.Append(" injectedFault=").Append(InjectedFaultPhase)
                        .Append(InjectedFaultFired ? ":fired" : ":not-reached");
                return sb.ToString();
            }
        }

        // Set by TryRestoreActiveTreeNode, taken by the next ConfigurePendingQuickloadResumeContext
        // for the same tree id.
        private static QuicksaveTreeFacts lastRestoredQuicksaveTreeFacts;

        // Resume hints parsed from PARSEK_ACTIVE_TREE, consumed by the quickload-resume
        // path when FlightRecorder.StartRecording reopens the restored active tree.
        internal static string pendingActiveTreeResumeRewindSave;
        private static QuickloadResumeContext pendingQuickloadResumeContext;

        /// <summary>
        /// Signal to <see cref="ParsekFlight.OnFlightReady"/> that a pending-Limbo tree
        /// is waiting for a restore path. Set by OnLoad when it detects quickload (mode
        /// = Quickload) or vessel switch (mode = VesselSwitch) with a Limbo-state tree.
        /// Replaces the previous bool flag so the two paths can't conflict (#266 review).
        /// </summary>
        internal static ActiveTreeRestoreMode ScheduleActiveTreeRestoreOnFlightReady;

        /// <summary>
        /// Bounded frame budget for waiting on KSP's currency ScenarioModules to appear
        /// (~2 seconds at 60fps). Career loads them within a frame or two of Parsek's own
        /// module; sandbox never loads them at all, so every wait keyed on this constant must
        /// fall through and proceed with whatever is present rather than requiring the set.
        /// </summary>
        private const int CurrencySingletonWaitMaxFrames = 120;

        public void OnDestroy()
        {
            stateRecorder?.Unsubscribe();
            GameEvents.onVesselRecoveryProcessing.Remove(OnVesselRecoveryProcessing);
            GameEvents.onVesselRecoveryProcessingComplete.Remove(OnVesselRecoveryProcessingComplete);
            GameEvents.onVesselRecovered.Remove(OnVesselRecovered);
            GameEvents.OnVesselRecoveryRequested.Remove(OnVesselRecoveryRequested);
            GameEvents.onVesselTerminated.Remove(OnVesselTerminated);
            GameEvents.onVesselWillDestroy.Remove(OnVesselWillDestroyOutsideFlight);
            GameEvents.onVesselSwitching.Remove(OnVesselSwitching);
            GameEvents.OnDifficultySettingsDismiss.Remove(OnDifficultySettingsDismissed);
            // M4b Phase B2: drop the scene-switch escrow-clear subscription on
            // scenario teardown so a re-loaded scenario re-subscribes cleanly.
            GameEvents.onGameSceneSwitchRequested.Remove(OnGameSceneSwitchClearEscrow);
            // Main-menu session-reset hook (RegisterMainMenuHook). Now an instance
            // subscription, so it MUST be removed here or the delegate leaks a stale
            // Target into the next scenario instantiation.
            GameEvents.onGameSceneLoadRequested.Remove(OnMainMenuTransition);
            // #434: RevertDetector subscriptions are idempotent and persist for the
            // lifetime of the game session; tearing them down here so a scenario-module
            // shutdown doesn't leak dangling delegates if the session ends mid-flight.
            RevertDetector.Unsubscribe();
            ReFlyRevertButtonGate.Unsubscribe();
            // Phase 6 of Rewind-to-Staging: clear the per-RP precondition
            // cache so the dict does not grow unbounded across long sessions
            // (Fix 8). Correctness rests on it too: an answer about an unchanged
            // file has no other end (PreconditionCache.IsValid), so without this
            // clear a pass or a missing-parts refusal would outlive the scene.
            RewindInvoker.PreconditionCache.ClearAll();
            // Phase 2 (ghost rendering pipeline, design doc §18 Phase 2):
            // drop the in-memory anchor ε map on scenario teardown so a
            // subsequent scenario load starts with a clean slate.
            Parsek.Rendering.RenderSessionState.Clear("scenario-destroyed");
            // A rewind point whose deferred quicksave never ran dies with this instance's
            // coroutine; say so (the next load's missing-quicksave sweep concludes its slots).
            try
            {
                RewindPointAuthor.ReportUnwrittenPendingWritesAtDestroy(this);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("RewindSave",
                    $"Pending rewind-point write report threw in OnDestroy: {ex.GetType().Name}: {ex.Message}");
            }
            // Phase 2 (Rewind-to-Staging): drop the Instance back-reference so
            // EffectiveState does not read stale scenario state after destruction.
            // Before that, hand this instance's staged lists to the next OnLoad of the session:
            // stock destroys every scenario module when a scene load is requested
            // (ScenarioRunner.OnGameSceneLoadRequested), before the next scene's Game.Load.
            if (ReferenceEquals(s_instance, this))
            {
                try
                {
                    CaptureInSessionStagedStateHandoff(InSessionStagedStateHandoff.CaptureReasonOnDestroy);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(InSessionStagedStateHandoff.Tag,
                        $"Staged-list handoff capture threw in OnDestroy: {ex.GetType().Name}: {ex.Message}");
                }
                s_instance = null;
            }
        }
    }
}
