using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using KSP.UI.Screens;
using ToolbarControl_NS;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// KSC scene host for the Parsek UI and passive ghost playback.
    /// Shows committed recording ghosts (rockets launching, planes flying)
    /// as visual-only objects in the KSC view with full part-event fidelity
    /// (engine plumes, staging, parachutes, lights, etc.).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public partial class ParsekKSC : MonoBehaviour
    {
        private ToolbarControl toolbarControl;
        private ParsekUI ui;
        private bool showUI;
        private Rect windowRect = new Rect(20, 100, 200, 10);

        /// <summary>
        /// The toolbar's "is the Parsek UI shown" flag, exposed for the same reason
        /// <c>ParsekFlight.ShowUIForTesting</c> is: every window draw in <c>OnGUI</c> sits
        /// behind it, nothing clicks the toolbar in an unattended run, and a capture of a
        /// window therefore needs this raised first. Written only by the two toolbar
        /// callbacks otherwise.
        /// </summary>
        internal bool ShowUIForTesting
        {
            get { return showUI; }
            set { showUI = value; }
        }

        /// <summary>
        /// The IMGUI window id the main Parsek window is drawn with. Read by
        /// <c>UiWindowHandle.GetWindowId</c> (wired by
        /// <c>ParsekTestCommandAddon.ResolveWindowHandle</c>) so <c>UiAction op=find</c> can
        /// scope a captured GUI tree to this window's subtree; the sub-windows publish a
        /// <c>WindowIdKey</c> const instead, because theirs is a hash of a literal while
        /// this one is the host MonoBehaviour's own instance id and cannot be a const.
        /// </summary>
        internal int MainWindowIdForTesting => GetInstanceID();

        /// <summary>
        /// The main window's live rect. Its SIZE is host-controlled even more strongly than
        /// in flight: <c>OnGUI</c> resets <c>height</c> to 0 every frame and passes a fixed
        /// <c>GUILayout.Width(250)</c>, so only the POSITION of a written rect survives.
        /// </summary>
        internal Rect MainWindowRectForTesting
        {
            get { return windowRect; }
            set { windowRect = value; }
        }

        // KSC ghost playback state — keyed by recording index in CommittedRecordings
        private Dictionary<int, GhostPlaybackState> kscGhosts =
            new Dictionary<int, GhostPlaybackState>();

        // Whether this frame already built an older launch's ghost (AddMissingOlderCopyKsc).
        private bool olderCopyBuiltThisFrame;

        // Overlap ghosts for negative loop intervals (multiple simultaneous ghosts per recording)
        private Dictionary<int, List<GhostPlaybackState>> kscOverlapGhosts =
            new Dictionary<int, List<GhostPlaybackState>>();

        /// <summary>Live KSC ghost states, primary plus overlap (read-only; the automation
        /// MemoryProbe verb logs it).</summary>
        internal int GhostStateCountForProbe
        {
            get
            {
                int n = kscGhosts?.Count ?? 0;
                if (kscOverlapGhosts != null)
                    foreach (var list in kscOverlapGhosts.Values)
                        n += list?.Count ?? 0;
                return n;
            }
        }

        /// <summary>The live KSC ghost GameObjects, primary plus overlap (in-game tests only).</summary>
        internal List<GameObject> LiveGhostObjectsForTesting()
        {
            var objects = new List<GameObject>();
            if (kscGhosts != null)
                foreach (var state in kscGhosts.Values)
                    if (state != null && state.ghost != null)
                        objects.Add(state.ghost);
            if (kscOverlapGhosts != null)
                foreach (var list in kscOverlapGhosts.Values)
                    if (list != null)
                        foreach (var state in list)
                            if (state != null && state.ghost != null)
                                objects.Add(state.ghost);
            return objects;
        }

        /// <summary>The live primary KSC ghosts by committed-list index (in-game tests only).</summary>
        internal IReadOnlyDictionary<int, GhostPlaybackState> PrimaryGhostStatesForTesting => kscGhosts;

        /// <summary>
        /// Tears down every KSC ghost, primary and overlap, the way an inactive timeline
        /// does, so the next playback frame builds each one again from the current part
        /// prefabs (in-game tests only: the Database reload cell, todo
        /// CHEAT-DATABASE-RELOAD-KSC-GHOSTS). Returns how many primary ghosts it removed.
        /// </summary>
        internal int DestroyAllGhostsForRebuildForTesting()
        {
            var indices = new List<int>(kscGhosts.Keys);
            for (int k = 0; k < indices.Count; k++)
            {
                int i = indices[k];
                DestroyKscGhost(kscGhosts[i], i);
                kscGhosts.Remove(i);
                loggedGhostSpawn.Remove(i);
            }
            var overlapIndices = new List<int>(kscOverlapGhosts.Keys);
            for (int k = 0; k < overlapIndices.Count; k++)
            {
                DestroyAllKscOverlapGhosts(overlapIndices[k]);
                kscOverlapGhosts.Remove(overlapIndices[k]);
            }
            ParsekLog.Info("KSCGhost",
                $"Test teardown: destroyed {indices.Count.ToString(CultureInfo.InvariantCulture)} KSC ghost(s) " +
                $"and the overlap sets of {overlapIndices.Count.ToString(CultureInfo.InvariantCulture)} recording(s) for a rebuild");
            return indices.Count;
        }

        // Reusable scratch buffer for ReapOrphanedKscGhosts so the per-frame
        // reconciliation does not allocate in the steady (nothing-to-reap) state.
        private readonly List<int> orphanGhostScratch = new List<int>();

        // Cached body lookup to avoid per-frame lambda allocations
        private Dictionary<string, CelestialBody> bodyCache;

        // One-time log tracking (avoids repeating the same log every frame)
        private HashSet<int> loggedGhostSpawn = new HashSet<int>();
        private HashSet<int> loggedReshow = new HashSet<int>();
        private HashSet<string> loggedKscRelativeAnchorNotFound = new HashSet<string>();

        // #443: Non-spamming cadence-adjustment log — one INFO per
        // (recording index, userPeriod, effectiveCadence, duration) tuple.
        private Dictionary<int, (double userPeriod, double effectiveCadence, double duration)>
            lastLoggedKscCadence = new Dictionary<int, (double, double, double)>();
        private readonly Dictionary<int, GhostPlaybackLogic.AutoLoopLaunchSchedule>
            autoLoopLaunchSchedules = new Dictionary<int, GhostPlaybackLogic.AutoLoopLaunchSchedule>();
        private readonly List<AutoLoopQueueCandidate> autoLoopQueueScratch = new List<AutoLoopQueueCandidate>();

        // Mission loop-unit descriptors for THIS frame, shared with the flight engine (Phase E).
        // Built from the SAME MissionLoopUnitBuilder.Build the flight engine consumes, so a looped
        // Mission replays as one unit in the tracking station identically to flight. Empty
        // (LoopUnitSet.Empty) means no Mission loops, which keeps the feature dormant. Rebuilt only
        // when the cheap signature changes (cachedLoopUnits + lastLoopUnitSignature); every frame
        // currentLoopUnits takes its LIVE view (MissionLoopUnitBuilder.ResolveLiveUnits: a unit still
        // before its first loop instance is left out, so its first run plays as an ordinary
        // recording), and the per-recording loop just reads that.
        private GhostPlaybackLogic.LoopUnitSet currentLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;

        /// <summary>Whether a mission loop drives that recording's ghost (in-game tests only).</summary>
        internal bool IsLoopUnitMemberForTesting(int index) => currentLoopUnits.IsMember(index);
        // Bumped whenever currentLoopUnits is replaced, so a loop part mask reaches built ghosts.
        private int loopPartMaskGeneration;

        // The loop turn-back's orbit-only bodies per replayed set (todo
        // LOOP-BODY-FIXED-PHASE-MISMATCH); BeginFrame once per Update.
        private readonly LoopTurnBackBodiesCache kscLoopTurnBackCache =
            new LoopTurnBackBodiesCache();
        private GhostPlaybackLogic.LoopUnitSet cachedLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;
        private string lastLoopUnitSignature;

        // Last (cycleIndex, liveMemberIdx) the shared mission clock resolved for each unit owner.
        // Purely for the per-unit cycle-wrap / camera-handoff diagnostic log (mirrors the engine's
        // lastUnitSelection; KSC has no watch camera so it tracks no watched-render state).
        // liveMemberIdx = the in-window member with the highest StartUT; -1 = nothing live. Keyed by
        // owner index; self-heals each frame since only members write it.
        private readonly Dictionary<int, (long cycle, int liveMemberIdx)> lastUnitSelection
            = new Dictionary<int, (long, int)>();

        // KSC spawn dedup: tracks recording IDs that have had spawn attempted (bug #99)
        private HashSet<string> kscSpawnAttempted = new HashSet<string>();
        private HashSet<string> loggedPlaybackDisabledPastEndSpawnAttempts = new HashSet<string>();
        private readonly ReplayedFlagCatchUp flagCatchUp = new ReplayedFlagCatchUp("ksc");
        private KscStructuralPassCounts lastLoggedStructuralPass;
        private Dictionary<uint, GhostChain> passGhostChains;
        private bool passGhostChainsBuilt;
        private bool pauseMenuOpen;
        private readonly CareerLedgerClockCursor kscLedgerClock = new CareerLedgerClockCursor(
            "ksc", passesWithoutRecalculation: LedgerOrchestrator.ClockPassesRecalculatedRowsOnly);
        internal static Action<GhostPlaybackState> PauseGhostAudioAction = GhostPlaybackLogic.PauseAllAudio;
        internal static Action<GhostPlaybackState> UnpauseGhostAudioAction = GhostPlaybackLogic.UnpauseAllAudio;
        internal static Func<int> PauseExplosionOneShotAudioAction = GhostPlaybackLogic.PauseExplosionOneShotAudio;
        internal static Func<int> UnpauseExplosionOneShotAudioAction = GhostPlaybackLogic.UnpauseExplosionOneShotAudio;

        // Tunables live in ParsekConfig.cs. KSC reuses the flight cap
        // (GhostPlayback.MaxOverlapGhostsPerRecording) so the two scenes stay
        // in lockstep.

        // Distance culling: skip part events and deactivate ghosts beyond this range from camera.
        // 25km matches Kerbal Konstructs' default activation range for statics.
        private const float GhostCullDistanceSq = DistanceThresholds.KscGhosts.CullDistanceSq;
        // KSC playback is a Kerbin-surface scene; do not read GhostPlaybackState.atmosphereFactor
        // here because flight's per-frame atmosphere refresh does not run in KSC.
        private const float KscExplosionAtmosphereFactor = 1f;

        private readonly struct AutoLoopQueueCandidate
        {
            internal AutoLoopQueueCandidate(
                int recordingIndex,
                double playbackStartUT,
                double playbackEndUT,
                string recordingId)
            {
                RecordingIndex = recordingIndex;
                PlaybackStartUT = playbackStartUT;
                PlaybackEndUT = playbackEndUT;
                RecordingId = recordingId ?? string.Empty;
            }

            internal int RecordingIndex { get; }
            internal double PlaybackStartUT { get; }
            internal double PlaybackEndUT { get; }
            internal string RecordingId { get; }
        }

        // S9: true when this instance started in an inert game mode (ParsekGameModeGate).
        private bool inertForGameMode;

        private readonly ScenarioAbsenceGate scenarioGate = new ScenarioAbsenceGate("KSC");

        // A ship that comes back while the player is here gets its stock marker.
        private readonly KscMarkerRefresh markerRefresh = new KscMarkerRefresh();

        void Start()
        {
            // S9 game-mode gate: no UI, toolbar button, KSC ghosts or store subscriptions
            // in a mission / scenario game.
            if (ParsekGameModeGate.CheckInert("ParsekKSC.Start"))
            {
                inertForGameMode = true;
                enabled = false;
                Destroy(this);
                return;
            }

            ParsekLog.Info("KSC", "ParsekKSC starting in Space Center scene");
            PlaybackRows.Clear(); // the last scene's; this one publishes its own with its first unit build
            // Owner default Q2a: no ghost water splash here; the reason, once per scene.
            GhostPlaybackLogic.LogGhostSplashSceneSkip(GhostSplashScene.SpaceCenter);

            ui = ParsekWindowSet.BuildUI(UIMode.KSC);
            GameEvents.onGamePause.Add(OnGamePause);
            GameEvents.onGameUnpause.Add(OnGameUnpause);
            markerRefresh.Subscribe();
            // kscGhosts and its side tables are keyed by committed index; a table delete or
            // a pending-tree commit can restructure the list while they are populated.
            RecordingStore.CommittedRecordingRemoving += OnCommittedRecordingRemoving;
            RecordingStore.CommittedRecordingRemoved += OnCommittedRecordingRemoved;
            RecordingStore.CommittedRecordingInserted += OnCommittedRecordingInserted;

            toolbarControl = gameObject.AddComponent<ToolbarControl>();
            toolbarControl.AddToAllToolbars(
                () =>
                {
                    ParsekLog.Verbose("KSC", "Toolbar button ON");
                    // A show reopens the layout the last hide remembered (ParsekWindowLayout).
                    ShowParsekWindowsFromToolbar();
                },
                () =>
                {
                    bool wasShown = showUI;
                    // Like the main window's Close: every Parsek window closes with it, and
                    // the layout is remembered for the next show. Skipped when the main
                    // window was already closed: CloseMainWindow's SetFalse fires this
                    // callback too.
                    if (wasShown) ui?.RememberLayout("toolbar", windowRect);
                    showUI = false;
                    ParsekLog.Verbose("KSC", "Toolbar button OFF");
                    if (wasShown) ui?.CloseAllSubWindows("toolbar");
                },
                ApplicationLauncher.AppScenes.SPACECENTER,
                ParsekFlight.MODID, "parsekKSCButton",
                "Parsek/Textures/parsek_64",
                "Parsek/Textures/parsek_32",
                ParsekFlight.MODNAME
            );

            ui.CloseMainWindow = () =>
            {
                showUI = false;
                if (toolbarControl != null) toolbarControl.SetFalse();
            };
            ui.MainWindowId = GetInstanceID;
            ParsekWindowsHost.Register(this, HideParsekWindows, ShowParsekWindows);

            // Build body lookup cache
            bodyCache = new Dictionary<string, CelestialBody>();
            if (FlightGlobals.Bodies != null)
            {
                for (int i = 0; i < FlightGlobals.Bodies.Count; i++)
                {
                    var b = FlightGlobals.Bodies[i];
                    if (b != null && !string.IsNullOrEmpty(b.name))
                        bodyCache[b.name] = b;
                }
                ParsekLog.Verbose("KSC", $"Body cache built: {bodyCache.Count} bodies");
            }

            int ghostCount = 0;
            int loopingCount = 0;
            var terminalCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var ineligibleTerminalCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            // [ERS-exempt] reason: ParsekKSC keys ghost dictionaries by committed
            // recording index (kscGhosts[i]); converting to ERS here would break
            // the index<->ghost correspondence.
            // TODO(phase 6+): migrate ParsekKSC to EffectiveRecordingId-keyed ghost dicts.
            var committed = RecordingStore.CommittedRecordings;
            var supersedes = CurrentRecordingSupersedes();
            var retirements = CurrentRecordingRewindRetirements();
            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                string termKey = rec.TerminalStateValue?.ToString() ?? "<null>";
                if (ShouldShowInKSC(rec, supersedes, retirements))
                {
                    ghostCount++;
                    if (rec.LoopPlayback) loopingCount++;
                    terminalCounts[termKey] = terminalCounts.TryGetValue(termKey, out int prev) ? prev + 1 : 1;
                }
                else
                {
                    ineligibleTerminalCounts[termKey] = ineligibleTerminalCounts.TryGetValue(termKey, out int iprev) ? iprev + 1 : 1;
                }
            }

            ParsekLog.Info("KSC",
                $"ParsekKSC initialized, {committed.Count} committed recordings, " +
                $"{ghostCount} eligible for KSC ghost playback");
            // Eligibility breakdown — replaces the per-recording verbose enumeration
            // that emitted hundreds of lines on every KSC entry for saves with many
            // synthetic / showcase recordings. Always emits when there are committed
            // recordings: when ghostCount==0 the ineligible-side breakdown is the
            // primary diagnostic for "why is nothing showing in KSC?".
            if (committed.Count > 0)
            {
                ParsekLog.Verbose("KSCGhost",
                    $"Eligible breakdown: looping={loopingCount} " +
                    $"terminal({FormatTerminalCounts(terminalCounts)}) " +
                    $"ineligible({FormatTerminalCounts(ineligibleTerminalCounts)})");
            }
        }

        void OnGUI()
        {
            // Before every early return, so a hidden window never leaves input locked.
            ParsekUiScale.SweepStaleLocks();
            if (!showUI) return;

            // Hide the toolbar window while the Esc / pause overlay is up so
            // it doesn't punch through the menu (KSP's Canvas pause overlay
            // sorts above our IMGUI surface). See PauseMenuGate for context.
            if (PauseMenuGate.IsPauseMenuOpen())
                return;

            // A Parsek dialog (uGUI) would sit behind the windows (IMGUI): they step aside
            // while it stands. See ParsekDialogGate.
            if (ParsekDialogGate.IsParsekDialogOpen())
                return;

            using (ParsekUiScale.BeginHost("KSC"))
                DrawKscWindows();
        }

        // Every Parsek window at the Space Center, inside the UI-scale host scope: the
        // rects, the after-draw hover checks and the screen clamps all read scaled-root
        // units here.
        private void DrawKscWindows()
        {
            windowRect = ParsekUiScale.ContentSizedRequest(windowRect, Event.current.type);
            var mainWindowStyle = ui.GetMainWindowStyle();
            if (mainWindowStyle == null)
                return;

            ParsekUI.ResetWindowGuiColors(out Color prevColor, out Color prevBackgroundColor, out Color prevContentColor);
            try
            {
                windowRect = ParsekUiScale.Window(
                    GetInstanceID(), windowRect, ui.DrawWindow,
                    "Parsek", mainWindowStyle, GUILayout.Width(250));
            }
            finally
            {
                ParsekUI.RestoreWindowGuiColors(prevColor, prevBackgroundColor, prevContentColor);
            }

            ui.DrawRecordingsWindowIfOpen(windowRect);
            ui.DrawTimelineWindowIfOpen(windowRect);
            ui.DrawKerbalsWindowIfOpen(windowRect);
            ui.DrawLogisticsWindowIfOpen(windowRect);
            ui.DrawStructureWindowIfOpen(windowRect);
            ui.DrawSettingsWindowIfOpen(windowRect);
            ui.DrawTestRunnerWindowIfOpen(windowRect, this);
        }

        #region Ghost Playback

        /// <summary>
        /// The Parsek menus key: a press does what a click on the toolbar button does.
        /// Opening goes through the button so its icon follows; closing takes the main
        /// window's Close path, which closes every Parsek window and turns the button off.
        /// </summary>
        private void HandleParsekMenusKey()
        {
            if (ParsekToggleKeyInput.ProcessFrame("SPACECENTER", toolbarControl != null, uiHidden: false, inFlight: false)
                != ToggleKeyOutcome.Toggle)
                return;
            bool wasShown = showUI;
            if (wasShown)
                HideParsekWindows("key");
            else
            {
                showViaForLayout = "key";
                try { toolbarControl.SetTrue(true); }
                finally { showViaForLayout = null; }
                if (!showUI) showUI = true;
            }
            ParsekToggleKeyInput.LogToggle("SPACECENTER", wasShown, showUI);
        }

        // The show path's name in the layout log: "key" while the menus key presses the
        // toolbar button, "toolbar" for a click.
        private string showViaForLayout;

        /// <summary>
        /// The toolbar button's show (a click, or the menus key pressing it): raises the main
        /// window and reopens the layout the last hide remembered. Only when it was hidden,
        /// so a repeated show never reopens anything.
        /// </summary>
        private void ShowParsekWindowsFromToolbar()
        {
            bool wasShown = showUI;
            showUI = true;
            if (!wasShown && ui != null)
                ui.RestoreRememberedLayout(showViaForLayout ?? "toolbar", ref windowRect);
        }

        /// <summary>
        /// Hides the Parsek windows the way the menus key does: remembers the layout, then
        /// closes the main window and every Parsek window with it. False when they were not
        /// shown (nothing remembered, nothing closed).
        /// </summary>
        internal bool HideParsekWindows(string via)
        {
            if (!showUI)
                return false;
            if (ui != null)
            {
                ui.RememberLayout(via, windowRect);
                ui.CloseAllWindows(via);
            }
            else
                showUI = false;
            if (showUI)
                ParsekLog.Warn(ParsekWindowLayout.Tag, "Parsek windows hide did not close the main window: via=" + (via ?? "unknown"));
            return true;
        }

        /// <summary>Shows the Parsek windows the way the menus key does (the toolbar button's
        /// own path), reopening the remembered layout. False when they were already shown
        /// or the scene has no toolbar button.</summary>
        internal bool ShowParsekWindows(string via)
        {
            if (showUI || toolbarControl == null)
                return false;
            showViaForLayout = via;
            try { toolbarControl.SetTrue(true); }
            finally { showViaForLayout = null; }
            if (!showUI) showUI = true;
            return true;
        }

        void Update()
        {
            // Frame-latched Basic / Advanced UI mode apply (design 7.2). Unity runs Update
            // before OnGUI, so latching here gives every UiSurfaceVisibility gate one
            // stable mode across this frame's Layout and Repaint passes. Ahead of every
            // early-out below on purpose: the main window draws regardless of whether
            // there is any committed recording to play back.
            ParsekUI.ApplyPendingUiComplexityModeIfAny();

            // The Parsek menus key (stock Settings > Input, default Y), ahead of every
            // early-out below: it works whether or not anything plays back.
            HandleParsekMenusKey();

            // A claimed player vessel's leave from FLIGHT queued its one screen message for
            // this scene (stock drops messages on a scene load). Inert when none is queued.
            ClaimedPlayerVesselLeave.TickPendingNotice();
            markerRefresh.Tick();

            // The scene is being left and its scenario is gone: nothing below may read the
            // timeline without the supersede rows.
            if (scenarioGate.SkipFrame(!object.ReferenceEquals(null, ParsekScenario.Instance))) return;

            // During rewind, Planetarium UT is still the pre-rewind future value until
            // the deferred coroutine sets the correct UT. Skip all playback + spawn logic
            // to prevent future ghosts and premature vessel spawns.
            if (RecordingStore.RewindUTAdjustmentPending) return;

            LaunchSiteRecoverPrompt.Current?.Tick(markerRefresh.BuildingScreenOpen);

            // Vessel name decisions re-applied when the committed set moved (vessel names
            // design 7.4). Inert with no decision.
            VesselNameStore.SelfHealTick(inFlight: false, realtime: Time.realtimeSinceStartup);
            // Alarms kept across a rewind follow their ships (flight recorder design 14.1).
            AlarmShipLinks.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);
            KerbalAlarmClockAlarms.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);

            // [ERS-exempt] reason: same as constructor — ParsekKSC keys ghost
            // state by committed recording index. See TODO(phase 6+) above.
            var committed = RecordingStore.CommittedRecordings;
            double currentUT = Planetarium.GetUniversalTime();
            kscLoopTurnBackCache.BeginFrame();
            kscLedgerClock.Advance(currentUT);
            // Time passes here (KSC warp) with no scene change: a Recovered flight's crew
            // hold that the clock has just reached is released by one recalculation.
            // Two double comparisons per frame; the recalculation runs once per release.
            LedgerOrchestrator.RecalculateIfKerbalReservationReleaseDue(
                currentUT, "ksc-reservation-release");

            // Reconcile already-spawned ghosts against the (possibly shrunk) committed
            // list before any early-out. kscGhosts / kscOverlapGhosts are keyed by
            // committed-recording index, so when CommittedRecordings empties or shrinks
            // while a KSC ghost is live (an internal removal while sitting in the Space
            // Center, a test tearing down its committed tree),
            // the per-index loop below never revisits the now out-of-range keys. Without
            // this reap the ghost hangs frozen above the pad with engines / audio running
            // until the next scene change destroys it.
            // The rows of further ships end with the last recording: no unit build runs past the exit below.
            if (committed.Count == 0) PlaybackRows.Publish(null);
            ReapOrphanedKscGhosts(PlaybackRows.All.Count);

            if (committed.Count == 0) ClearHeldShipsKsc("no-recordings");
            if (committed.Count == 0) return;

            // One live-vessel set per frame for the predicted-tail hide below (the cache is
            // otherwise only invalidated by the FLIGHT and Tracking Station passes).
            GhostPlaybackLogic.InvalidateVesselCache();

            var supersedes = CurrentRecordingSupersedes();
            var retirements = CurrentRecordingRewindRetirements();

            float warpRate = TimeWarp.CurrentRate;
            bool suppressGhosts = GhostPlaybackLogic.ShouldSuppressGhosts(warpRate);
            bool suppressVisualFx = GhostPlaybackLogic.ShouldSuppressVisualFx(warpRate);

            // === Mission loop-unit drive (Phase E — KSC parity) ===
            // Recompute the LoopUnitSet only when its inputs change (cheap signature gates the
            // allocating, Verbose-logging MissionLoopUnitBuilder.Build), then assign the cached set
            // to currentLoopUnits every frame. KSC builds from the SAME (committed, missions, trees)
            // the flight engine consumes, so member indices align with this Update()'s committed
            // index and a looped Mission renders identically in the tracking station and in flight.
            // It publishes the rows of the flights' further ships too, which the walk below plays
            // after the committed ones.
            DriveMissionLoopUnits(committed);
            olderCopyBuiltThisFrame = false;
            IReadOnlyList<Recording> rows = PlaybackRows.All;

            RebuildAutoLoopLaunchScheduleCache(committed);

            if (suppressGhosts)
                loggedReshow.Clear();

            // The ghost-chain map the end spawns read, built at most once per pass and only
            // when a spawn decision actually runs (TrySpawnAtRecordingEnd's latch).
            passGhostChains = null;
            passGhostChainsBuilt = false;

            // The cached map the flight pass and the Tracking Station read; asking per recording
            // builds a set and a list for each (todo PER-FRAME-COSTS-2026-12-22).
            var timelineInactiveIds = EffectiveState.ComputeTimelineInactiveRecordingIds(
                committed, supersedes, retirements);
            var structuralPass = new KscStructuralPassCounts();
            int failedThisFrame = 0, pausedThisFrame = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                // What the career has of the recording is read and written on the recording; only its loop is drawn
                // from the row (Recording.Tail).
                var rec = rows[i]?.ShipRowOf != null ? rows[i] : rows[i]?.Flown;
                // One recording that throws stays alone (todo PAT-6): it is logged and paused, and
                // the later recordings still get their frame and their end-of-flight spawn.
                if (kscFailurePause.Count > 0 && IsKscRecordingPaused(rec))
                {
                    pausedThisFrame++;
                    continue;
                }
                try
                {
                    if (rec?.ShipRowOf != null)
                        UpdateKscShipRow(i, rec, rows, currentUT, timelineInactiveIds,
                            warpRate, suppressGhosts, suppressVisualFx);
                    else
                        UpdateKscRecordingPlayback(i, rec, rows, currentUT, timelineInactiveIds,
                            ref structuralPass, warpRate, suppressGhosts, suppressVisualFx);
                }
                catch (Exception ex)
                {
                    failedThisFrame++;
                    ContainKscRecordingFailure(i, rec, ex);
                    continue;
                }
                if (kscFailurePause.Count > 0)
                    NoteKscRecordingWorked(i, rec);
            }
            UpdateHeldShipsKsc(currentUT);
            LogKscPassFailures(failedThisFrame, pausedThisFrame, currentUT);

            // One line per change of the pass's structural split, never per frame; the
            // comparison is on three ints, so a steady pass allocates nothing.
            if (ShouldLogKscStructuralPass(structuralPass, lastLoggedStructuralPass))
            {
                lastLoggedStructuralPass = structuralPass;
                ParsekLog.Verbose("KSCSpawn", FormatKscStructuralPassSummary(structuralPass));
            }
        }

        /// <summary>
        /// One committed recording's turn of <see cref="Update"/>'s playback loop: the replay-scope
        /// latch, the timeline-inactive and structural exits, the hidden-playback spawn, the loop
        /// first-run spawn and the loop-unit / loop / non-loop dispatch. Every early exit of the
        /// old loop body is a return here. The loop guards the call (todo PAT-6).
        /// </summary>
        private void UpdateKscRecordingPlayback(int i, Recording rec, IReadOnlyList<Recording> committed,
            double currentUT, Dictionary<string, TimelineInactiveReason> timelineInactiveIds,
            ref KscStructuralPassCounts structuralPass, float warpRate, bool suppressGhosts, bool suppressVisualFx)
        {
            PlaybackEntryFailurePause.ThrowIfArmedForTesting(rec.RecordingId);
            // BUG-B: maintain the replay-scope latch every frame and decide whether
            // this committed recording is purely historical (the player progressed
            // past it in normal forward time and never rewound to replay it). Gates
            // the non-looping render/spawn branches below and every recording's
            // terminal SPAWN, including a looping one's first run
            // (TryLoopFirstRunSpawnKsc); looping + mission-unit RENDERS (explicit live
            // opt-in) run through their own branches and ignore it. The active re-fly session's
            // own tree is exempt (IsInReFlySessionTree). Orbital recordings whose extrapolated tail extends past the
            // live UT would otherwise draw a duplicate ghost of the player's
            // still-live vessel at the Space Center.
            GhostReplayScope replayScope = GhostPlaybackLogic.ResolveReplayScope(
                rec, currentLoopUnits.IsMember(i) || rec.LoopPlayback, currentUT,
                SessionSuppressionState.ActiveMarker, notePlayhead: true);

            TimelineInactiveReason inactiveReason = TimelineInactiveReason.None;
            if (!string.IsNullOrEmpty(rec.RecordingId)
                && timelineInactiveIds.TryGetValue(rec.RecordingId, out inactiveReason))
            {
                if (kscGhosts.ContainsKey(i))
                {
                    ParsekLog.Verbose("KSCGhost",
                        $"Ghost #{i} \"{rec.VesselName}\" inactive timeline reason={inactiveReason} - destroying");
                    DestroyKscGhost(kscGhosts[i], i);
                    kscGhosts.Remove(i);
                    loggedGhostSpawn.Remove(i);
                }
                DestroyAllKscOverlapGhosts(i);
                return;
            }

            // Ahead of every draw decision: a recording's flags replay whether or not the
            // Space Center draws it (off Kerbin, hidden, warped through, a loop member).
            // With a ghost still up, its own timeline-complete exit walks them this frame.
            if (!kscGhosts.ContainsKey(i))
                flagCatchUp.Tick(rec, currentUT,
                    replays: (!replayScope.HoldsSpawn || PlaybackScopeTracker.OwesFlags(rec.RecordingId))
                        && (SessionSuppressionState.ActiveMarker == null
                            || !SessionSuppressionState.IsSuppressedRecordingIndex(i)));

            // Structural split: a recording the Space Center cannot draw (off Kerbin)
            // still runs its end spawn; one with no usable trajectory runs neither.
            KscStructuralDispatch structuralDispatch = DecideKscStructuralDispatch(
                rec,
                currentLoopUnits.IsMember(i) || rec.LoopPlayback,
                currentUT,
                replayScope.HoldsSpawn,
                out KscStructuralRoute structuralRoute,
                out string structuralReason);
            structuralPass.Count(structuralRoute);
            if (structuralDispatch != KscStructuralDispatch.Render)
            {
                if (kscGhosts.ContainsKey(i))
                {
                    ParsekLog.Verbose("KSCGhost",
                        $"Ghost #{i} \"{rec.VesselName}\" not drawable at the Space Center " +
                        $"({structuralReason}) - destroying");
                    DestroyKscGhost(kscGhosts[i], i);
                    kscGhosts.Remove(i);
                    loggedGhostSpawn.Remove(i);
                }
                DestroyAllKscOverlapGhosts(i);
                RunKscSpawnOnlyDispatch(
                    structuralDispatch, i, rec, currentUT, replayScope.HoldsSpawn, structuralReason);
                return;
            }

            // Visibility-only reject (PlaybackEnabled=false): ghost must not render,
            // but the recording's career effect still applies — so once past-end,
            // drive the same persistent-vessel spawn path the visible branch would.
            // Bug #433.
            if (!rec.GhostVisible)
            {
                if (kscGhosts.ContainsKey(i))
                {
                    ParsekLog.Verbose("KSCGhost",
                        $"Ghost #{i} \"{rec.VesselName}\" playback disabled — destroying visual");
                    DestroyKscGhost(kscGhosts[i], i);
                    kscGhosts.Remove(i);
                    loggedGhostSpawn.Remove(i);
                }
                DestroyAllKscOverlapGhosts(i);
                // BUG-B: a historical (never-replayed) recording must not spawn its
                // terminal vessel even when playback-disabled — the career-effect
                // spawn is only due once the recording has actually been replayed.
                if (currentUT > rec.EndUT && !replayScope.HoldsSpawn)
                {
                    LogPlaybackDisabledPastEndSpawnAttemptOnce(
                        rec,
                        i,
                        "playback-disabled-past-end",
                        loggedPlaybackDisabledPastEndSpawnAttempts);
                    // A hidden looping recording's spawn is still its first run's.
                    TrySpawnAtRecordingEnd(i, rec, loopFirstRun: rec.LoopPlayback);
                }
                return;
            }

            // === Loop first run is real (flight parity) ===
            // Both loop branches below replay on a loop clock and never reach the
            // timeline-complete spawn, so a looping recording's first run (its own UT
            // window) fires its one real terminal spawn here.
            if (currentLoopUnits.IsMember(i) || rec.LoopPlayback)
                TryLoopFirstRunSpawnKsc(i, rec, currentUT, replayScope.HoldsSpawn);

            // === Mission loop-unit follower interception (Phase E parity) ===
            // HOISTED above the per-recording LoopPlayback gate (mirrors Phase D in flight):
            // Mission members do NOT carry their own LoopPlayback flag, so the interception must
            // run regardless of rec.LoopPlayback. If this index is a member of a Mission loop
            // unit, it is driven by the unit's SHARED span clock (the SAME LoopUnitSet the flight
            // engine consumes), NOT its own per-recording loop clock. Route it through
            // UpdateUnitMemberKsc and skip the standalone overlap / single / non-looping dispatch
            // below. Dormant until a Mission loops (currentLoopUnits Empty), so non-members fall
            // straight through with no behavior change.
            if (currentLoopUnits.TryGetUnitForMember(i, out GhostPlaybackLogic.LoopUnit unit))
            {
                UpdateUnitMemberKsc(
                    i, committed[i], currentUT, unit, committed, warpRate, suppressGhosts, suppressVisualFx);
                return;
            }

            // Branch: looping recordings — #381 dispatch on period < duration (overlap).
            if (rec.LoopPlayback)
            {
                double duration = GhostPlaybackEngine.EffectiveLoopDuration(rec);
                if (duration <= LoopTiming.MinLoopDurationSeconds) return;

                double intervalSeconds = GetLoopIntervalSeconds(rec, i, autoLoopLaunchSchedules);
                if (GhostPlaybackLogic.IsOverlapLoop(intervalSeconds, duration))
                {
                    // Period < duration: successive launches overlap, multi-ghost path.
                    if (TryGetLoopSchedule(
                            rec,
                            i,
                            autoLoopLaunchSchedules,
                            out double playbackStartUT,
                            out double scheduleStartUT,
                            out _,
                            out _))
                    {
                        UpdateOverlapKsc(
                            i,
                            rec,
                            currentUT,
                            intervalSeconds,
                            duration,
                            playbackStartUT,
                            scheduleStartUT,
                            warpRate,
                            suppressGhosts,
                            suppressVisualFx);
                    }
                    return;
                }

                // Period >= duration: single-ghost path — clean up any leftover overlaps
                DestroyAllKscOverlapGhosts(i);

                double targetUT;
                long cycleIndex;
                bool inPauseWindow;
                bool inRange = TryComputeLoopUT(rec, currentUT,
                    out targetUT, out cycleIndex, out inPauseWindow, i, autoLoopLaunchSchedules);

                UpdateSingleGhostKsc(i, rec, currentUT, targetUT, cycleIndex,
                    inRange, inPauseWindow, warpRate, suppressGhosts, suppressVisualFx);
            }
            else
            {
                // Non-looping: raw UT range check
                DestroyAllKscOverlapGhosts(i);
                // BUG-B: suppress render + terminal spawn for a purely-historical
                // recording. Without this, an orbital recording whose extrapolated
                // window still straddles the live UT renders a duplicate ghost of
                // the player's still-live vessel (and exits-range into a spurious
                // terminal spawn) during a normal forward playthrough.
                if (replayScope.HidesGhost)
                {
                    if (kscGhosts.ContainsKey(i))
                    {
                        ParsekLog.Verbose("KSCGhost",
                            $"Ghost #{i} \"{rec.VesselName}\" historical (never replayed) — destroying");
                        DestroyKscGhost(kscGhosts[i], i);
                        kscGhosts.Remove(i);
                        loggedGhostSpawn.Remove(i);
                    }
                    return;
                }
                // Owner ruling Q1b, FLIGHT parity: past its last real sample the predicted
                // tail is not drawn while the vessel it predicts is still in the world.
                if (GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(
                        rec, currentUT, loopingLike: false, RealVesselExistsForRecordingDelegate))
                {
                    if (kscGhosts.ContainsKey(i))
                    {
                        ParsekLog.Verbose("KSCGhost",
                            $"Ghost #{i} \"{rec.VesselName}\" on its predicted tail beside the live vessel - destroying");
                        DestroyKscGhost(kscGhosts[i], i);
                        kscGhosts.Remove(i);
                        loggedGhostSpawn.Remove(i);
                    }
                    ParsekLog.VerboseRateLimited(
                        "PredictedTakeover",
                        "ksc-predicted-tail-live-vessel-" + (rec.RecordingId ?? "idx-" + i),
                        $"Predicted tail ghost hidden (KSC): rec={rec.RecordingId ?? "(null)"} " +
                        $"vessel='{rec.VesselName}' pid={rec.VesselPersistentId} - the vessel it predicts is live",
                        5.0);
                    return;
                }
                double targetUT = SeamCarryTable.TryHold(i, rec.EndUT, currentUT, out double heldUT) && !BreaksUpAtItsEnd(rec)
                    ? heldUT : currentUT;
                bool inRange = targetUT >= rec.StartUT && targetUT <= rec.EndUT;
                // Past its end a ship that waits for a later flight stands where it ended.
                bool wasWaiting = rec.RecordingId != null && waitingShipsNoted.ContainsKey(rec.RecordingId);
                bool stands = !inRange && UpdateWaitingShipKsc(i, rec, currentUT);
                if (stands)
                {
                    targetUT = rec.EndUT;
                    inRange = true;
                }
                // A ghost on the real clock carries no loop cycle, as in flight: when its mission's
                // loop goes live, the handover tells it from cycle 0 (HandOverFirstRunKsc).
                UpdateSingleGhostKsc(i, rec, currentUT, targetUT,
                    GhostPlaybackLogic.OrdinaryGhostCycleIndex, inRange, false,
                    warpRate, suppressGhosts && !stands, suppressVisualFx);
                // Its ghost has no end for now, so the flags past its last sample are planted here.
                if (stands && !wasWaiting && kscGhosts.TryGetValue(i, out GhostPlaybackState standing))
                    GhostPlaybackLogic.ApplyFlagEventsAtTimelineEnd(standing, rec, currentUT, "ksc");
            }
        }

        /// <summary>
        /// The turn of a further ship's row (<see cref="PlaybackRows"/>): the unit clock's ghost and
        /// nothing else. Whatever a recording does here for the career (replay latch, flags planted while
        /// undrawn, its vessel at the end) is the recorded flight's own turn.
        /// </summary>
        private void UpdateKscShipRow(int i, Recording row, IReadOnlyList<Recording> rows, double currentUT,
            Dictionary<string, TimelineInactiveReason> timelineInactiveIds,
            float warpRate, bool suppressGhosts, bool suppressVisualFx)
        {
            bool underWay = currentLoopUnits.TryGetUnitForMember(i, out GhostPlaybackLogic.LoopUnit unit);
            if (DrawsKscShipRow(row, underWay, timelineInactiveIds))
                UpdateUnitMemberKsc(i, row, currentUT, unit, rows, warpRate, suppressGhosts, suppressVisualFx);
            else
                DestroyUnitMemberKscGhostIfActive(i, row);
        }

        /// <summary>
        /// Is the row of a further ship drawn at the Space Center: its ship is under way
        /// (<paramref name="underWay"/>, a live unit holds the row) and its recording passes every reason a
        /// recording is not drawn for. Pure.
        /// </summary>
        internal static bool DrawsKscShipRow(Recording row, bool underWay,
            Dictionary<string, TimelineInactiveReason> timelineInactiveIds)
        {
            return underWay && row?.ShipRowOf != null
                && (timelineInactiveIds == null || row.ShipRowOf.RecordingId == null
                    || !timelineInactiveIds.ContainsKey(row.ShipRowOf.RecordingId))
                && IsKscDrawEligible(row)
                && row.GhostVisible;
        }

        private void RebuildAutoLoopLaunchScheduleCache(IReadOnlyList<Recording> recordings)
        {
            autoLoopLaunchSchedules.Clear();
            autoLoopQueueScratch.Clear();
            if (recordings == null || recordings.Count == 0)
                return;

            // Normalize a null snapshot to Empty (mirrors GhostPlaybackEngine.SetLoopUnits). The
            // field is initialized to Empty and set each Update() before this runs, but a direct
            // test invocation can leave it unset; treat that as "no units" rather than throwing.
            var loopUnits = currentLoopUnits ?? GhostPlaybackLogic.LoopUnitSet.Empty;

            double globalInterval = ParsekSettings.Current?.autoLoopIntervalSeconds
                                    ?? LoopTiming.DefaultLoopIntervalSeconds;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording recording = recordings[i];
                if (!GhostPlaybackLogic.ShouldUseGlobalAutoLaunchQueue(recording))
                    continue;

                // Mission loop-unit members are scheduled by their unit's span clock, not the flat
                // global stagger. Exclude them by unit membership (independent of LoopPlayback),
                // mirroring the flight engine's single global-queue exclusion point;
                // UpdateUnitMemberKsc takes over their playback. Dormant when no Mission loops.
                if (loopUnits.OwnerByIndex.TryGetValue(i, out int unitOwner))
                {
                    ParsekLog.VerboseOnChange(
                        "Loop",
                        "ksc-mission-loop-exclude-" + i.ToString(CultureInfo.InvariantCulture),
                        unitOwner.ToString(CultureInfo.InvariantCulture),
                        "Mission-loop member recIdx=" + i.ToString(CultureInfo.InvariantCulture)
                            + " excluded from KSC global auto queue (unit owner="
                            + unitOwner.ToString(CultureInfo.InvariantCulture) + ")");
                    continue;
                }

                autoLoopQueueScratch.Add(new AutoLoopQueueCandidate(
                    i,
                    GhostPlaybackEngine.EffectiveLoopStartUT(recording),
                    GhostPlaybackEngine.EffectiveLoopEndUT(recording),
                    recording.RecordingId));
            }

            if (autoLoopQueueScratch.Count == 0)
                return;

            autoLoopQueueScratch.Sort(CompareAutoLoopQueueCandidates);
            double launchGapSeconds = GhostPlaybackLogic.ResolveLoopInterval(
                recordings[autoLoopQueueScratch[0].RecordingIndex],
                globalInterval,
                LoopTiming.DefaultLoopIntervalSeconds,
                LoopTiming.MinCycleDuration);
            double anchorUT = autoLoopQueueScratch[0].PlaybackStartUT;
            double cadenceSeconds = launchGapSeconds * autoLoopQueueScratch.Count;
            string orderedIds = BuildAutoLoopQueueOrderedIds(autoLoopQueueScratch);
            string fingerprint = BuildAutoLoopQueueFingerprint(autoLoopQueueScratch, anchorUT, cadenceSeconds);
            ParsekLog.VerboseOnChange("KSC",
                "auto-loop-queue",
                fingerprint,
                $"Auto loop queue rebuilt: count={autoLoopQueueScratch.Count} " +
                $"anchorUT={anchorUT.ToString("R", CultureInfo.InvariantCulture)} " +
                $"cadence={cadenceSeconds.ToString("R", CultureInfo.InvariantCulture)}s " +
                $"orderedIds={orderedIds}");
            for (int slot = 0; slot < autoLoopQueueScratch.Count; slot++)
            {
                AutoLoopQueueCandidate candidate = autoLoopQueueScratch[slot];
                autoLoopLaunchSchedules[candidate.RecordingIndex] =
                    new GhostPlaybackLogic.AutoLoopLaunchSchedule(
                        anchorUT + (slot * launchGapSeconds),
                        cadenceSeconds,
                        slot,
                        autoLoopQueueScratch.Count);
            }
        }

        /// <summary>
        /// Applies a ghost-audio action to all active KSC ghost states.
        /// Shared by the pause-menu handlers and unit-testable without Unity audio.
        /// </summary>
        internal static (int primaryCount, int overlapCount) ApplyAudioActionToGhostSet(
            Dictionary<int, GhostPlaybackState> primaryGhosts,
            Dictionary<int, List<GhostPlaybackState>> overlapGhosts,
            Action<GhostPlaybackState> applyAudioAction)
        {
            if (applyAudioAction == null)
                throw new ArgumentNullException(nameof(applyAudioAction));

            int primaryCount = 0;
            if (primaryGhosts != null)
            {
                foreach (var kvp in primaryGhosts)
                {
                    applyAudioAction(kvp.Value);
                    primaryCount++;
                }
            }

            int overlapCount = 0;
            if (overlapGhosts != null)
            {
                foreach (var kvp in overlapGhosts)
                {
                    if (kvp.Value == null) continue;
                    for (int i = 0; i < kvp.Value.Count; i++)
                    {
                        applyAudioAction(kvp.Value[i]);
                        overlapCount++;
                    }
                }
            }

            return (primaryCount, overlapCount);
        }

        internal (int primaryCount, int overlapCount) ApplyAudioActionToActiveGhosts(
            Action<GhostPlaybackState> applyAudioAction,
            string actionLabel)
        {
            var counts = ApplyAudioActionToGhostSet(kscGhosts, kscOverlapGhosts, applyAudioAction);
            ParsekLog.Verbose("GhostAudio",
                $"KSC {actionLabel}: {counts.primaryCount} primary + {counts.overlapCount} overlap ghost(s)");
            return counts;
        }

        internal static bool ShouldApplyRuntimeGhostEvents(bool pauseMenuOpen, bool inCullRange)
        {
            return !pauseMenuOpen && inCullRange;
        }

        internal static bool ShouldQueueKscExplicitExplosionAudio(
            bool pauseMenuOpen,
            GhostPlaybackLogic.StockExplosionFxResult stockResult)
        {
            return !pauseMenuOpen
                && stockResult == GhostPlaybackLogic.StockExplosionFxResult.StockFailedCustomVisualSpawned;
        }

        void PauseGhostAudioIfMenuOpen(GhostPlaybackState state)
        {
            if (!pauseMenuOpen) return;
            PauseGhostAudioAction(state);
        }

        /// <summary>
        /// Pauses all KSC ghost audio when the stock pause menu opens.
        /// </summary>
        void OnGamePause()
        {
            pauseMenuOpen = true;
            ApplyAudioActionToActiveGhosts(PauseGhostAudioAction, "OnGamePause");
            int pausedOneShots = PauseExplosionOneShotAudioAction != null
                ? PauseExplosionOneShotAudioAction()
                : 0;
            ParsekLog.Verbose("GhostAudio",
                $"KSC OnGamePause: paused {pausedOneShots} independent explosion one-shot source(s)");
        }

        /// <summary>
        /// Resumes all KSC ghost audio when the stock pause menu closes.
        /// </summary>
        void OnGameUnpause()
        {
            pauseMenuOpen = false;
            ApplyAudioActionToActiveGhosts(UnpauseGhostAudioAction, "OnGameUnpause");
            int unpausedOneShots = UnpauseExplosionOneShotAudioAction != null
                ? UnpauseExplosionOneShotAudioAction()
                : 0;
            ParsekLog.Verbose("GhostAudio",
                $"KSC OnGameUnpause: resumed {unpausedOneShots} independent explosion one-shot source(s)");
        }

        /// <summary>
        /// Emits exactly one INFO per (recordingIndex, userPeriod,
        /// effectiveCadence, duration) tuple for the KSC overlap path.
        /// Re-emits only when one of the inputs changes. Steady-state silent.
        /// </summary>
        private void LogKscCadenceIfChanged(
            int recIdx, Recording rec,
            double userPeriod, double effectiveCadence, double duration)
        {
            var tuple = (userPeriod, effectiveCadence, duration);
            if (lastLoggedKscCadence.TryGetValue(recIdx, out var prev) && prev.Equals(tuple))
                return;
            lastLoggedKscCadence[recIdx] = tuple;

            string vesselName = rec != null ? rec.VesselName ?? "?" : "?";
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            long cycleCount = duration > 0 && effectiveCadence > 0
                ? (long)Math.Ceiling(duration / effectiveCadence)
                : 0;
            bool adjusted = Math.Abs(effectiveCadence - userPeriod) > 1e-6;
            string verdict = adjusted
                ? "auto-adjusted (cap reached)"
                : "no adjustment";
            ParsekLog.Info("KSC",
                $"Loop cadence #{recIdx} \"{vesselName}\": requested={userPeriod.ToString("F2", ic)}s " +
                $"duration={duration.ToString("F2", ic)}s cap={GhostPlayback.MaxOverlapGhostsPerRecording} " +
                $"effective={effectiveCadence.ToString("F2", ic)}s (cycles={cycleCount}) {verdict}");
        }

        /// <summary>
        /// The Space Center half of <see cref="GhostPlaybackEngine.IsCycleEndTooOldForEffects"/>: whether
        /// warp skipped the end of launch <paramref name="endedCycle"/> long ago. A mission loop member
        /// has no schedule of its own: its end is at least as old as the time the new launch has flown.
        /// </summary>
        bool IsKscCycleEndTooOld(
            int recIdx, Recording rec, double currentUT, double targetUT, long endedCycle, long newCycle,
            float warpRate, string where)
        {
            if (rec.TerminalStateValue != TerminalState.Destroyed)
                return false;
            double endAge = double.NaN;
            if (currentLoopUnits.TryGetUnitForMember(recIdx, out GhostPlaybackLogic.LoopUnit unit))
                endAge = newCycle > endedCycle + 1
                    ? double.PositiveInfinity
                    : targetUT - unit.MemberStartUT(recIdx, rec.StartUT);
            else if (TryGetLoopSchedule(rec, recIdx, autoLoopLaunchSchedules,
                    out _, out double scheduleStartUT, out double duration, out double intervalSeconds))
                endAge = GhostPlaybackEngine.CycleEndAgeSeconds(
                    currentUT, scheduleStartUT, duration, intervalSeconds, endedCycle);
            if (!GhostPlaybackEngine.IsCycleEndTooOldForEffects(endAge, warpRate))
                return false;
            ParsekLog.VerboseRateLimited("KSCGhost",
                "loop-end-too-old-" + recIdx.ToString(CultureInfo.InvariantCulture),
                "Loop end effects skipped for ghost #" + recIdx.ToString(CultureInfo.InvariantCulture)
                    + " \"" + rec.VesselName + "\" at " + where + ": the end is at least "
                    + endAge.ToString("F1", CultureInfo.InvariantCulture) + "s past, warp hid it");
            return true;
        }

        /// <summary>
        /// Single-ghost playback path (positive/zero loop interval, or non-looping).
        /// </summary>
        void UpdateSingleGhostKsc(int recIdx, Recording rec,
            double currentUT, double targetUT, long cycleIndex,
            bool inRange, bool inPauseWindow, float warpRate,
            bool suppressGhosts, bool suppressVisualFx)
        {
            GhostPlaybackState state;
            kscGhosts.TryGetValue(recIdx, out state);
            bool ghostActive = state != null && state.ghost != null;

            if (suppressGhosts && GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(
                    warpRate, rec, targetUT))
            {
                if (ghostActive && state.ghost.activeSelf)
                {
                    state.ghost.SetActive(false);
                    ParsekLog.Verbose("KSCGhost",
                        $"Ghost #{recIdx} hidden: warp {warpRate.ToString("F1", CultureInfo.InvariantCulture)}x > {WarpThresholds.GhostHide}x");
                }
                return;
            }

            if (inRange && !inPauseWindow)
            {
                // Loop cycle change: destroy + respawn to guarantee clean visual state. A Mission
                // loop unit member carries no per-recording LoopPlayback flag (its cycleIndex is the
                // shared unitCycle), so include unit membership here, otherwise the per-cycle
                // teardown/respawn never fires for members and explosion-dedup / event-replay state
                // is never reset across span-clock wraps (flight rebuilds unconditionally on cycle
                // change). Empty set => IsMember is always false, so non-looping behavior is unchanged.
                if (ghostActive && (rec.LoopPlayback || currentLoopUnits.IsMember(recIdx))
                    && state.loopCycleIndex != cycleIndex)
                {
                    long oldCycle = state.loopCycleIndex;
                    bool endpointPositioned = PositionGhostAtLoopEndpoint(recIdx, rec, state);
                    if (!IsKscCycleEndTooOld(recIdx, rec, currentUT, targetUT, oldCycle, cycleIndex, warpRate, "cycle-change")
                        && ShouldTriggerKscExplosionAtCurrentPose(state, endpointPositioned, recIdx, rec, "cycle-change")
                        && GhostPlaybackLogic.ShouldTriggerExplosionAtPlaybackUT(
                            rec, GhostPlaybackEngine.ResolveLoopPlaybackEndpointUT(rec)))
                    {
                        TriggerExplosionIfDestroyed(state, rec, recIdx);
                    }
                    DestroyKscGhost(state, recIdx);
                    kscGhosts.Remove(recIdx);
                    ghostActive = false;
                    state = null;
                    ParsekLog.Verbose("KSCGhost",
                        $"Ghost #{recIdx} \"{rec.VesselName}\" cycle change {oldCycle}→{cycleIndex}");
                }

                bool justSpawned = false;
                if (!ghostActive)
                {
                    state = SpawnKscGhost(rec, recIdx);
                    if (state == null) return;
                    state.loopCycleIndex = cycleIndex;
                    kscGhosts[recIdx] = state;
                    PauseGhostAudioIfMenuOpen(state);
                    justSpawned = true;
                    if (loggedGhostSpawn.Add(recIdx))
                        ParsekLog.Verbose("KSCGhost", FormatEnteredRange(recIdx, rec, targetUT, cycleIndex));
                }
                else if (!state.ghost.activeSelf && !IsPastKscCullDistance(state.ghost))
                {
                    state.ghost.SetActive(true);
                    if (loggedReshow.Add(recIdx))
                        ParsekLog.Verbose("KSCGhost",
                            $"Ghost #{recIdx} \"{rec.VesselName}\" re-shown after warp-down");
                }

                bool positioned = InterpolateAndPositionKsc(
                    state, rec,
                    ref state.playbackIndex,
                    ref state.kscPlaybackFrameSourceKey,
                    targetUT,
                    recIdx);

                // Distance culling: skip expensive part events for ghosts too far from camera
                bool canRunRuntimeEvents = positioned && ShouldApplyRuntimeGhostEvents(pauseMenuOpen, IsGhostInCullRange(state.ghost));
                if (canRunRuntimeEvents)
                {
                    // On the just-spawned frame the cursor catches up from index 0 to targetUT; if
                    // the member is start-trimmed (or first appears mid-trajectory) that catch-up
                    // crosses the decouple, so suppress its transient puff (the mesh still hides the
                    // decoupled part). Matches the flight engine's silent prime-on-spawn. Untrimmed
                    // ghosts spawning at their start catch up zero events, so this is a no-op there.
                    JudgeKscWaterDeaths(recIdx, rec, state, targetUT, destroyedEnd: false);
                    GhostPlaybackLogic.ApplyPartEvents(recIdx, rec, targetUT, state,
                        allowTransientEffects: !justSpawned);
                    GhostPlaybackLogic.ApplyLoopUnitPartMask(currentLoopUnits, loopPartMaskGeneration, recIdx, state);
                    GhostPlaybackLogic.ApplyFlagEvents(state, rec, targetUT);
                    GhostKerbalAnimator.Apply(state, rec, targetUT, GhostPlaybackLogic.ReplayWouldPlant);
                }
                if (positioned)
                    ApplyKscFrameFx(state, suppressVisualFx);

                bool shouldTriggerExplosion = GhostPlaybackLogic.ShouldTriggerExplosionAtPlaybackUT(rec, targetUT);

                if (ShouldTriggerKscExplosionAtCurrentPose(state, positioned, recIdx, rec, "single-update")
                    && !state.explosionFired && shouldTriggerExplosion)
                    TriggerExplosionIfDestroyed(state, rec, recIdx);
            }
            else if (ghostActive)
            {
                if (inPauseWindow)
                {
                    bool positioned = PositionGhostAtLoopEndpoint(recIdx, rec, state);
                    if (!state.explosionFired
                        && IsKscCycleEndTooOld(recIdx, rec, currentUT, targetUT, cycleIndex, cycleIndex, warpRate, "pause-window"))
                        state.explosionFired = true; // spent, as an explosion out of view at warp is
                    if (ShouldTriggerKscExplosionAtCurrentPose(state, positioned, recIdx, rec, "pause-window")
                        && !state.explosionFired
                        && GhostPlaybackLogic.ShouldTriggerExplosionAtPlaybackUT(
                            rec, GhostPlaybackEngine.ResolveLoopPlaybackEndpointUT(rec)))
                    {
                        TriggerExplosionIfDestroyed(state, rec, recIdx);
                    }
                    if (!state.pauseHidden)
                    {
                        state.pauseHidden = true;
                        GhostPlaybackLogic.HideAllGhostParts(state);
                        ParsekLog.Verbose("KSCGhost",
                            $"Ghost #{recIdx} \"{rec.VesselName}\" hidden during loop pause window");
                    }
                }
                else
                {
                    bool endpointPositioned = PositionGhostAtLoopEndpoint(recIdx, rec, state);
                    if (ShouldTriggerKscExplosionAtCurrentPose(state, endpointPositioned, recIdx, rec, "timeline-complete"))
                        TriggerExplosionIfDestroyed(state, rec, recIdx);
                    // A flag event recorded in the last frame can sit past the final sample.
                    GhostPlaybackLogic.ApplyFlagEventsAtTimelineEnd(state, rec, currentUT, "ksc");
                    // Spawn real vessel when ghost timeline completes (bug #99)
                    TrySpawnAtRecordingEnd(recIdx, rec);
                    ParsekLog.Verbose("KSCGhost",
                        $"Ghost #{recIdx} \"{rec.VesselName}\" exited range at UT {currentUT:F1}");
                    DestroyKscGhost(state, recIdx);
                    kscGhosts.Remove(recIdx);
                    loggedGhostSpawn.Remove(recIdx);
                }
            }
            else if (!inRange && !inPauseWindow && currentUT > rec.EndUT)
            {
                // Ghost was never created (e.g., time-warped through the entire window)
                // but recording is past its end — still need to spawn the vessel (bug #99)
                TrySpawnAtRecordingEnd(recIdx, rec);
            }
        }

        /// <summary>
        /// Recompute the Mission LoopUnitSet only when its inputs change, then assign the cached set
        /// to <see cref="currentLoopUnits"/> every frame (member-index alignment is the contract:
        /// the same committed list is passed to <see cref="MissionLoopUnitBuilder.BuildSignature"/>
        /// and <see cref="MissionLoopUnitBuilder.Build"/> that the per-recording loop iterates).
        /// Mirrors <c>ParsekFlight.DriveMissionLoopUnits</c> (KSC has no engine, so it owns the
        /// cached set itself). Build (and its Verbose log) only fires on an actual input change.
        /// </summary>
        private void DriveMissionLoopUnits(IReadOnlyList<Recording> committed)
        {
            double autoLoopIntervalSeconds = ParsekSettings.Current?.autoLoopIntervalSeconds
                                             ?? LoopTiming.DefaultLoopIntervalSeconds;
            // Phase-lock (mission periodicity): the same live-body seam the flight engine + TS use.
            IBodyInfo bodyInfo = FlightGlobalsBodyInfo.Instance;
            TransitedBodyRotationMode tbrMode = ParsekSettings.LandingBodyAlignmentMode;
            // Force-faithful product knob (mirrors ParsekFlight / ParsekTrackingStation).
            bool forceFaithful = ParsekSettings.Current?.forceFaithfulLoopPlayback ?? false;

            // === Supply-route render union (Phase 3) ===
            // Same append shape as ParsekFlight: each ghost-driving route's route-owned backing
            // Mission is appended to a NEW unioned list (MissionStore.Missions is IReadOnlyList and
            // cannot be appended in place) that is the single argument to the unchanged
            // BuildSignature / Build, so route missions fold into the existing signature + collision
            // logging automatically.
            double routeSelectUT = Planetarium.GetUniversalTime();
            IReadOnlyList<Mission> routeMissions =
                Parsek.Logistics.RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                    Parsek.Logistics.RouteStore.CommittedRoutes, routeSelectUT);
            List<Mission> unioned = new List<Mission>(MissionStore.Missions);
            unioned.AddRange(routeMissions);

            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            string signature = MissionLoopUnitBuilder.BuildSignature(
                unioned, RecordingStore.CommittedTrees, committed, autoLoopIntervalSeconds, bodyInfo, tbrMode,
                forceFaithful, supersedes, EffectiveState.CurrentSupersedeStateVersion());
            if (!string.Equals(signature, lastLoopUnitSignature, StringComparison.Ordinal))
            {
                cachedLoopUnits = MissionLoopUnitBuilder.Build(
                    unioned, RecordingStore.CommittedTrees, committed, autoLoopIntervalSeconds, bodyInfo, tbrMode,
                    forceFaithful, supersedes: supersedes);
                lastLoopUnitSignature = signature;
                // Re-aim window entries are keyed by input digest (mirrors ParsekFlight / Tracking Station).
                Parsek.Reaim.ReaimPlaybackResolver.Shared.OnLoopUnitsRebuilt();
                ParsekLog.Verbose("Mission",
                    $"KSC Mission loop units rebuilt (signature changed): committed={committed?.Count ?? 0} " +
                    $"routeMissions={routeMissions.Count}");
            }
            // The further ships' rows go with the units that name them, before anything reads either.
            PlaybackRows.Publish(cachedLoopUnits.Ships?.Rows);
            PlaybackRows.Refresh();
            // M-A7 render-composition PLAN capture (mirrors ParsekFlight / ParsekTrackingStation).
            // Every frame so the recorder holds the live unit set; the plan RECORD is signature-deduped
            // inside NotePlan. Instant no-op when the manifest env gate is unarmed.
            Parsek.MapRender.RenderCompositionRecorder.NotePlan(
                "KSC", signature, cachedLoopUnits, PlaybackRows.WithoutTails, unioned, routeSelectUT);
            GhostPlaybackLogic.LoopUnitSet previousLoopUnits = currentLoopUnits;
            currentLoopUnits = MissionLoopUnitBuilder.ResolveLiveUnits(
                "KSC", cachedLoopUnits, currentLoopUnits, routeSelectUT, missions: unioned);
            LoopTails.Show(currentLoopUnits);
            if (ReferenceEquals(previousLoopUnits, currentLoopUnits))
                return;
            loopPartMaskGeneration++;
            foreach (int member in GhostPlaybackLogic.MembersHandedOver(previousLoopUnits, currentLoopUnits))
            {
                if (!kscGhosts.TryGetValue(member, out GhostPlaybackState flown) || flown == null)
                    continue;
                DestroyKscGhost(flown, member);
                kscGhosts.Remove(member);
                loggedGhostSpawn.Remove(member);
            }
        }

        /// <summary>
        /// Loop unit follower dispatch for the tracking station. Mirrors the flight engine's
        /// <c>GhostPlaybackEngine.UpdateUnitMemberPlayback</c>: it routes a unit member onto the
        /// unit's SHARED mission clock (the SAME <see cref="GhostPlaybackLogic.LoopUnit"/> the flight
        /// engine consumes, via the shared adapter <c>MissionLoopUnitBuilder.Build</c>) instead of
        /// the member's own per-recording loop clock, so a looped Mission replays as one unit in KSC
        /// identically to flight.
        ///
        /// There is NO cross-member selection: each member renders independently iff the shared
        /// spanLoopUT is in THIS member's own [StartUT, EndUT] (so debris render concurrently with
        /// their parent, exactly like a rewind), via the pure
        /// <see cref="GhostPlaybackLogic.DecideUnitMemberRender"/>. It renders THIS member at the
        /// span loopUT through the normal single-ghost path (<see cref="UpdateSingleGhostKsc"/> with
        /// inRange=true) or destroys its ghost directly. Hidden members are torn down directly here
        /// rather than routed through <see cref="UpdateSingleGhostKsc"/> with inRange=false, because
        /// that path fires the timeline-complete <c>TrySpawnAtRecordingEnd</c> - a loop cycle
        /// spawns nothing (the first run spawns once through TryLoopFirstRunSpawnKsc). During the inter-cycle tail-wait (cadence greater than span) every member
        /// hides.
        /// </summary>
        void UpdateUnitMemberKsc(
            int i, Recording rec, double currentUT, GhostPlaybackLogic.LoopUnit unit,
            IReadOnlyList<Recording> committed, float warpRate,
            bool suppressGhosts, bool suppressVisualFx)
        {
            string unitKey = "ksc-unit-" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture);

            // Interval-level start/end trim: this member's effective render window (its own range
            // unless the mission trimmed it). Used by both branches below instead of the raw
            // recording bounds, so an untrimmed mission keeps its full range (no behavior change).
            double memberStartUT = unit.MemberStartUT(i, rec.StartUT);
            double memberEndUT = unit.MemberEndUT(i, rec.EndUT);

            // MISSION SELF-OVERLAP at the Space Center: when the mission's overlap cadence is SHORTER
            // than the span, the whole mission relaunches every OverlapCadenceSeconds, so several
            // staggered instances play at once (a launch every period, exactly like flight and like a
            // single recording with period < duration). For THIS member that is a per-recording
            // overlap loop on the mission's launch cadence, staggered by the member's offset within
            // the span:
            //   scheduleStartUT = PhaseAnchorUT + (memberStart - spanStart)   (when THIS member launches)
            //   playbackStartUT = memberStart                                 (where in the member to start)
            //   duration        = memberEnd - memberStart                     (the member's own length)
            //   intervalSeconds = OverlapCadenceSeconds                       (the mission launch cadence)
            // Route through the existing single-recording UpdateOverlapKsc so kscOverlapGhosts[i] holds
            // the staggered instances (mirrors the flight engine's self-overlap branch). When the
            // cadence is >= the span there is no self-overlap and we fall through to the single
            // span-clock instance below (one replay at a time).
            if (GhostPlaybackLogic.UnitMemberOverlaps(unit))
            {
                double memberDuration = memberEndUT - memberStartUT;
                if (memberDuration <= 0)
                {
                    DestroyUnitMemberKscGhostIfActive(i, rec);
                    DestroyAllKscOverlapGhosts(i);
                    return;
                }

                double memberScheduleStartUT = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                    unit.PhaseAnchorUT, unit.SpanStartUT, memberStartUT);
                bool memberHasFall = GhostPlaybackLogic.MemberHasLoopFall(unit, memberEndUT);
                HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: memberHasFall);
                ParsekLog.VerboseRateLimited(
                    "KSCGhost", unitKey + "-self-overlap-" + i.ToString(CultureInfo.InvariantCulture),
                    "Mission self-overlap unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                        + " member #" + i.ToString(CultureInfo.InvariantCulture)
                        + " overlapCadence=" + unit.OverlapCadenceSeconds.ToString("F2", CultureInfo.InvariantCulture)
                        + " span=" + (unit.SpanEndUT - unit.SpanStartUT).ToString("F2", CultureInfo.InvariantCulture)
                        + " memberDur=" + memberDuration.ToString("F2", CultureInfo.InvariantCulture)
                        + " schedStart=" + memberScheduleStartUT.ToString("F2", CultureInfo.InvariantCulture),
                    5.0);

                UpdateOverlapKsc(
                    i, rec, currentUT, unit.OverlapCadenceSeconds, memberDuration,
                    memberStartUT, memberScheduleStartUT, warpRate, suppressGhosts, suppressVisualFx,
                    keepCadence: memberHasFall,
                    // Every copy ends at its own end, as in flight (owner ruling 2026-11-24).
                    ends: new GhostPlaybackLogic.OverlapCopyEnds(
                        memberEndUT,
                        recorded: !memberHasFall
                            && !GhostPlaybackLogic.EndsInPredictedTail(rec, memberEndUT)));
                return;
            }

            // Shared mission clock + THIS member's own-window check, via the pure (xUnit-tested)
            // decision helper. No cross-member selection: the decision keys ONLY on whether the
            // shared spanLoopUT is in THIS member's trimmed render window.
            var decision = GhostPlaybackLogic.DecideUnitMemberRenderAt(
                unit, currentUT, memberStartUT, memberEndUT, out double spanLoopUT, out long unitCycle,
                out bool isInInterCycleTail);

            if (!BreaksUpAtItsEnd(rec))
                GhostPlaybackLogic.HoldAtSeam(unit, i, ref decision, ref spanLoopUT);

            // Cycle-wrap / camera-handoff diagnostics: the first member to run this frame observes
            // the unit-wide transition and logs it once (rate-limited per unit owner).
            LogUnitTransitionKscIfChanged(
                unit, unitKey, committed, spanLoopUT, unitCycle, currentUT, isInInterCycleTail);

            // A predicted fall past the recorded span, in a unit whose cycles are uniform: one copy per
            // launch on the unit's cadence, each to its own impact, the flight engine's
            // UpdateUnitMemberFallSchedule decision and schedule.
            if (decision != GhostPlaybackLogic.UnitMemberRenderDecision.SpanClockUnresolved
                && GhostPlaybackLogic.MemberFallUsesOverlapSchedule(unit, memberEndUT))
            {
                UpdateUnitMemberFallScheduleKsc(
                    i, rec, currentUT, unit, unitKey, memberStartUT, memberEndUT,
                    warpRate, suppressGhosts, suppressVisualFx);
                return;
            }

            // A unit whose cycles are not uniform: the fall plays on through the wait between cycles,
            // and a launch's fall still in the air at the next relaunch is kept as a copy to its own end
            // (the flight engine's UpdateNonUniformFall). With the launch alignment engaged one copy, cut
            // at the next relaunch; at high warp the newest launch's alone, the older ones built again
            // after it; a fall that reaches its impact inside the wait ends there.
            bool keepOverlapCopies = decision != GhostPlaybackLogic.UnitMemberRenderDecision.SpanClockUnresolved
                && GhostPlaybackLogic.MemberHasLoopFall(unit, memberEndUT)
                && UpdateNonUniformFallKsc(
                    i, rec, currentUT, unit, unitKey, unitCycle, memberStartUT, memberEndUT,
                    suppressGhosts, suppressVisualFx, ref decision, ref spanLoopUT);
            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail)
                TryEndSingleFallCopyKsc(
                    i, rec, unit, currentUT, memberEndUT, unitCycle, warpRate, suppressVisualFx);

            // The next launch while the previous copy still flies (an early launch the idle tail cannot
            // hold): its own copy in the overlap list, which the teardowns below must leave alone. A unit
            // with a launch hold keeps no fall copies there (UpdateNonUniformFallKsc), so the list is free.
            if (!keepOverlapCopies)
                keepOverlapCopies = UpdateEarlyLaunchCopyKsc(
                    i, rec, currentUT, unit, memberStartUT, memberEndUT, warpRate,
                    suppressGhosts, suppressVisualFx);

            // Station approach (the ghost docks and disappears until it undocks): the docked pair
            // after the dock, or a timing-only carrier docked early, stays undrawn while the live station
            // exists, the rule the flight engine and the map / Tracking Station read.
            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render
                && GhostPlaybackLogic.StationMayHideMembers(unit, currentUT)
                && GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    unit, i, currentUT, spanLoopUT, GhostPlaybackLogic.SceneStationApproachLiveQuery,
                    out LoopStationApproachPlan hidingApproach))
            {
                GhostPlaybackLogic.LogSceneStationApproachHide(i, hidingApproach, unitCycle, spanLoopUT);
                DestroyUnitMemberKscGhostIfActive(i, rec, keepOverlapCopies);
                return;
            }

            // The clock stands at the very end of this member's window and the next recordings draw its ship.
            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render && unit.TakenOverAtItsEnd(i, spanLoopUT) != null
                && IsKscMemberTakenOver(i, unit, currentUT, spanLoopUT, committed))
                decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;

            // Not in THIS member's window, in the inter-cycle tail-wait, or the span clock could not
            // resolve: tear down THIS member's ghost for the frame, directly.
            if (decision != GhostPlaybackLogic.UnitMemberRenderDecision.Render)
            {
                if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail)
                {
                    ParsekLog.VerboseRateLimited(
                        "KSCGhost", unitKey + "-tail",
                        "Mission-loop unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                            + " in inter-cycle wait at loopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture)
                            + " - all members hidden",
                        5.0);
                }
                else if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.SpanClockUnresolved)
                {
                    // The span clock could not resolve a phase (currentUT before spanStart, or a
                    // degenerate span). Explicit diagnostic so a tracking-station-only "unit not
                    // showing yet" is answerable from the log rather than a silent destroy.
                    ParsekLog.VerboseRateLimited(
                        "KSCGhost", unitKey + "-span-unresolved",
                        "Mission-loop unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                            + " member #" + i.ToString(CultureInfo.InvariantCulture)
                            + " hidden: span clock unresolved at currentUT="
                            + currentUT.ToString("F2", CultureInfo.InvariantCulture)
                            + " (span=" + unit.SpanStartUT.ToString("F2", CultureInfo.InvariantCulture)
                            + ".." + unit.SpanEndUT.ToString("F2", CultureInfo.InvariantCulture) + ")",
                        5.0);
                }
                else
                {
                    ParsekLog.VerboseRateLimited(
                        "KSCGhost", unitKey + "-hide-" + i.ToString(CultureInfo.InvariantCulture),
                        "Mission-loop unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                            + " member #" + i.ToString(CultureInfo.InvariantCulture)
                            + " hidden: loopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture)
                            + " outside its window [" + rec.StartUT.ToString("F2", CultureInfo.InvariantCulture)
                            + "," + rec.EndUT.ToString("F2", CultureInfo.InvariantCulture) + "]",
                        5.0);
                }
                DestroyUnitMemberKscGhostIfActive(i, rec, keepOverlapCopies);
                return;
            }

            // Payload-activation gate (mirrors the engine's Fix 1): the member window uses raw
            // StartUT/EndUT, but the render path positions against the playable payload, which can
            // begin AFTER StartUT when ExplicitStartUT widened the boundary. Hide a member whose
            // spanLoopUT sits below its own payload start rather than render a stale pre-payload pose.
            // Contiguous members (StartUT == activation) are unaffected.
            double memberActivationStartUT = GhostPlaybackEngine.ResolveGhostActivationStartUT(rec);
            if (spanLoopUT < memberActivationStartUT)
            {
                ParsekLog.VerboseRateLimited(
                    "KSCGhost", unitKey + "-pre-activation-" + i.ToString(CultureInfo.InvariantCulture),
                    "Mission-loop unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                        + " member #" + i.ToString(CultureInfo.InvariantCulture)
                        + " hidden: spanLoopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " below member activation UT=" + memberActivationStartUT.ToString("F2", CultureInfo.InvariantCulture),
                    5.0);
                DestroyUnitMemberKscGhostIfActive(i, rec, keepOverlapCopies);
                return;
            }

            // The shared clock never produces overlap cycles (one cycle live), so a unit member carries
            // no overlap ghosts but its own earlier launches' falls (keepOverlapCopies). Clear any stale ones
            // left from a prior standalone overlap-loop life (e.g. the member was just toggled into the
            // unit), mirroring the flight path.
            if (!keepOverlapCopies)
                DestroyAllKscOverlapGhosts(i);

            // The first run's ordinary ghost still in the slot is not this cycle's copy: it ends quietly,
            // as the flight engine's cycle rebuild ends it (no endpoint explosion at the handover).
            HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: false);

            // This member renders: render it at the span loopUT through the normal single-ghost path.
            // inRange=true / inPauseWindow=false drives the in-range render branch, which owns the
            // per-cycle ghost rebuild on loopCycleIndex change (clean per-cycle visual).
            UpdateSingleGhostKsc(i, rec, currentUT, spanLoopUT, unitCycle,
                inRange: true, inPauseWindow: false, warpRate, suppressGhosts, suppressVisualFx);
        }

        /// <summary>
        /// Whether the next cycle's early copy of member <paramref name="i"/> is up at
        /// <paramref name="currentUT"/>, and the cycle and loop time it plays.
        /// </summary>
        internal static bool TryGetEarlyLaunchCopyClock(
            int i, Recording rec, double currentUT, in GhostPlaybackLogic.LoopUnit unit,
            double memberStartUT, double memberEndUT, out double loopUT, out long cycle)
        {
            return GhostPlaybackEngine.DecideUnitMemberBoundarySecondary(
                    unit, currentUT, memberStartUT, memberEndUT,
                    unit.HasDescentTrigger && unit.IsDescentMember(i), out loopUT, out cycle)
                    == GhostPlaybackLogic.BoundaryOverlapSecondaryDecision.Render
                && loopUT >= GhostPlaybackEngine.ResolveGhostActivationStartUT(rec);
        }

        /// <summary>Whether <paramref name="state"/> is the early copy of <paramref name="cycle"/>: any
        /// other ghost in the overlap list makes way for a new one.</summary>
        internal static bool IsEarlyLaunchCopyOf(GhostPlaybackState state, long cycle)
        {
            return state != null && state.isBoundaryOverlapSecondary && state.loopCycleIndex == cycle;
        }

        /// <summary>
        /// The early-launching next copy of a loop unit whose previous copy still flies
        /// (<see cref="GhostPlaybackLogic.SpanLoopFrame.HasSecondary"/>), the flight engine's
        /// <c>UpdateBoundaryOverlapSecondary</c>: the overlap list holds exactly one ghost of the next
        /// cycle, placed at that cycle's own clock, so a ship launched hours before the nominal start
        /// leaves the pad here too instead of appearing already underway at the start. Its place needs no
        /// window data: this scene draws recorded latitude and longitude, which turn with the planet, and
        /// the launch side of a turned window is the recorded flight turned by exactly the angle the
        /// planet turns over the advance. At the cycle boundary the clock hands the copy to the ordinary
        /// slot and this one goes. Returns true while the copy is drawn (the caller must not clear the
        /// list).
        /// </summary>
        bool UpdateEarlyLaunchCopyKsc(
            int i, Recording rec, double currentUT, in GhostPlaybackLogic.LoopUnit unit,
            double memberStartUT, double memberEndUT, float warpRate,
            bool suppressGhosts, bool suppressVisualFx)
        {
            if (!TryGetEarlyLaunchCopyClock(i, rec, currentUT, unit, memberStartUT, memberEndUT, out double loopUT, out long cycle)
                || (suppressGhosts
                    && GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(warpRate, rec, loopUT)))
                return false;

            if (!kscOverlapGhosts.TryGetValue(i, out var overlaps))
            {
                overlaps = new List<GhostPlaybackState>();
                kscOverlapGhosts[i] = overlaps;
            }
            GhostPlaybackState state = overlaps.Count == 1 ? overlaps[0] : null;
            bool justSpawned = !IsEarlyLaunchCopyOf(state, cycle) || state.ghost == null;
            if (justSpawned)
            {
                DestroyAllKscOverlapGhosts(i);
                state = SpawnKscGhost(rec, i);
                if (state == null)
                    return false;
                state.loopCycleIndex = cycle;
                state.isBoundaryOverlapSecondary = true;
                overlaps.Add(state);
                PauseGhostAudioIfMenuOpen(state);
                ParsekLog.Info("KSCGhost",
                    "Early launch copy: #" + i.ToString(CultureInfo.InvariantCulture)
                        + " \"" + (rec.VesselName ?? "?") + "\" cycle="
                        + cycle.ToString(CultureInfo.InvariantCulture)
                        + " loopUT=" + loopUT.ToString("F1", CultureInfo.InvariantCulture)
                        + " UT=" + currentUT.ToString("F1", CultureInfo.InvariantCulture)
                        + " - the next launch leaves while the previous copy still flies");
            }

            bool positioned = InterpolateAndPositionKsc(
                state, rec, ref state.playbackIndex, ref state.kscPlaybackFrameSourceKey, loopUT, i);
            if (!positioned)
                return true;
            if (ShouldApplyRuntimeGhostEvents(pauseMenuOpen, IsGhostInCullRange(state.ghost)))
            {
                JudgeKscWaterDeaths(i, rec, state, loopUT, destroyedEnd: false);
                GhostPlaybackLogic.ApplyPartEvents(i, rec, loopUT, state, allowTransientEffects: !justSpawned);
                GhostPlaybackLogic.ApplyLoopUnitPartMask(currentLoopUnits, loopPartMaskGeneration, i, state);
                GhostPlaybackLogic.ApplyFlagEvents(state, rec, loopUT);
                GhostKerbalAnimator.Apply(state, rec, loopUT, GhostPlaybackLogic.ReplayWouldPlant);
            }
            if (suppressVisualFx)
                GhostPlaybackLogic.StopAllRcsEmissions(state);
            else
                GhostPlaybackLogic.RestoreAllRcsEmissions(state);
            return true;
        }

        /// <summary>
        /// A falling member of a uniform unit that does not overlap itself: a per-recording overlap loop
        /// on the unit's launch cadence (the flight engine's <c>UpdateUnitMemberFallSchedule</c>), so each
        /// launch's copy plays its fall to its own impact and ends there with its explosion while the rest
        /// of the mission keeps its single span-clock copy. The cadence is never raised; copies past the
        /// cap end quietly.
        /// </summary>
        void UpdateUnitMemberFallScheduleKsc(
            int i, Recording rec, double currentUT, GhostPlaybackLogic.LoopUnit unit, string unitKey,
            double memberStartUT, double memberEndUT, float warpRate,
            bool suppressGhosts, bool suppressVisualFx)
        {
            HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: true);
            double cadence = GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit);
            double memberDuration = memberEndUT - memberStartUT;
            double scheduleStartUT = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                unit.PhaseAnchorUT, unit.SpanStartUT, memberStartUT);
            ParsekLog.VerboseRateLimited(
                "KSCGhost", unitKey + "-fall-" + i.ToString(CultureInfo.InvariantCulture),
                "Mission fall unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                    + " member #" + i.ToString(CultureInfo.InvariantCulture)
                    + " launchCadence=" + cadence.ToString("F2", CultureInfo.InvariantCulture)
                    + " span=" + (unit.SpanEndUT - unit.SpanStartUT).ToString("F2", CultureInfo.InvariantCulture)
                    + " memberDur=" + memberDuration.ToString("F2", CultureInfo.InvariantCulture)
                    + " schedStart=" + scheduleStartUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " - one copy per launch, each to its own end",
                5.0);
            UpdateOverlapKsc(
                i, rec, currentUT, cadence, memberDuration, memberStartUT, scheduleStartUT,
                warpRate, suppressGhosts, suppressVisualFx, keepCadence: true,
                ends: new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false));
        }

        /// <summary>
        /// The single fall copy of a unit whose cycles are not uniform, once its fall has reached its
        /// impact inside the wait (<see cref="GhostPlaybackLogic.HasSingleCopyFallEnded"/>): placed at its
        /// own end and given its ending there (the end events, the explosion of a Destroyed ending), as an
        /// overlap copy's expiry does, instead of vanishing. Only high warp ends it quietly
        /// (<see cref="GhostPlaybackLogic.ClassifySingleFallCopyEnd"/>); a copy the distance cull hid
        /// still gets its ending.
        /// </summary>
        void TryEndSingleFallCopyKsc(
            int i, Recording rec, GhostPlaybackLogic.LoopUnit unit, double currentUT, double memberEndUT,
            long unitCycle, float warpRate, bool suppressVisualFx)
        {
            if (!kscGhosts.TryGetValue(i, out var state) || state == null || state.ghost == null
                || state.loopCycleIndex != unitCycle)
                return;
            bool fallEnded = GhostPlaybackLogic.HasSingleCopyFallEnded(
                unit, i, currentUT, memberEndUT, unitCycle, out double overshootSeconds);
            var end = GhostPlaybackLogic.ClassifySingleFallCopyEnd(fallEnded, warpRate);
            if (end == GhostPlaybackLogic.SingleFallCopyEnd.NotEnded)
                return;
            if (end == GhostPlaybackLogic.SingleFallCopyEnd.AtItsEnd)
                EndKscCopyAtItsEnd(
                    i, rec, state, new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false),
                    overshootSeconds, suppressVisualFx, "fall-ended-in-wait");
            ParsekLog.VerboseRateLimited("KSCGhost",
                "fall-ended-wait-" + i.ToString(CultureInfo.InvariantCulture),
                "Fall copy reached its end in the wait: #" + i.ToString(CultureInfo.InvariantCulture)
                    + " \"" + (rec.VesselName ?? "?") + "\" cycle=" + unitCycle.ToString(CultureInfo.InvariantCulture)
                    + " endUT=" + memberEndUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " overshoot=" + overshootSeconds.ToString("F2", CultureInfo.InvariantCulture)
                    + " warp=" + warpRate.ToString("F1", CultureInfo.InvariantCulture) + "x"
                    + (end == GhostPlaybackLogic.SingleFallCopyEnd.QuietlyAtWarp
                        ? " - hidden by warp, ended quietly" : " - ended at its end"));
            DestroyKscGhost(state, i);
            kscGhosts.Remove(i);
            loggedGhostSpawn.Remove(i);
        }

        /// <summary>
        /// Ends a copy at its own end: places it there, plays the end events of an own-end copy and fires
        /// the explosion its ending carries (<see cref="GhostPlaybackLogic.OverlapCopyExplodes"/>). The
        /// caller destroys it. Returns the UT it was placed at.
        /// </summary>
        double EndKscCopyAtItsEnd(
            int recIdx, Recording rec, GhostPlaybackState state, in GhostPlaybackLogic.OverlapCopyEnds ends,
            double overshootSeconds, bool suppressVisualFx, string context)
        {
            double endUT = GhostPlaybackLogic.ResolveOverlapCopyEndUT(ends, rec);
            bool endpointPositioned = PositionGhostAtLoopEndUT(recIdx, rec, state, endUT);
            if (ends.AtOwnEnd && endpointPositioned)
                ApplyKscEndEvents(recIdx, rec, state, endUT, overshootSeconds, suppressVisualFx);
            if (ShouldTriggerKscExplosionAtCurrentPose(state, endpointPositioned, recIdx, rec, context)
                && GhostPlaybackLogic.OverlapCopyExplodes(ends, rec))
            {
                TriggerExplosionIfDestroyed(state, rec, recIdx);
            }
            return endUT;
        }

        /// <summary>
        /// The first run's ordinary KSC ghost (a ghost of no loop cycle,
        /// <see cref="GhostPlaybackEngine.ShouldRetireOrdinaryStateAtUnitHandover"/>) when its unit goes
        /// live. A falling member's (<paramref name="keepFall"/>) whose recording has not ended keeps
        /// falling beside the loop copies, on the real clock, as the copy of
        /// <see cref="GhostPlaybackLogic.FirstRunFallCycleIndex"/> (the flight engine's
        /// <c>TryKeepFirstRunFall</c>), so the loop's first copy never cuts it; any other ends quietly.
        /// Returns true when it was kept.
        /// </summary>
        bool HandOverFirstRunKsc(
            int i, Recording rec, GhostPlaybackLogic.LoopUnit unit, double currentUT, bool keepFall)
        {
            if (!kscGhosts.TryGetValue(i, out var state)
                || !GhostPlaybackEngine.ShouldRetireOrdinaryStateAtUnitHandover(state))
                return false;
            kscGhosts.Remove(i);
            loggedGhostSpawn.Remove(i);
            bool keep = keepFall && state.ghost != null
                && GhostPlaybackEngine.ShouldKeepFirstRunFall(state, currentUT, rec.EndUT);
            ParsekLog.Info("KSCGhost",
                "Loop first-run handover: #" + i.ToString(CultureInfo.InvariantCulture)
                + " \"" + (rec.VesselName ?? "?") + "\" UT="
                + currentUT.ToString("F2", CultureInfo.InvariantCulture)
                + " anchor=" + unit.PhaseAnchorUT.ToString("F2", CultureInfo.InvariantCulture)
                + " endUT=" + rec.EndUT.ToString("F2", CultureInfo.InvariantCulture)
                + (keep
                    ? " - the first run's fall keeps playing beside the loop copies"
                    : " - retiring the first run's ordinary ghost"));
            if (!keep)
            {
                DestroyKscGhost(state, i);
                return false;
            }
            state.loopCycleIndex = GhostPlaybackLogic.FirstRunFallCycleIndex;
            state.fallClockOffsetUT = 0.0; // the real clock
            if (!kscOverlapGhosts.TryGetValue(i, out var overlaps))
            {
                overlaps = new List<GhostPlaybackState>();
                kscOverlapGhosts[i] = overlaps;
            }
            overlaps.Add(state);
            return true;
        }

        /// <summary>
        /// A falling member of a unit whose cycles are not uniform (a relaunch schedule, loiter cuts,
        /// holds, the descent trigger), the flight engine's <c>UpdateNonUniformFall</c>: the slot's
        /// span-clock copy plays on into its fall through the wait between cycles
        /// (<see cref="GhostPlaybackLogic.TryExtendRenderIntoFall"/>), and a copy still falling when the
        /// next cycle takes the slot moves into <c>kscOverlapGhosts</c>, where it plays on the fall clock
        /// to its own end and ends there with its explosion. The first run's fall is kept beside them. A
        /// descent-driven member, an engaged launch alignment, a ship that waits for the others of its flight
        /// (<see cref="GhostPlaybackLogic.StaysAfterTheSpan"/>) and high warp keep the single copy; after high warp
        /// the launches that still fall get theirs again. Returns true while fall copies live in the overlap list (the caller must
        /// not clear it).
        /// </summary>
        bool UpdateNonUniformFallKsc(
            int i, Recording rec, double currentUT, GhostPlaybackLogic.LoopUnit unit, string unitKey,
            long unitCycle, double memberStartUT, double memberEndUT,
            bool suppressGhosts, bool suppressVisualFx,
            ref GhostPlaybackLogic.UnitMemberRenderDecision decision, ref double spanLoopUT)
        {
            if (GhostPlaybackLogic.IsDescentDrivenMember(unit, i))
                return false;
            bool inWait = decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail;
            GhostPlaybackLogic.TryExtendRenderIntoFall(
                unit, i, currentUT, memberStartUT, memberEndUT, unitCycle, ref decision, ref spanLoopUT);
            if (unit.LaunchHoldEngaged || GhostPlaybackLogic.StaysAfterTheSpan(unit, i))
                return false;
            kscGhosts.TryGetValue(i, out var state);
            if (suppressGhosts)
            {
                // High warp hides every fall: the copies go, and so does a slot copy of an older cycle,
                // which would be given its ending after the warp, long after its impact.
                DestroyAllKscOverlapGhosts(i);
                if (state != null && state.loopCycleIndex >= 0 && state.loopCycleIndex < unitCycle)
                {
                    ParsekLog.VerboseRateLimited("KSCGhost",
                        "fall-warp-ended-" + i.ToString(CultureInfo.InvariantCulture),
                        "Ghost #" + i.ToString(CultureInfo.InvariantCulture) + " fall copy cycle="
                            + state.loopCycleIndex.ToString(CultureInfo.InvariantCulture)
                            + " ended quietly under high warp");
                    DestroyKscGhost(state, i);
                    kscGhosts.Remove(i);
                    loggedGhostSpawn.Remove(i);
                }
                return false;
            }

            bool firstRunKept = HandOverFirstRunKsc(i, rec, unit, currentUT, keepFall: true);
            kscGhosts.TryGetValue(i, out state);
            double duration = memberEndUT - memberStartUT;

            // A copy of a schedule the unit no longer flies (an edit moved its fall clock) ends quietly;
            // the slot's copy is read on the fall clock only once its fall began, and stamped before.
            bool slotFalls = state != null
                && GhostPlaybackLogic.NonUniformSlotFalls(state.loopCycleIndex, unitCycle, inWait);
            if (slotFalls && GhostPlaybackEngine.IsStaleFallCopyNow(
                    currentUT, state, unitCycle, true, duration, 0.0, memberStartUT, double.NaN, unit))
            {
                DestroyStaleFallCopyKsc(i, state);
                kscGhosts.Remove(i);
                loggedGhostSpawn.Remove(i);
                state = null;
            }
            else if (!slotFalls && state != null && state.loopCycleIndex == unitCycle
                && GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(unit, unitCycle, out double spanEndLiveUT))
            {
                state.fallClockOffsetUT = spanEndLiveUT - unit.SpanEndUT;
            }
            kscOverlapGhosts.TryGetValue(i, out var overlaps);
            if (overlaps != null)
                for (int k = overlaps.Count - 1; k >= 0; k--)
                    if (overlaps[k] != null && GhostPlaybackEngine.IsStaleFallCopyNow(
                            currentUT, overlaps[k], unitCycle, false, duration, 0.0, memberStartUT,
                            double.NaN, unit))
                    {
                        DestroyStaleFallCopyKsc(i, overlaps[k]);
                        overlaps.RemoveAt(k);
                    }

            if (!firstRunKept && state != null
                && GhostPlaybackLogic.NonUniformSlotJoinsFallCopies(
                    state.loopCycleIndex, unitCycle, inWait, decision))
            {
                // An older cycle's fall, or this cycle's fall past its end: the copies play the one out
                // and expire the other with its ending.
                kscGhosts.Remove(i);
                loggedGhostSpawn.Remove(i);
                if (overlaps == null)
                {
                    overlaps = new List<GhostPlaybackState>();
                    kscOverlapGhosts[i] = overlaps;
                }
                overlaps.Add(state);
                ParsekLog.Verbose("KSCGhost",
                    "Ghost #" + i.ToString(CultureInfo.InvariantCulture) + " \"" + (rec.VesselName ?? "?")
                        + "\" fall of cycle=" + state.loopCycleIndex.ToString(CultureInfo.InvariantCulture)
                        + " kept as a copy at cycle=" + unitCycle.ToString(CultureInfo.InvariantCulture)
                        + " - it falls to its own end");
            }

            var ends = new GhostPlaybackLogic.OverlapCopyEnds(memberEndUT, recorded: false);
            AddMissingOlderCopyKsc(
                i, rec, currentUT, unitCycle, duration, 0.0, memberStartUT, double.NaN, ends, unit);
            kscOverlapGhosts.TryGetValue(i, out overlaps);
            if (overlaps == null || overlaps.Count == 0)
                return false;
            ParsekLog.VerboseRateLimited(
                "KSCGhost", unitKey + "-fall-copies-" + i.ToString(CultureInfo.InvariantCulture),
                "Mission fall copies owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                    + " member #" + i.ToString(CultureInfo.InvariantCulture)
                    + " cycle=" + unitCycle.ToString(CultureInfo.InvariantCulture)
                    + " copies=" + overlaps.Count.ToString(CultureInfo.InvariantCulture)
                    + " (cycles not uniform) - each launch's fall to its own end",
                5.0);
            UpdateKscOverlapCopies(
                i, rec, currentUT, overlaps, duration, 0.0, memberStartUT, double.NaN, suppressVisualFx,
                GhostPlaybackLogic.OldestDrawnFallCycle(unitCycle), ends, unit);
            return overlaps.Count > 0;
        }

        // Called only for a member whose window ends where the clock stands: the lambda allocates.
        private bool IsKscMemberTakenOver(
            int i, GhostPlaybackLogic.LoopUnit unit, double currentUT, double spanLoopUT, IReadOnlyList<Recording> committed)
            => GhostPlaybackLogic.IsTakenOverAtItsEnd(unit, i, currentUT, spanLoopUT, committed, GhostPlaybackLogic.SceneStationApproachLiveQuery,
                IsKscGhostShown(i), isSkipped: s => !ShouldShowInKSC(committed[s]), isDrawn: IsKscGhostShown);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsKscGhostShown(int i)
            => kscGhosts.TryGetValue(i, out GhostPlaybackState state) && state != null && state.ghost != null && state.ghost.activeSelf;

        /// <summary>
        /// Destroys a unit member's primary KSC ghost (and any stale overlap ghosts) when it is the
        /// hidden / pre-activation member for the frame. Direct teardown, NOT the
        /// <see cref="UpdateSingleGhostKsc"/> exit-range path, so a loop cycle never fires the
        /// terminal-spawn (<c>TrySpawnAtRecordingEnd</c>) that path runs on timeline completion.
        /// <paramref name="keepOverlapCopies"/> spares the overlap list while it holds the member's own
        /// earlier launches' falls (<see cref="UpdateNonUniformFallKsc"/>).
        /// </summary>
        void DestroyUnitMemberKscGhostIfActive(int i, Recording rec, bool keepOverlapCopies = false)
        {
            if (kscGhosts.TryGetValue(i, out var state) && state != null)
            {
                ParsekLog.VerboseRateLimited("KSCGhost", "unit-hide-destroy-" + i.ToString(CultureInfo.InvariantCulture),
                    $"Mission-loop unit member #{i} \"{rec.VesselName}\" destroyed (outside its window / tail this frame)", 5.0);
                DestroyKscGhost(state, i);
                kscGhosts.Remove(i);
                loggedGhostSpawn.Remove(i);
            }
            if (!keepOverlapCopies)
                DestroyAllKscOverlapGhosts(i);
        }

        /// <summary>
        /// Logs the unit's cycle wrap and camera-handoff once per transition (rate-limited per unit
        /// owner). Mirrors the engine's <c>LogUnitTransitionIfChanged</c> (KSC has no watch camera,
        /// so no retarget is fired): every member calls it, only the first to see a CHANGE versus the
        /// last recorded state logs. Live member = the in-window member with the highest StartUT;
        /// -1 = nothing live (inter-cycle wait / before span).
        /// </summary>
        void LogUnitTransitionKscIfChanged(
            GhostPlaybackLogic.LoopUnit unit, string unitKey,
            IReadOnlyList<Recording> committed,
            double spanLoopUT, long cycle, double currentUT, bool isInInterCycleTail)
        {
            int liveMemberIdx = -1;
            double liveStartUT = double.NegativeInfinity;
            if (!isInInterCycleTail)
            {
                int[] members = unit.MemberIndices;
                if (members != null)
                {
                    for (int m = 0; m < members.Length; m++)
                    {
                        int idx = members[m];
                        if (idx < 0 || idx >= committed.Count || committed[idx] == null)
                            continue;
                        var member = committed[idx];
                        // Use the TRIMMED member window (interval-level start/end trim), matching the
                        // flight engine's live-member scan, so a start-trimmed member's camera-live
                        // diagnostic reflects the segment actually rendered, not its raw recorded range.
                        double memberStartUT = unit.MemberStartUT(idx, member.StartUT);
                        double memberEndUT = unit.MemberEndUT(idx, member.EndUT);
                        if (GhostPlaybackLogic.IsLoopUTInMemberWindow(
                                spanLoopUT, memberStartUT, memberEndUT)
                            && memberStartUT >= liveStartUT)
                        {
                            liveStartUT = memberStartUT;
                            liveMemberIdx = idx;
                        }
                    }
                }
            }

            if (!lastUnitSelection.TryGetValue(unit.OwnerIndex, out var prev))
            {
                ParsekLog.VerboseRateLimited(
                    "KSCGhost", unitKey + "-first",
                    GhostPlaybackEngine.FormatUnitFirstEvaluation(
                        "Mission-loop", unit.OwnerIndex, liveMemberIdx, spanLoopUT, cycle),
                    5.0);
                lastUnitSelection[unit.OwnerIndex] = (cycle, liveMemberIdx);
                return;
            }
            if (prev.cycle == cycle && prev.liveMemberIdx == liveMemberIdx)
                return;

            if (cycle != prev.cycle)
            {
                ParsekLog.VerboseRateLimited(
                    "KSCGhost", unitKey + "-wrap",
                    "Mission-loop unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                        + " wrapped cycle " + prev.cycle.ToString(CultureInfo.InvariantCulture)
                        + "->" + cycle.ToString(CultureInfo.InvariantCulture)
                        + " at UT=" + currentUT.ToString("F2", CultureInfo.InvariantCulture),
                    5.0);
            }
            else if (liveMemberIdx != prev.liveMemberIdx && liveMemberIdx >= 0 && prev.liveMemberIdx >= 0)
            {
                ParsekLog.VerboseRateLimited(
                    "KSCGhost", unitKey + "-handoff",
                    "Mission-loop unit owner=" + unit.OwnerIndex.ToString(CultureInfo.InvariantCulture)
                        + " camera-live member #" + prev.liveMemberIdx.ToString(CultureInfo.InvariantCulture)
                        + "->#" + liveMemberIdx.ToString(CultureInfo.InvariantCulture)
                        + " at loopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture),
                    5.0);
            }

            lastUnitSelection[unit.OwnerIndex] = (cycle, liveMemberIdx);
        }

        /// <summary>
        /// Multi-ghost overlap path for negative loop intervals.
        /// Multiple ghosts from different cycles visible simultaneously.
        /// Simplified version of ParsekFlight.UpdateOverlapLoopPlayback
        /// (no camera logic, no reentry FX).
        /// </summary>
        void UpdateOverlapKsc(int recIdx, Recording rec,
            double currentUT, double intervalSeconds, double duration,
            double playbackStartUT, double scheduleStartUT,
            float warpRate, bool suppressGhosts, bool suppressVisualFx, bool keepCadence = false,
            GhostPlaybackLogic.OverlapCopyEnds ends = default(GhostPlaybackLogic.OverlapCopyEnds))
        {
            GhostPlaybackState primaryState;
            kscGhosts.TryGetValue(recIdx, out primaryState);
            bool primaryActive = primaryState != null && primaryState.ghost != null;

            if (currentUT < scheduleStartUT)
            {
                if (primaryActive) { DestroyKscGhost(primaryState, recIdx); kscGhosts.Remove(recIdx); }
                // Before a falling member's first loop copy starts, its only copy can be the first run's
                // kept fall (the flight engine's UpdateFirstRunFallBeforeFirstCopy).
                if (!keepCadence || suppressGhosts
                    || !UpdateFirstRunFallBeforeFirstCopyKsc(
                        recIdx, rec, currentUT, duration, playbackStartUT, scheduleStartUT,
                        suppressVisualFx, ends))
                    DestroyAllKscOverlapGhosts(recIdx);
                return;
            }

            // #443: effective cadence doubles the user period until
            // ceil(duration/cadence) <= MaxOverlapGhostsPerRecording, so the
            // per-recording cap is never exceeded and no cycle is silently
            // culled mid-trajectory. A loop unit's fall keeps the launches' own cadence
            // (keepCadence); its copies past the cap end quietly below.
            double effectiveCadence = GhostPlaybackLogic.ResolveOverlapCadence(
                intervalSeconds, duration, keepCadence);
            LogKscCadenceIfChanged(recIdx, rec, intervalSeconds, effectiveCadence, duration);

            double cycleDuration = Math.Max(effectiveCadence, LoopTiming.MinCycleDuration);

            long firstCycle, lastCycle;
            GhostPlaybackLogic.GetActiveCycles(currentUT, scheduleStartUT, scheduleStartUT + duration,
                effectiveCadence, GhostPlayback.MaxOverlapGhostsPerRecording, out firstCycle, out lastCycle);

            // Ensure overlap list exists
            List<GhostPlaybackState> overlaps;
            if (!kscOverlapGhosts.TryGetValue(recIdx, out overlaps))
            {
                overlaps = new List<GhostPlaybackState>();
                kscOverlapGhosts[recIdx] = overlaps;
            }

            // A loop edit renumbers the launches: a copy of the schedule before it ends quietly.
            if (ends.AtOwnEnd && !suppressGhosts)
            {
                if (primaryActive && IsStaleFallCopyKsc(
                        currentUT, primaryState, lastCycle, true, duration, cycleDuration,
                        playbackStartUT, scheduleStartUT))
                {
                    DestroyStaleFallCopyKsc(recIdx, primaryState);
                    kscGhosts.Remove(recIdx);
                    loggedGhostSpawn.Remove(recIdx);
                    primaryState = null;
                    primaryActive = false;
                }
                for (int j = overlaps.Count - 1; j >= 0; j--)
                    if (overlaps[j] != null && IsStaleFallCopyKsc(
                            currentUT, overlaps[j], lastCycle, false, duration, cycleDuration,
                            playbackStartUT, scheduleStartUT))
                    {
                        DestroyStaleFallCopyKsc(recIdx, overlaps[j]);
                        overlaps.RemoveAt(j);
                    }
            }

            // A period longer than the window: the newest copy ends at its own end (the overlap loop below
            // expires it there) and its cycle is not drawn again before the next launch.
            if (ends.AtOwnEnd && GhostPlaybackLogic.HasOverlapCopyEnded(
                    currentUT, lastCycle, scheduleStartUT, cycleDuration, duration))
            {
                if (primaryActive)
                {
                    kscGhosts.Remove(recIdx);
                    loggedGhostSpawn.Remove(recIdx);
                    if (suppressGhosts || primaryState.loopCycleIndex < 0)
                        DestroyKscGhost(primaryState, recIdx);
                    else
                        overlaps.Add(primaryState);
                }
                if (suppressGhosts)
                    DestroyAllKscOverlapGhosts(recIdx);
                else
                    UpdateKscOverlapCopies(
                        recIdx, rec, currentUT, overlaps, duration, cycleDuration,
                        playbackStartUT, scheduleStartUT, suppressVisualFx,
                        keepCadence ? GhostPlaybackLogic.OldestDrawnFallCycle(lastCycle) : long.MinValue, ends);
                return;
            }

            // --- Primary ghost = newest cycle (lastCycle) ---
            // primaryActive already guarantees primaryState != null && ghost != null
            bool primaryCycleChanged = !primaryActive
                || primaryState.loopCycleIndex != lastCycle;
            double primaryLoopUT = GhostPlaybackLogic.ComputeOverlapCyclePlaybackUT(
                currentUT,
                scheduleStartUT,
                playbackStartUT,
                duration,
                cycleDuration,
                lastCycle);

            if (suppressGhosts)
            {
                DestroyAllKscOverlapGhosts(recIdx);

                if (GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(
                        warpRate, rec, primaryLoopUT))
                {
                    if (primaryActive && primaryState.ghost.activeSelf)
                    {
                        primaryState.ghost.SetActive(false);
                        ParsekLog.Verbose("KSCGhost",
                            $"Ghost #{recIdx} hidden: warp {warpRate.ToString("F1", CultureInfo.InvariantCulture)}x > {WarpThresholds.GhostHide}x");
                    }
                    return;
                }

                // Keep the newest stationary primary mesh only during high warp.
            }

            if (primaryCycleChanged)
            {
                if (primaryActive)
                {
                    kscGhosts.Remove(recIdx);
                    if (suppressGhosts)
                    {
                        // Do not accumulate overlap clones while high-warp culling is active.
                        DestroyKscGhost(primaryState, recIdx);
                    }
                    else
                    {
                        // Move old primary to the overlap list so it keeps playing.
                        overlaps.Add(primaryState);
                        ParsekLog.Verbose("KSCGhost",
                            $"Ghost #{recIdx} cycle={primaryState.loopCycleIndex} moved to overlap list");
                    }
                }

                // Spawn new primary for lastCycle
                primaryState = SpawnKscGhost(rec, recIdx);
                if (primaryState == null) return;
                primaryState.loopCycleIndex = lastCycle;
                if (ends.AtOwnEnd)
                {
                    primaryState.fallClockOffsetUT =
                        scheduleStartUT + lastCycle * cycleDuration - playbackStartUT;
                    primaryState.recordedEndCopy = ends.Recorded;
                }
                kscGhosts[recIdx] = primaryState;
                PauseGhostAudioIfMenuOpen(primaryState);
                ParsekLog.Verbose("KSCGhost",
                    $"Ghost #{recIdx} \"{rec.VesselName}\" overlap spawn cycle={lastCycle}");
            }

            // Position and animate primary (SpawnKscGhost above guarantees non-null)
            {
                double loopUT = primaryLoopUT;

                bool primaryPositioned = InterpolateAndPositionKsc(primaryState, rec,
                    ref primaryState.playbackIndex,
                    ref primaryState.kscPlaybackFrameSourceKey,
                    loopUT,
                    recIdx);

                bool canRunPrimaryEvents = primaryPositioned && ShouldApplyRuntimeGhostEvents(pauseMenuOpen, IsGhostInCullRange(primaryState.ghost));
                if (canRunPrimaryEvents)
                {
                    // On the frame this primary is freshly spawned its cursor catches up from index
                    // 0 to loopUT; suppress that catch-up's transient puff (a start-trimmed member
                    // crosses the decouple on its first frame). Older overlap ghosts were primed
                    // when they were the primary, so they play forward with effects on.
                    JudgeKscWaterDeaths(recIdx, rec, primaryState, loopUT, destroyedEnd: false);
                    GhostPlaybackLogic.ApplyPartEvents(recIdx, rec, loopUT, primaryState,
                        allowTransientEffects: !primaryCycleChanged);
                    GhostPlaybackLogic.ApplyLoopUnitPartMask(currentLoopUnits, loopPartMaskGeneration, recIdx, primaryState);
                    GhostPlaybackLogic.ApplyFlagEvents(primaryState, rec, loopUT);
                    GhostKerbalAnimator.Apply(primaryState, rec, loopUT, GhostPlaybackLogic.ReplayWouldPlant);
                }
                if (primaryPositioned)
                {
                    if (suppressVisualFx)
                        GhostPlaybackLogic.StopAllRcsEmissions(primaryState);
                    else
                        GhostPlaybackLogic.RestoreAllRcsEmissions(primaryState);
                }

                bool shouldTriggerExplosion = GhostPlaybackLogic.ShouldTriggerExplosionAtPlaybackUT(rec, loopUT);

                if (ShouldTriggerKscExplosionAtCurrentPose(primaryState, primaryPositioned, recIdx, rec, "overlap-primary")
                    && !primaryState.explosionFired && shouldTriggerExplosion)
                    TriggerExplosionIfDestroyed(primaryState, rec, recIdx);
            }

            if (!suppressGhosts)
                AddMissingOlderCopyKsc(
                    recIdx, rec, currentUT, lastCycle, duration, cycleDuration, playbackStartUT, scheduleStartUT, ends);
            UpdateKscOverlapCopies(
                recIdx, rec, currentUT, overlaps, duration, cycleDuration,
                playbackStartUT, scheduleStartUT, suppressVisualFx,
                keepCadence ? GhostPlaybackLogic.OldestDrawnFallCycle(lastCycle) : long.MinValue, ends);
        }

        /// <summary>
        /// The flight engine's <c>AddMissingOlderCopies</c>: a launch before <paramref name="newestCycle"/> that is
        /// under way and has no ghost (high warp took it, or the scene was entered, the save loaded or the time jumped
        /// while it flew) gets one, up to the copy cap. A ghost is built whole here, so one is built each frame in the
        /// whole scene, the newest launch first. Never called while high warp hides the older copies. No parent row is asked for a
        /// launch that stayed home: this scene draws no debris that rides along.
        /// </summary>
        void AddMissingOlderCopyKsc(
            int recIdx, Recording rec, double currentUT, long newestCycle, double duration, double cycleDuration,
            double playbackStartUT, double scheduleStartUT, in GhostPlaybackLogic.OverlapCopyEnds ends,
            GhostPlaybackLogic.LoopUnit? fallUnit = null)
        {
            if (olderCopyBuiltThisFrame)
                return;
            kscOverlapGhosts.TryGetValue(recIdx, out var overlaps);
            kscGhosts.TryGetValue(recIdx, out var slot);
            long oldest = Math.Max(0L, GhostPlaybackLogic.OldestDrawnFallCycle(newestCycle));
            for (long cycle = newestCycle - 1; cycle >= oldest; cycle--)
            {
                double phase = GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                    currentUT, cycle, scheduleStartUT, cycleDuration, playbackStartUT, fallUnit);
                GhostPlaybackLogic.OlderCopy older = GhostPlaybackLogic.DecideOlderCopy(phase, duration);
                if (older == GhostPlaybackLogic.OlderCopy.Over)
                    return;
                if (older != GhostPlaybackLogic.OlderCopy.UnderWay || HasCopyOfCycle(slot, overlaps, cycle)
                    || GhostPlaybackLogic.LaunchStayedHome(currentLoopUnits, recIdx, -1, cycle, currentUT))
                    continue;
                GhostPlaybackState copy = SpawnKscGhost(rec, recIdx);
                if (copy == null)
                    return;
                olderCopyBuiltThisFrame = true;
                copy.loopCycleIndex = cycle;
                if (ends.AtOwnEnd)
                {
                    copy.fallClockOffsetUT = currentUT - phase - playbackStartUT;
                    copy.recordedEndCopy = ends.Recorded;
                }
                PauseGhostAudioIfMenuOpen(copy);
                if (overlaps == null)
                    kscOverlapGhosts[recIdx] = overlaps = new List<GhostPlaybackState>();
                overlaps.Add(copy);
                ParsekLog.Info("KSCGhost",
                    "Older launch drawn again: #" + recIdx.ToString(CultureInfo.InvariantCulture)
                        + " \"" + (rec.VesselName ?? "?") + "\" cycle=" + cycle.ToString(CultureInfo.InvariantCulture)
                        + " newest=" + newestCycle.ToString(CultureInfo.InvariantCulture)
                        + " UT=" + currentUT.ToString("F2", CultureInfo.InvariantCulture));
                return;
            }
        }

        internal static bool HasCopyOfCycle(GhostPlaybackState slot, List<GhostPlaybackState> overlaps, long cycle)
        {
            if (slot != null && slot.loopCycleIndex == cycle)
                return true;
            if (overlaps != null)
                for (int k = 0; k < overlaps.Count; k++)
                    if (overlaps[k] != null && overlaps[k].loopCycleIndex == cycle)
                        return true;
            return false;
        }

        /// <summary>
        /// Before a falling member's first loop copy starts: drives the first run's kept fall, the only
        /// copy there can be, and ends any other. False when there is none, so the caller clears the
        /// overlap list as before.
        /// </summary>
        bool UpdateFirstRunFallBeforeFirstCopyKsc(
            int recIdx, Recording rec, double currentUT, double duration, double playbackStartUT,
            double scheduleStartUT, bool suppressVisualFx, in GhostPlaybackLogic.OverlapCopyEnds ends)
        {
            if (!kscOverlapGhosts.TryGetValue(recIdx, out var overlaps) || overlaps == null)
                return false;
            for (int k = overlaps.Count - 1; k >= 0; k--)
            {
                var copy = overlaps[k];
                if (copy != null && copy.loopCycleIndex == GhostPlaybackLogic.FirstRunFallCycleIndex)
                    continue;
                if (copy != null)
                    DestroyKscGhost(copy, recIdx);
                overlaps.RemoveAt(k);
            }
            if (overlaps.Count == 0)
                return false;
            UpdateKscOverlapCopies(
                recIdx, rec, currentUT, overlaps, duration, 0.0, playbackStartUT, scheduleStartUT,
                suppressVisualFx, long.MinValue, ends);
            return true;
        }

        void DestroyStaleFallCopyKsc(int recIdx, GhostPlaybackState copy)
        {
            ParsekLog.VerboseRateLimited("KSCGhost",
                "fall-stale-" + recIdx.ToString(CultureInfo.InvariantCulture),
                $"Ghost #{recIdx} {(copy.recordedEndCopy ? "loop" : "fall")} copy cycle={copy.loopCycleIndex} ended quietly: "
                    + "the loop's schedule changed under it");
            DestroyKscGhost(copy, recIdx);
        }

        // Whether one own-end copy is of a schedule the unit no longer flies; stamps the clock of one that
        // is not (the flight engine's rule, GhostPlaybackLogic.IsStaleFallCopy).
        static bool IsStaleFallCopyKsc(
            double currentUT, GhostPlaybackState copy, long newestCycle, bool inSlot, double duration,
            double cycleDuration, double playbackStartUT, double scheduleStartUT)
        {
            if (copy.loopCycleIndex < 0)
                return false;
            double offsetUT = scheduleStartUT + copy.loopCycleIndex * cycleDuration - playbackStartUT;
            if (GhostPlaybackLogic.IsStaleFallCopy(
                    copy.loopCycleIndex, newestCycle, inSlot, copy.fallClockOffsetUT, offsetUT,
                    currentUT - offsetUT - playbackStartUT, duration))
                return true;
            if (double.IsNaN(copy.fallClockOffsetUT))
                copy.fallClockOffsetUT = offsetUT;
            return false;
        }

        /// <summary>The overlap ghosts of <see cref="UpdateOverlapKsc"/> (older cycles, reverse iterate):
        /// expires a copy past its window, ends one past the fall copy cap, positions the rest. Each
        /// copy's clock is the flight engine's (<see cref="GhostPlaybackLogic.OverlapCopyPhaseSeconds"/>):
        /// the uniform launch schedule, the first run's kept fall on the real clock, or, with
        /// <paramref name="fallUnit"/> (a unit whose cycles are not uniform), the fall clock.</summary>
        void UpdateKscOverlapCopies(
            int recIdx, Recording rec, double currentUT, List<GhostPlaybackState> overlaps,
            double duration, double cycleDuration, double playbackStartUT, double scheduleStartUT,
            bool suppressVisualFx, long oldestDrawnCycle, in GhostPlaybackLogic.OverlapCopyEnds ends,
            GhostPlaybackLogic.LoopUnit? fallUnit = null)
        {
            for (int j = overlaps.Count - 1; j >= 0; j--)
            {
                var ovState = overlaps[j];
                if (ovState == null || ovState.ghost == null)
                {
                    overlaps.RemoveAt(j);
                    continue;
                }

                long cycle = ovState.loopCycleIndex;
                if (GhostPlaybackLogic.IsFallCopyPastCap(cycle, oldestDrawnCycle))
                {
                    ParsekLog.VerboseRateLimited("KSCGhost",
                        "fall-copy-cap-" + recIdx.ToString(CultureInfo.InvariantCulture),
                        $"Ghost #{recIdx} fall copy cycle={cycle} ended quietly at the copy cap");
                    DestroyKscGhost(ovState, recIdx);
                    overlaps.RemoveAt(j);
                    continue;
                }
                double phase = GhostPlaybackLogic.OverlapCopyPhaseSeconds(
                    currentUT, cycle, scheduleStartUT, cycleDuration, playbackStartUT, fallUnit);

                if (phase > duration)
                {
                    // Cycle expired: position at the copy's own window end, explode, destroy.
                    double endUT = EndKscCopyAtItsEnd(
                        recIdx, rec, ovState, ends, phase - duration, suppressVisualFx, "overlap-expired");
                    if (ends.AtOwnEnd && ends.Recorded)
                        ParsekLog.VerboseRateLimited("KSCGhost",
                            "loop-copy-ended-" + recIdx.ToString(CultureInfo.InvariantCulture),
                            "Loop copy ended at its own end: #" + recIdx.ToString(CultureInfo.InvariantCulture)
                                + " \"" + (rec.VesselName ?? "?") + "\" cycle="
                                + cycle.ToString(CultureInfo.InvariantCulture)
                                + " loopUT=" + (playbackStartUT + phase).ToString("F2", CultureInfo.InvariantCulture)
                                + " endUT=" + endUT.ToString("F2", CultureInfo.InvariantCulture)
                                + " reason=" + GhostPlaybackLogic.DescribeOverlapCopyEnd(rec, endUT));
                    ParsekLog.Verbose("KSCGhost",
                        $"Ghost #{recIdx} overlap cycle={cycle} expired, destroying");
                    DestroyKscGhost(ovState, recIdx);
                    overlaps.RemoveAt(j);
                    continue;
                }

                if (phase < 0) phase = 0;
                double loopUT = playbackStartUT + phase;

                bool positioned = InterpolateAndPositionKsc(ovState, rec,
                    ref ovState.playbackIndex,
                    ref ovState.kscPlaybackFrameSourceKey,
                    loopUT,
                    recIdx);

                bool canRunOverlapEvents = positioned && ShouldApplyRuntimeGhostEvents(pauseMenuOpen, IsGhostInCullRange(ovState.ghost));
                if (canRunOverlapEvents)
                {
                    JudgeKscWaterDeaths(recIdx, rec, ovState, loopUT, destroyedEnd: false);
                    GhostPlaybackLogic.ApplyPartEvents(recIdx, rec, loopUT, ovState);
                    GhostPlaybackLogic.ApplyLoopUnitPartMask(currentLoopUnits, loopPartMaskGeneration, recIdx, ovState);
                    GhostPlaybackLogic.ApplyFlagEvents(ovState, rec, loopUT);
                    GhostKerbalAnimator.Apply(ovState, rec, loopUT, GhostPlaybackLogic.ReplayWouldPlant);
                }
                if (positioned)
                {
                    if (suppressVisualFx)
                        GhostPlaybackLogic.StopAllRcsEmissions(ovState);
                    else
                        GhostPlaybackLogic.RestoreAllRcsEmissions(ovState);
                }

                if (ShouldTriggerKscExplosionAtCurrentPose(ovState, positioned, recIdx, rec, "overlap-update")
                    && !ovState.explosionFired
                    && GhostPlaybackLogic.TryGetEarlyDestroyedDebrisExplosionUT(rec, out double earlyExplosionUT)
                    && loopUT >= earlyExplosionUT)
                {
                    TriggerExplosionIfDestroyed(ovState, rec, recIdx);
                }
            }
        }

        bool PositionGhostAtLoopEndpoint(int recIdx, Recording rec, GhostPlaybackState state)
        {
            if (state?.ghost == null || rec?.Points == null || rec.Points.Count == 0)
                return false;

            return PositionGhostAtLoopEndUT(
                recIdx, rec, state, GhostPlaybackEngine.ResolveLoopPlaybackEndpointUT(rec));
        }

        bool PositionGhostAtLoopEndUT(int recIdx, Recording rec, GhostPlaybackState state, double endUT)
        {
            if (state?.ghost == null || rec?.Points == null || rec.Points.Count == 0)
                return false;

            return InterpolateAndPositionKsc(
                state,
                rec,
                ref state.playbackIndex,
                ref state.kscPlaybackFrameSourceKey,
                endUT,
                recIdx);
        }

        /// <summary>
        /// The part events and the flag walk up to an own-end copy's end: its last drawn frame stopped a
        /// step short of it and nothing draws the copy again. The gates are the drawn frame's own.
        /// </summary>
        void ApplyKscEndEvents(
            int recIdx, Recording rec, GhostPlaybackState state, double endUT, double overshootSeconds,
            bool suppressVisualFx)
        {
            if (!ShouldApplyRuntimeGhostEvents(pauseMenuOpen, IsGhostInCullRange(state.ghost)))
                return;
            JudgeKscWaterDeaths(recIdx, rec, state, endUT, destroyedEnd: false);
            GhostPlaybackLogic.ApplyPartEvents(recIdx, rec, endUT, state,
                allowTransientEffects: !suppressVisualFx
                    && overshootSeconds <= GhostPlaybackEngine.EndEventEffectsMaxOvershootSeconds);
            GhostPlaybackLogic.ApplyLoopUnitPartMask(currentLoopUnits, loopPartMaskGeneration, recIdx, state);
            GhostPlaybackLogic.ApplyFlagEvents(state, rec, endUT);
            GhostKerbalAnimator.Apply(state, rec, endUT, GhostPlaybackLogic.ReplayWouldPlant);
        }

        /// <summary>
        /// Destroys any already-spawned KSC ghost (primary or overlap) whose committed-index
        /// key no longer maps to a committed recording, i.e. orphaned by a shrink of the
        /// committed list. Runs every frame from <see cref="Update"/> before the empty-list
        /// early-return; the actual GameObject teardown reuses the same
        /// <see cref="DestroyKscGhost"/> / <see cref="DestroyAllKscOverlapGhosts"/> paths the
        /// per-recording loop uses, so engine FX and audio are stopped here too.
        /// </summary>
        void ReapOrphanedKscGhosts(int committedCount)
        {
            // Reconcile every index-keyed collection, not just the ghost dicts: the
            // per-index log-dedup state (lastLoggedKscCadence / lastUnitSelection) is
            // written during ghost updates but is never pruned by the inactive /
            // ineligible / disabled cleanup paths, so an orphaned index can leave a
            // stale tuple even after its ghost is gone.
            if (kscGhosts.Count == 0 && kscOverlapGhosts.Count == 0
                && lastLoggedKscCadence.Count == 0 && lastUnitSelection.Count == 0)
                return;

            // Iterate the concrete Dictionary.KeyCollection (struct enumerator, no
            // boxing) into the reusable scratch list, then mutate the dictionary in a
            // separate pass so we never modify it mid-enumeration.
            orphanGhostScratch.Clear();
            foreach (int key in kscGhosts.Keys)
                if (IsOrphanedGhostIndex(key, committedCount))
                    orphanGhostScratch.Add(key);
            int reapedPrimary = orphanGhostScratch.Count;
            for (int i = 0; i < orphanGhostScratch.Count; i++)
            {
                int idx = orphanGhostScratch[i];
                DestroyKscGhost(kscGhosts[idx], idx);
                kscGhosts.Remove(idx);
                loggedGhostSpawn.Remove(idx);
                loggedReshow.Remove(idx);
            }

            orphanGhostScratch.Clear();
            foreach (int key in kscOverlapGhosts.Keys)
                if (IsOrphanedGhostIndex(key, committedCount))
                    orphanGhostScratch.Add(key);
            int reapedOverlapSets = orphanGhostScratch.Count;
            for (int i = 0; i < orphanGhostScratch.Count; i++)
            {
                int idx = orphanGhostScratch[i];
                DestroyAllKscOverlapGhosts(idx);
                kscOverlapGhosts.Remove(idx);
            }

            // Stale per-index log-dedup tuples (no GameObjects/FX): prune independently
            // of ghost presence so the corner case "ghost already destroyed, then its
            // recording removed" does not leave the entry until the next scene change.
            PruneOrphanedIndexKeys(lastLoggedKscCadence, committedCount);
            PruneOrphanedIndexKeys(lastUnitSelection, committedCount);

            if (reapedPrimary > 0 || reapedOverlapSets > 0)
                ParsekLog.Info("KSCGhost",
                    "Reaped orphaned KSC ghost(s) after committed-list shrink: " +
                    $"primary={reapedPrimary} overlapSets={reapedOverlapSets} committedCount={committedCount}");
        }

        /// <summary>
        /// Removes every index-keyed entry whose key is orphaned for a committed list of
        /// <paramref name="committedCount"/> entries (see <see cref="IsOrphanedGhostIndex"/>).
        /// Allocation-free: scans the concrete <c>Dictionary.KeyCollection</c> into the
        /// reusable scratch buffer, then removes in a separate pass.
        /// </summary>
        private void PruneOrphanedIndexKeys<TValue>(Dictionary<int, TValue> map, int committedCount)
        {
            if (map.Count == 0) return;
            orphanGhostScratch.Clear();
            foreach (int key in map.Keys)
                if (IsOrphanedGhostIndex(key, committedCount))
                    orphanGhostScratch.Add(key);
            for (int i = 0; i < orphanGhostScratch.Count; i++)
                map.Remove(orphanGhostScratch[i]);
        }

        /// <summary>
        /// Destroy all overlap ghosts for a recording.
        /// Called when transitioning from negative to positive interval, or on cleanup.
        /// </summary>
        void DestroyAllKscOverlapGhosts(int recIdx)
        {
            List<GhostPlaybackState> list;
            if (!kscOverlapGhosts.TryGetValue(recIdx, out list)) return;
            if (list.Count > 0)
                ParsekLog.Verbose("KSCGhost",
                    $"Destroying {list.Count} overlap ghost(s) for recording #{recIdx}");
            for (int i = 0; i < list.Count; i++)
                DestroyKscGhost(list[i], recIdx);
            list.Clear();
        }

        /// <summary>
        /// What the Space Center can do with a recording, from its shape alone.
        /// <see cref="Render"/>: a Kerbin trajectory, drawn as a KSC ghost and spawned at
        /// its end through the render branches. <see cref="SpawnOnly"/>: a trajectory that
        /// starts off Kerbin; the Space Center cannot draw it, but its end spawn is decided
        /// exactly as for any other recording (todo KSC-END-SPAWN-SKIPS-OFF-KERBIN; the
        /// Tracking Station and flight have no body rule either). <see cref="Skip"/>: no
        /// usable trajectory (null, fewer than two points), no render and no spawn (#433).
        /// </summary>
        internal enum KscStructuralRoute
        {
            Render,
            SpawnOnly,
            Skip,
        }

        internal const string KscStructuralReasonNullRecording = "null-recording";
        internal const string KscStructuralReasonTooFewPoints = "too-few-points";
        internal const string KscStructuralReasonOffKerbin = "off-kerbin";

        /// <summary>
        /// Pure structural classification for the Space Center (see
        /// <see cref="KscStructuralRoute"/>). <paramref name="reason"/> names the cause for
        /// every route but Render (null there). Does not read PlaybackEnabled, the timeline
        /// (supersede / retirement) or any spawn state: those gates run separately.
        /// </summary>
        internal static KscStructuralRoute ClassifyKscStructuralRoute(Recording rec, out string reason)
        {
            if (rec == null)
            {
                reason = KscStructuralReasonNullRecording;
                return KscStructuralRoute.Skip;
            }
            if (rec.Points == null || rec.Points.Count < 2)
            {
                reason = KscStructuralReasonTooFewPoints;
                return KscStructuralRoute.Skip;
            }
            // The Space Center sits on the home world (Kerbin in stock, another body in a
            // planet pack) and can only place a ghost there.
            if (!HomeWorld.IsHomeBodyName(rec.Points[0].bodyName))
            {
                reason = KscStructuralReasonOffKerbin;
                return KscStructuralRoute.SpawnOnly;
            }
            reason = null;
            return KscStructuralRoute.Render;
        }

        /// <summary>
        /// Draw eligibility: the recording can be rendered as a KSC ghost at all (Kerbin
        /// body, non-trivial trajectory). Does not consider the user-facing PlaybackEnabled
        /// visibility toggle; that lives in <see cref="ShouldShowInKSC"/>.
        /// </summary>
        internal static bool IsKscDrawEligible(Recording rec)
        {
            return ClassifyKscStructuralRoute(rec, out _) == KscStructuralRoute.Render;
        }

        /// <summary>
        /// Which Space Center spawn path a draw-ineligible, spawn-eligible recording takes,
        /// mirroring the render branches it cannot enter: a loop-driven recording (its own
        /// LoopPlayback or a Mission loop-unit member) goes through the loop first-run
        /// spawn, which applies its own gates; any other recording spawns once past its end
        /// unless it is purely historical (BUG-B), the same rule as the #433 detour for a
        /// playback-disabled recording.
        /// </summary>
        internal static KscSpawnOnlyAction DecideKscSpawnOnlyAction(
            bool loopDriven, double currentUT, double endUT, bool historicalNeverReplayed)
        {
            if (loopDriven)
                return KscSpawnOnlyAction.LoopFirstRun;
            if (historicalNeverReplayed)
                return KscSpawnOnlyAction.None;
            return currentUT > endUT
                ? KscSpawnOnlyAction.PastEndSpawn
                : KscSpawnOnlyAction.None;
        }

        internal enum KscSpawnOnlyAction
        {
            None,
            LoopFirstRun,
            PastEndSpawn,
        }

        /// <summary>
        /// What <c>Update</c> does with one active (not superseded or retired) recording
        /// after the structural split: draw it through the render branches, or run only a
        /// spawn call, or nothing.
        /// </summary>
        internal enum KscStructuralDispatch
        {
            Render,
            Skip,
            SpawnOnlyNone,
            SpawnOnlyLoopFirstRun,
            SpawnOnlyPastEnd,
        }

        /// <summary>
        /// Pure per-recording dispatch for <c>Update</c>: the structural route
        /// (<see cref="ClassifyKscStructuralRoute"/>) and, for a recording the Space Center
        /// cannot draw, the spawn call that replaces the render branches
        /// (<see cref="DecideKscSpawnOnlyAction"/>). <paramref name="loopDriven"/> is the
        /// recording's own LoopPlayback or its Mission loop-unit membership.
        /// </summary>
        internal static KscStructuralDispatch DecideKscStructuralDispatch(
            Recording rec,
            bool loopDriven,
            double currentUT,
            bool historicalNeverReplayed,
            out KscStructuralRoute route,
            out string reason)
        {
            route = ClassifyKscStructuralRoute(rec, out reason);
            switch (route)
            {
                case KscStructuralRoute.Render:
                    return KscStructuralDispatch.Render;
                case KscStructuralRoute.SpawnOnly:
                    switch (DecideKscSpawnOnlyAction(loopDriven, currentUT, rec.EndUT, historicalNeverReplayed))
                    {
                        case KscSpawnOnlyAction.LoopFirstRun:
                            return KscStructuralDispatch.SpawnOnlyLoopFirstRun;
                        case KscSpawnOnlyAction.PastEndSpawn:
                            return KscStructuralDispatch.SpawnOnlyPastEnd;
                        default:
                            return KscStructuralDispatch.SpawnOnlyNone;
                    }
                default:
                    return KscStructuralDispatch.Skip;
            }
        }

        /// <summary>
        /// Filter recordings for KSC ghost display. Combines structural eligibility
        /// with the user's visibility toggle.
        /// </summary>
        /// <summary>
        /// The launch-gated real-vessel check the predicted-tail hide reads, cached so the
        /// per-frame pass allocates no delegate.
        /// </summary>
        private static readonly Func<Recording, bool> RealVesselExistsForRecordingDelegate =
            GhostPlaybackLogic.RealVesselExistsForRecording;

        internal static bool ShouldShowInKSC(Recording rec)
        {
            return ShouldShowInKSC(rec, CurrentRecordingSupersedes(), CurrentRecordingRewindRetirements());
        }

        internal static bool ShouldShowInKSC(
            Recording rec,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements = null)
        {
            return !IsTimelineInactiveForKsc(rec, supersedes, retirements, out _)
                && IsKscDrawEligible(rec)
                && rec.GhostVisible;
        }

        private static IReadOnlyList<RecordingSupersedeRelation> CurrentRecordingSupersedes()
        {
            var scenario = ParsekScenario.Instance;
            return object.ReferenceEquals(null, scenario)
                ? null
                : scenario.RecordingSupersedes;
        }

        private static IReadOnlyList<RecordingRewindRetirement> CurrentRecordingRewindRetirements()
        {
            var scenario = ParsekScenario.Instance;
            return object.ReferenceEquals(null, scenario)
                ? null
                : scenario.RecordingRewindRetirements;
        }

        private static bool IsTimelineInactiveForKsc(
            Recording rec,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            IReadOnlyList<RecordingRewindRetirement> retirements,
            out TimelineInactiveReason reason)
        {
            if (EffectiveState.IsSupersededByRelation(rec, supersedes))
            {
                reason = TimelineInactiveReason.SupersededByRelation;
                return true;
            }

            // Cascade overload: parent-anchored debris of a retired recording
            // is hidden alongside the retired parent so the orphan debris does
            // not render at KSC alongside the restored parent's own debris.
            if (EffectiveState.IsRewindRetired(rec, RecordingStore.CommittedRecordings, retirements))
            {
                reason = TimelineInactiveReason.RewindRetired;
                return true;
            }

            reason = TimelineInactiveReason.None;
            return false;
        }

        /// <summary>
        /// Spawn a ghost for KSC playback. Returns null if no snapshot available.
        /// Simplified version of ParsekFlight.SpawnTimelineGhost — no camera pivot,
        /// no reentry FX, no sphere fallback.
        /// </summary>
        GhostPlaybackState SpawnKscGhost(Recording rec, int index)
        {
            // Skip if no snapshot — no sphere fallback in KSC
            var snapshot = GhostVisualBuilder.GetGhostSnapshot(rec);
            if (snapshot == null)
            {
                ParsekLog.VerboseRateLimited("KSCGhost", $"spawn-no-snapshot-{index}",
                    $"Ghost #{index} \"{rec.VesselName}\": no snapshot, skipping");
                return null;
            }

            // A build that made no ghost (every part missing, e.g. a removed part mod) is not tried
            // again every frame: remembered by recording id until the committed list changes or
            // the scene reloads (todo PAT-4). The end-of-flight spawn does not need the ghost.
            if (ShouldSkipKscGhostBuild(kscGhostBuildFailures, rec.RecordingId, RecordingStore.StateVersion))
                return null;

            var buildResult = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(
                rec, $"Parsek_KSC_{index}");

            if (buildResult == null)
            {
                RememberFailedKscGhostBuild(kscGhostBuildFailures, index, rec, RecordingStore.StateVersion);
                return null;
            }

            GameObject ghost = buildResult.root;
            try
            {
                return CompleteKscGhostState(rec, index, snapshot, buildResult, ghost);
            }
            catch (Exception)
            {
                // The built root belongs to no state yet: destroy it here, or every retry leaves one
                // more orphaned ghost in the scene (todo PAT-6).
                DestroyOrphanedKscGhostRoot(ghost, index, rec);
                throw;
            }
        }

        /// <summary>The part of <see cref="SpawnKscGhost"/> after the build: the playback state over
        /// the built root.</summary>
        private GhostPlaybackState CompleteKscGhostState(Recording rec, int index, ConfigNode snapshot,
            GhostBuildResult buildResult, GameObject ghost)
        {
            var state = new GhostPlaybackState
            {
                vesselName = rec.VesselName ?? "Unknown",
                ghost = ghost,
                // cameraPivot intentionally null — RecalculateCameraPivot no-ops
                // reentryFxInfo intentionally null — RebuildReentryMeshes no-ops
                playbackIndex = 0,
                kscPlaybackFrameSourceKey = KscFlatPointFrameSourceKey,
                partEventIndex = 0,
                partTree = GhostVisualBuilder.BuildPartSubtreeMap(snapshot),
                logicalPartIds = GhostVisualBuilder.BuildSnapshotPartIdSet(snapshot),
                deferVisibilityUntilPlaybackSync = true
            };
            state.SetDecoupleSnapshot(snapshot);
            if (ghost != null)
                ghost.SetActive(false);

            GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, buildResult);
            GhostPlaybackLogic.BindNozzleGlows(state, rec);

            GhostPlaybackLogic.InitializeInventoryPlacementVisibility(rec, state);
            GhostPlaybackLogic.RefreshCompoundPartVisibility(state);

            // Initialize flag event index — flags are spawned as real vessels on-demand by ApplyFlagEvents
            GhostPlaybackLogic.InitializeFlagVisibility(rec, state);

            ParsekLog.Verbose("KSCGhost",
                $"Ghost #{index} \"{rec.VesselName}\" spawned" +
                $" (engines={buildResult.engineInfos?.Count ?? 0}" +
                $" rcs={buildResult.rcsInfos?.Count ?? 0}" +
                $" lights={buildResult.lightInfos?.Count ?? 0}" +
                $" deployables={buildResult.deployableInfos?.Count ?? 0}" +
                $" fairings={buildResult.fairingInfos?.Count ?? 0}" +
                $" parachutes={buildResult.parachuteInfos?.Count ?? 0})");

            return state;
        }

        /// <summary>
        /// Position a ghost by interpolating between trajectory points.
        /// Simplified version — no FloatingOrigin GhostPosEntry registration
        /// (positions are recomputed from the active reference frame each frame,
        /// so origin shifts are handled automatically).
        /// Stops positioning when the trajectory leaves Kerbin.
        /// </summary>
        internal bool InterpolateAndPositionKsc(
            GhostPlaybackState state, Recording rec,
            ref int cachedIndex,
            ref int cachedFrameSourceKey,
            double targetUT,
            int recIdx = -1)
        {
            GameObject ghost = state != null ? state.ghost : null;
            KscPoseResolution pose;
            double replayOffsetSeconds = ResolveKscReplayOffsetSeconds(targetUT);
            // [ERS-exempt] reason: same index-keyed contract as the Update walk.
            LoopTurnBack loopTurnBack = recIdx >= 0
                ? GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    recIdx, targetUT - replayOffsetSeconds, targetUT,
                    PlaybackRows.All, currentLoopUnits, kscLoopTurnBackCache,
                    CoastLeadClock.Plain)
                : default(LoopTurnBack);
            if (state != null)
                state.circling = loopTurnBack.Circling;
            if (recIdx >= 0)
                circlingLog.Note(rec?.RecordingId, loopTurnBack.Circling);
            if (!TryInterpolateKscPlaybackPose(
                    rec,
                    ref cachedIndex,
                    ref cachedFrameSourceKey,
                    targetUT,
                    TryLookupKscSurfacePose,
                    TryResolveRecordedKscAnchorFrame,
                    out pose,
                    TryLookupKscBodyState,
                    TryLookupKscTailTurn,
                    replayOffsetSeconds,
                    loopTurnBack))
            {
                if (pose.FailureReason == "relative-anchor-unresolved")
                {
                    bool hideUntilFirstPose = ShouldHideKscRelativeAnchorUnresolvedGhost(state);
                    if (hideUntilFirstPose && ghost != null)
                        ghost.SetActive(false);

                    string key = (rec?.RecordingId ?? "(none)") + "|" + (pose.AnchorRecordingId ?? "(missing)");
                    if (loggedKscRelativeAnchorNotFound.Add(key))
                    {
                        ParsekLog.Warn("KSCGhost",
                            $"RELATIVE KSC playback: anchor recording id={pose.AnchorRecordingId ?? "(missing)"} unresolved; " +
                            (hideUntilFirstPose
                                ? "ghost hidden until first valid anchor pose"
                                : "ghost frozen at last known position"));
                    }
                    return false;
                }

                if (ghost != null)
                    ghost.SetActive(false);
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-pose-unresolved-{rec?.RecordingId}",
                    $"KSC ghost positioning skipped: recording={rec?.DebugName ?? "null"} " +
                    $"branch={pose.Branch ?? "unknown"} " +
                    $"reason={pose.FailureReason ?? "unknown"} targetUT={targetUT:F2}");
                return false;
            }

            if (ghost == null)
                return false;

            ghost.transform.position = pose.WorldPos;
            ghost.transform.rotation = pose.WorldRot;
            if (state != null)
                state.deferVisibilityUntilPlaybackSync = false;
            // A culled ghost is moved while it is off: switched on here it would be off again after
            // the caller's IsGhostInCullRange, a whole hierarchy on and off on every frame.
            if (!ghost.activeSelf && !IsPastKscCullDistance(ghost)) ghost.SetActive(true);
            return true;
        }

        internal static bool ShouldHideKscRelativeAnchorUnresolvedGhost(GhostPlaybackState state)
        {
            return state == null || state.deferVisibilityUntilPlaybackSync;
        }

        internal static bool HasKscValidPose(GhostPlaybackState state)
        {
            return state?.ghost != null && !state.deferVisibilityUntilPlaybackSync;
        }

        private static bool ShouldTriggerKscExplosionAtCurrentPose(
            GhostPlaybackState state,
            bool positioned,
            int recIdx,
            Recording rec,
            string context)
        {
            bool hasValidPose = HasKscValidPose(state);
            if (!ShouldTriggerKscExplosionAtCurrentPoseForTesting(positioned, hasValidPose))
                return false;

            if (!positioned)
            {
                ParsekLog.VerboseRateLimited("KSCGhost", $"ksc-explosion-frozen-pose-{recIdx}-{context}",
                    $"KSC explosion using last valid ghost pose: recording={rec?.DebugName ?? "null"} " +
                    $"context={context}");
            }
            return true;
        }

        internal static bool ShouldTriggerKscExplosionAtCurrentPoseForTesting(
            bool positioned,
            bool hasValidPose)
        {
            return positioned || hasValidPose;
        }

        internal bool TryLookupKscTailTurn(
            string bodyName,
            BodyFixedTurn shift,
            out GhostPlaybackLogic.TailPlanetTurn turn)
        {
            return GhostPlaybackLogic.TryResolveTailPlanetTurn(LookupBody(bodyName), shift, out turn);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ResolveKscReplayOffsetSeconds(double targetUT)
        {
            return Planetarium.fetch != null ? targetUT - Planetarium.GetUniversalTime() : 0.0;
        }

        internal bool TryLookupKscBodyState(
            string bodyName,
            out Vector3d bodyWorldPos,
            out double gravParameter)
        {
            bodyWorldPos = Vector3d.zero;
            gravParameter = 0.0;
            CelestialBody body = LookupBody(bodyName);
            if (body == null)
                return false;
            bodyWorldPos = body.position;
            gravParameter = body.gravParameter;
            return true;
        }

        internal bool TryLookupKscSurfacePose(
            string bodyName,
            double latitude,
            double longitude,
            double altitude,
            out Vector3d worldPos,
            out Quaternion bodyWorldRot)
        {
            worldPos = Vector3d.zero;
            bodyWorldRot = Quaternion.identity;
            CelestialBody body = LookupBody(bodyName);
            if (body == null)
                return false;

            worldPos = body.GetWorldSurfacePosition(latitude, longitude, altitude);
            bodyWorldRot = body.bodyTransform != null
                ? body.bodyTransform.rotation
                : Quaternion.identity;
            return true;
        }

        /// <summary>
        /// Distance from the KSC camera to a ghost, or NaN when there is no camera or ghost.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static double ResolveKscCameraDistance(GameObject ghost)
        {
            if (ghost == null) return double.NaN;
            Camera cam = PlanetariumCamera.Camera;
            if (cam == null) return double.NaN;
            return (ghost.transform.position - cam.transform.position).magnitude;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool IsPastKscCullDistance(GameObject ghost)
        {
            Camera cam = PlanetariumCamera.Camera;
            // Null camera during scene transitions — process all ghosts rather than skip
            return cam != null
                && (ghost.transform.position - cam.transform.position).sqrMagnitude > GhostCullDistanceSq;
        }

        /// <summary>
        /// Check if a ghost is within rendering distance of the KSC camera.
        /// Ghosts beyond 25km are deactivated to skip expensive part event processing.
        /// </summary>
        static bool IsGhostInCullRange(GameObject ghost)
        {
            if (ghost == null) return false;
            if (IsPastKscCullDistance(ghost))
            {
                if (ghost.activeSelf) ghost.SetActive(false);
                return false;
            }
            if (!ghost.activeSelf) ghost.SetActive(true);
            return true;
        }

        /// <summary>
        /// Cached body lookup — avoids per-frame lambda allocation from FlightGlobals.Bodies.Find.
        /// </summary>
        CelestialBody LookupBody(string bodyName)
        {
            if (bodyCache != null)
            {
                CelestialBody cached;
                if (bodyCache.TryGetValue(bodyName, out cached))
                    return cached;
            }
            // Fallback if cache miss (shouldn't happen for Kerbin)
            return FlightGlobals.Bodies?.Find(b => b.name == bodyName);
        }

        /// <summary>
        /// Pure over the committed list: a linked old tip (split rule v4, 5.4) ends at a chain
        /// seam, so the KSC ghost plays no explosion or quiet end there and stays as it is, as a
        /// version 1 to 3 chain middle does.
        /// </summary>
        internal static bool IsLinkedOldTipEnd(Recording rec)
        {
            return RecordingChainQueries.IsLinkedOldTip(rec);
        }

        /// <summary>A ship that broke up explodes at its end here and is not held for its next recording, whose
        /// ghost is built in the frame it starts.</summary>
        private static bool BreaksUpAtItsEnd(Recording rec)
            => rec.TerminalStateValue == TerminalState.Destroyed && !IsLinkedOldTipEnd(rec);

        /// <summary>
        /// Trigger explosion FX if the recording ended with vessel destruction.
        /// Guards against repeat firing via state.explosionFired.
        /// </summary>
        void TriggerExplosionIfDestroyed(GhostPlaybackState state,
            Recording rec, int recIdx)
        {
            if (state == null || state.ghost == null) return;
            if (state.explosionFired) return;
            if (rec.TerminalStateValue != TerminalState.Destroyed) return;
            if (IsLinkedOldTipEnd(rec))
            {
                state.explosionFired = true;
                ParsekLog.VerboseRateLimited("KSCGhost", $"linked-old-tip-end-{recIdx}",
                    $"Ending effects skipped for ghost #{recIdx} \"{rec.VesselName}\": linked old tip " +
                    "(its Destroyed is commit evidence; the chain goes on)");
                return;
            }
            if (GhostPlaybackLogic.IsQuietDestroyedEnd(rec))
            {
                state.explosionFired = true;
                GhostPlaybackLogic.HideAllGhostParts(state);
                ParsekLog.VerboseRateLimited("KSCGhost", $"quiet-end-{recIdx}",
                    $"Quiet end for ghost #{recIdx} \"{rec.VesselName}\": {GhostPlaybackLogic.QuietEndText}");
                return;
            }

            float warpRate = TimeWarp.CurrentRate;
            double viewDistance = ResolveKscCameraDistance(state.ghost);
            if (!GhostPlaybackLogic.ShouldPlayExplosionFx(
                    warpRate, isWatched: false, viewDistanceMeters: viewDistance,
                    maxVisibleMeters: DistanceThresholds.KscGhosts.CullDistanceMeters))
            {
                state.explosionFired = true;
                GhostPlaybackLogic.HideAllGhostParts(state);
                ParsekLog.VerboseRateLimited("KSCGhost", $"explosion-suppress-{recIdx}",
                    $"Explosion skipped for ghost #{recIdx} \"{rec.VesselName}\": out of view at warp > {WarpThresholds.FxSuppress}x " +
                    $"(cameraDist={RenderingZoneManager.FormatDistanceForLog(viewDistance)}); ghost just ends");
                return;
            }

            state.explosionFired = true;

            Vector3 worldPos = state.ghost.transform.position;
            // ComputeGhostLength excludes ParticleSystemRenderer bounds, so this
            // returns the actual vessel mesh size (not inflated by engine plume particles).
            float vesselLength = GhostVisualBuilder.ComputeGhostLength(state.ghost);

            string vesselName = rec.VesselName ?? "Unknown";
            string context = $"KSC ghost #{recIdx} \"{vesselName}\"";

            double power;
            GhostPlaybackLogic.StockExplosionFxResult stockResult =
                GhostPlaybackLogic.StockExplosionFxResult.StockFailedCustomVisualSpawned;

            // Stock's crash, as in flight: one Part.explode per part still on the ghost, merged
            // as FXMonger merges; the length-sized single blast only when no part resolves.
            // Owner ruling 2026-11-28 (SCR-1) with Q2 (a): a part lost in the water draws nothing here.
            JudgeKscWaterDeaths(recIdx, rec, state, double.MaxValue, destroyedEnd: true);
            HashSet<uint> carriedOn = BreakupCarriedParts.OfEnding(rec);
            bool perPartBlasts = GhostPlaybackLogic.TryPlayVesselEndBlasts(state, GhostVisualBuilder.GetGhostSnapshot(rec),
                vesselLength, pauseMenuOpen, context, out bool fxMongerQueued, out double loudestPower,
                out bool onlyWater, carriedOn);
            ParsekLog.Info("KSCGhost", GhostPlaybackLogic.FormatKscEndingLine(recIdx, vesselName, vesselLength, onlyWater,
                allCarriedOn: onlyWater && carriedOn != null && !(state.splashWaterDeathPids?.Count > 0)));
            if (perPartBlasts)
            {
                power = loudestPower;
                if (fxMongerQueued)
                    stockResult = GhostPlaybackLogic.StockExplosionFxResult.StockQueued;
            }
            else if (GhostVisualBuilder.IsFxMongerLive())
            {
                power = Mathf.Clamp01(vesselLength / GhostAudioPresets.VesselLengthPowerDivisor);
                ParsekLog.VerboseRateLimited("ExplosionFx", $"ksc-stock-explode-{recIdx}",
                    $"Stock FXMonger.Explode for {context} " +
                    $"at ({worldPos.x:F1},{worldPos.y:F1},{worldPos.z:F1}) " +
                    $"vesselLength={vesselLength:F1}m power={power.ToString("F2", CultureInfo.InvariantCulture)}",
                    10.0);

                GhostPlaybackLogic.TryTriggerStockExplosionFxOrCustom(
                    worldPos,
                    power,
                    vesselLength,
                    context,
                    recordResult: result => stockResult = result);
            }
            else
            {
                power = Mathf.Clamp01(vesselLength / GhostAudioPresets.VesselLengthPowerDivisor);
                ParsekLog.VerboseRateLimited("ExplosionFx", $"ksc-stock-unavailable-{recIdx}",
                    $"Stock explosion FX unavailable for {context}; spawning a silent copy of the stock explosion and using independent explosion audio",
                    10.0);
                GhostVisualBuilder.SpawnFallbackExplosionFx(worldPos, power, vesselLength);
            }

            if (!onlyWater && ShouldQueueKscExplicitExplosionAudio(pauseMenuOpen, stockResult))
            {
                GhostPlaybackLogic.TryPlayIndependentExplosionOneShot(
                    worldPos,
                    KscExplosionAtmosphereFactor,
                    GhostPlaybackLogic.ResolveAudioPriorityDistance(state),
                    power,
                    context);
            }
            else if (pauseMenuOpen && stockResult == GhostPlaybackLogic.StockExplosionFxResult.StockFailedCustomVisualSpawned)
            {
                ParsekLog.VerboseRateLimited("GhostAudio", $"ksc-explicit-explosion-audio-paused-{recIdx}",
                    $"Explosion one-shot skipped for {context} because the pause menu is open",
                    1.0);
            }

            GhostPlaybackLogic.HideAllGhostParts(state);
        }

        /// <summary>
        /// Runs the spawn half <see cref="DecideKscStructuralDispatch"/> chose for a recording
        /// the Space Center does not draw (todo KSC-END-SPAWN-SKIPS-OFF-KERBIN): the same spawn
        /// calls the render branches make past its end. Every spawn gate
        /// (<c>ShouldSpawnAtKscEnd</c>: chain tip, ghost-chain hold-back, debris, ghost-only,
        /// already spawned, orbital deferral; the per-scene attempt latch) still runs inside
        /// <see cref="TrySpawnAtRecordingEnd"/>.
        /// </summary>
        void RunKscSpawnOnlyDispatch(
            KscStructuralDispatch dispatch, int recIdx, Recording rec, double currentUT,
            bool historicalNeverReplayed, string drawRejectReason)
        {
            switch (dispatch)
            {
                case KscStructuralDispatch.SpawnOnlyLoopFirstRun:
                    TryLoopFirstRunSpawnKsc(recIdx, rec, currentUT, historicalNeverReplayed);
                    break;
                case KscStructuralDispatch.SpawnOnlyPastEnd:
                    // Cheap guard first: past the end this runs every frame, and the
                    // attempt latch already holds the recording after its one attempt.
                    if (rec.RecordingId != null && kscSpawnAttempted.Contains(rec.RecordingId))
                        break;
                    LogKscSpawnOnlyAttemptOnce(
                        rec, recIdx, drawRejectReason, loggedPlaybackDisabledPastEndSpawnAttempts);
                    TrySpawnAtRecordingEnd(recIdx, rec);
                    break;
            }
        }

        /// <summary>
        /// Loop first-run spawn at the Space Center (the flight engine's
        /// <c>TryQueueLoopFirstRunSpawn</c>): when a looping recording's real playhead crosses
        /// its own EndUT, attempt its terminal spawn once through the ordinary
        /// <see cref="TrySpawnAtRecordingEnd"/>, which applies <c>ShouldSpawnAtKscEnd</c>
        /// (VesselSpawned, the chain-tip rule, the #573 rewind block). A looped chain tip
        /// spawns here too: a looped phase keeps the chain's first run real (design 12.7).
        /// The cheap pre-gates here keep the one-shot <c>kscSpawnAttempted</c> latch from
        /// being consumed early: a historical (never replayed) recording, an already
        /// spawned one, and the frames while a rewind's UT correction is still pending
        /// (Planetarium UT is the pre-rewind future value then) never reach it.
        /// </summary>
        void TryLoopFirstRunSpawnKsc(int recIdx, Recording rec, double currentUT, bool historicalNeverReplayed)
        {
            bool attempted = rec.RecordingId != null && kscSpawnAttempted.Contains(rec.RecordingId);
            if (!GhostPlaybackLogic.ShouldAttemptLoopFirstRunSpawn(
                    loopDriven: true,
                    spawnEligible: !historicalNeverReplayed
                        && !rec.VesselSpawned
                        && !RecordingStore.RewindUTAdjustmentPending,
                    currentUT: currentUT,
                    recordingEndUT: rec.EndUT,
                    alreadyAttempted: attempted)
                || VesselSpawner.WaitsForNextAsk(rec)
                || (!attempted && WaitsForDamageAtKsc(recIdx, rec, currentUT)))
                return;

            ParsekLog.Info("KSCSpawn",
                "Loop first-run spawn: #" + recIdx.ToString(CultureInfo.InvariantCulture)
                + " \"" + (rec.VesselName ?? "?") + "\" id=" + (rec.RecordingId ?? "(none)")
                + " UT=" + currentUT.ToString("F2", CultureInfo.InvariantCulture)
                + " endUT=" + rec.EndUT.ToString("F2", CultureInfo.InvariantCulture)
                + " (the first run of a looping recording is real; later cycles stay ghost-only)");
            TrySpawnAtRecordingEnd(recIdx, rec, loopFirstRun: true);
        }

        /// <summary>
        /// Does the end spawn wait for another flight's hit on the ship
        /// (<see cref="GhostPlaybackLogic.TryRejectSpawnBeforeDamage"/>)? Asked before the per-scene
        /// attempt latch, which stays unused until the wait is over.
        /// </summary>
        internal static bool WaitsForDamageAtKsc(int recIdx, Recording rec, double currentUT)
        {
            if (!GhostPlaybackLogic.TryRejectSpawnBeforeDamage(rec, currentUT, out string why))
                return false;
            ParsekLog.VerboseRateLimited("KSCSpawn", "waits-for-damage|" + rec.RecordingId,
                string.Format(CultureInfo.InvariantCulture,
                    "Spawn held for #{0} \"{1}\" id={2} UT={3:F1}: {4}",
                    recIdx, rec.VesselName, rec.RecordingId, currentUT, why));
            return true;
        }

        /// <summary>
        /// The committed ghost chains at the current UT, built once per Update pass on first
        /// use (the same map the Tracking Station's spawn handoff reads).
        /// </summary>
        Dictionary<uint, GhostChain> GetPassGhostChains()
        {
            if (!passGhostChainsBuilt)
            {
                passGhostChains = GhostChainWalker.ComputeAllGhostChains(
                    RecordingStore.CommittedTrees, Planetarium.GetUniversalTime());
                passGhostChainsBuilt = true;
            }
            return passGhostChains;
        }

        /// <summary>
        /// Attempt to spawn a real vessel when a recording's ghost reaches end-of-timeline
        /// at KSC. Uses the same eligibility checks as Flight scene but simplified:
        /// no active chain concept, no deferred spawn queue (no warp concern: a KSC spawn is tried
        /// once, and again only while the ship waits for its taken place).
        /// The spawned vessel will appear in Tracking Station and persist in the save,
        /// but won't be loaded/physical at KSC (no physics range). Bug #99.
        /// </summary>
        void TrySpawnAtRecordingEnd(int recIdx, Recording rec, bool loopFirstRun = false)
        {
            // A loop cycle's exit never spawns; a looping recording spawns only through
            // TryLoopFirstRunSpawnKsc, when the real playhead crosses its EndUT.
            if (rec.LoopPlayback && !loopFirstRun)
            {
                ParsekLog.Verbose("KSCSpawn",
                    $"Spawn skipped for #{recIdx} \"{rec.VesselName}\": looping recording");
                return;
            }

            // Debris the active Re-Fly session suppresses waits for the merge (before the
            // attempt latch, so it is tried once the session ends).
            if (SessionSuppressionState.IsSuppressedDebris(rec))
            {
                ParsekLog.VerboseRateLimited("KSCSpawn", "refly-suppressed-debris|" + rec.RecordingId,
                    $"Spawn held for #{recIdx} \"{rec.VesselName}\": debris in the active Re-Fly session's suppressed subtree");
                return;
            }

            // A ship another flight damages later waits for that hit (before the attempt latch,
            // or the scene would never try again once the hit has come).
            if (rec.SpawnedVesselPersistentId == 0 && !rec.VesselSpawned
                && (rec.RecordingId == null || !kscSpawnAttempted.Contains(rec.RecordingId))
                && WaitsForDamageAtKsc(recIdx, rec, Planetarium.GetUniversalTime()))
                return;

            // No logging — this fires every frame for every past-end recording (O(N*fps)).
            if (!TakeEndSpawnTurn(rec, kscSpawnAttempted))
                return;

            // Use the KSC-specific eligibility check
            var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, GetPassGhostChains());
            if (!needsSpawn && string.Equals(
                    reason, GhostPlaybackLogic.KscSpawnSkipIntermediateGhostChainLink, StringComparison.Ordinal))
            {
                // Once per recording per scene (the attempt latch above).
                ParsekLog.Info("KSCSpawn",
                    $"Spawn held back for #{recIdx} \"{rec.VesselName}\" id={rec.RecordingId}: " +
                    "intermediate ghost chain link (a later committed flight continues this vessel; " +
                    "its chain tip spawns instead)");
                return;
            }
            if (!needsSpawn)
            {
                // Verbose, not Info (todo entry 160: ~54 lines per session). This is the ORDINARY outcome - one
                // line for every past-end recording the KSC scene walks - so it is diagnostic detail, not an
                // event. The spawn-needed paths below stay Info; those are the ones that change the world.
                ParsekLog.Verbose("KSCSpawn",
                    $"Spawn not needed for #{recIdx} \"{rec.VesselName}\": {reason}");
                return;
            }

            if (!string.IsNullOrEmpty(rec.ChainId) && RecordingChainQueries.IsChainLooping(rec.ChainId))
                GhostPlaybackLogic.LogChainLoopFirstRunSpawn(
                    "KSCSpawn", "SPACECENTER", recIdx, rec, Planetarium.GetUniversalTime(), true);

            RunKscEndSpawn(rec, recIdx);
            GiveTurnBackWhileItWaits(rec, kscSpawnAttempted);
        }

        /// <summary>
        /// May the end spawn of <paramref name="rec"/> run now? Once per recording and scene
        /// (<paramref name="attempted"/>), and a ship whose place is taken more than once, but not every
        /// frame (<see cref="SpawnPlaceWait"/>).
        /// </summary>
        internal static bool TakeEndSpawnTurn(Recording rec, HashSet<string> attempted)
            => !VesselSpawner.WaitsForNextAsk(rec) && (rec.RecordingId == null || attempted.Add(rec.RecordingId));

        /// <summary>After the spawn ran: a ship that waits for its place has not had its one turn.</summary>
        internal static void GiveTurnBackWhileItWaits(Recording rec, HashSet<string> attempted)
        {
            if (VesselSpawner.WaitsForItsPlace(rec) && rec.RecordingId != null)
                attempted.Remove(rec.RecordingId);
        }

        /// <summary>Test seam replacing the Space Center end-spawn body (rec, recIdx, replacement in progress or null).</summary>
        internal static Action<Recording, int, StaleVesselReplacement> KscEndSpawnBodyOverrideForTesting;

        /// <summary>
        /// The Space Center end spawn with the Ghost Chain Rule around it: a live vessel with a
        /// chain's claimed pid after a rewind to before the chain's tip is the claimed vessel in
        /// its pre-claim form, so it is replaced by the tip (spawned with its identity preserved),
        /// never adopted or left beside it, once the tip has a free place. The finally completes the replacement on every exit
        /// (a spawn, an early return, an exception): a tip that spawned no vessel puts the removed
        /// vessel back.
        /// </summary>
        internal static void RunKscEndSpawn(Recording rec, int recIdx)
        {
            StaleVesselReplacement staleReplacement = null;
            try
            {
                if (VesselSpawner.TryHoldEndSpawnForMissingParts(rec, recIdx, "SPACECENTER"))
                    return;
                staleReplacement = ChainTipStaleVessel.TryReplaceStaleSourceBeforeSpawn(
                    rec, "SPACECENTER", recIdx, askPlace: () =>
                    {
                        if (KscEndSpawnBodyOverrideForTesting != null) ChainTipStaleVessel.StopAtFreePlace(rec);
                        else SpawnAtKscEnd(rec, recIdx, replacedStaleVessel: true);
                    });
                if (staleReplacement != null && staleReplacement.TipDoesNotCome)
                    return;
                if (KscEndSpawnBodyOverrideForTesting != null)
                    KscEndSpawnBodyOverrideForTesting(rec, recIdx, staleReplacement);
                else
                    SpawnAtKscEnd(rec, recIdx, staleReplacement != null);
            }
            catch (Exception ex)
            {
                ParsekLog.Error("KSCSpawn",
                    $"Spawn exception for #{recIdx} \"{rec.VesselName}\": {ex}");
            }
            finally
            {
                ChainTipStaleVessel.CompleteReplacement(rec, staleReplacement);
            }
        }

        /// <summary>
        /// Who sits in a ship the Space Center brings back: the kerbals who flew it, by the rule
        /// every end-of-recording spawn shares
        /// (<see cref="VesselSpawner.SeatRecordedCrew(ConfigNode, string, string)"/>).
        /// </summary>
        internal static void SeatRecordedCrew(ConfigNode spawnSnapshot, Recording rec, int recIdx)
        {
            VesselSpawner.SeatRecordedCrew(spawnSnapshot, "KSCSpawn", $"#{recIdx} \"{rec.VesselName}\"");
        }

        private static void SpawnAtKscEnd(Recording rec, int recIdx, bool replacedStaleVessel)
        {
            if (!replacedStaleVessel
                && VesselSpawner.TryAdoptExistingSourceVesselForSpawn(
                    rec,
                    "KSCSpawn",
                    $"Spawn not needed for #{recIdx} \"{rec.VesselName}\""))
                return;

            // Operator ruling 2026-09-23: a flight that ended parked in the KSC
            // exclusion zone is retired, never spawned (the Space Center used to spawn
            // it with no exclusion check at all). After adoption, before any spawn
            // route; the snapshot is re-hydrated first so the decision reads the same
            // position the spawn would use (no-op when already loaded).
            RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec);
            if (VesselSpawner.TryRetireEndedFlightAtKsc(rec, recIdx))
                return;

            // At KSC, FlightGlobals.Vessels may be empty/null but
            // HighLogic.CurrentGame.flightState.protoVessels is always available.
            // RespawnVessel uses protoVessels directly - works in any scene.
            ParsekLog.Info("KSCSpawn",
                $"Attempting spawn for #{recIdx} \"{rec.VesselName}\" (id={rec.RecordingId})");

            // The in-memory snapshot is a transient cache that may have been
            // dropped in-session; re-hydrate from the durable _vessel.craft
            // sidecar before consuming it. No-op when already loaded.
            if (!RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec)
                || rec.VesselSnapshot == null)
            {
                ParsekLog.Warn("KSCSpawn",
                    $"Spawn FAILED for #{recIdx} \"{rec.VesselName}\": vessel snapshot " +
                    "unavailable (in-memory copy dropped and sidecar could not be re-hydrated)");
                return;
            }

            // Keep a private working snapshot for the entire KSC spawn flow so route
            // selection, fallback repairs, and aborts never mutate the stored recording.
            ConfigNode spawnSnapshot = rec.VesselSnapshot.CreateCopy();
            ChainTipRouteCargo.ApplyToSpawnCopy(
                spawnSnapshot, rec, $"KSC spawn #{recIdx} ({rec.VesselName})");
            ShipDamage.ApplyToSpawnCopy(
                spawnSnapshot, rec, Planetarium.GetUniversalTime(), $"KSC spawn #{recIdx} ({rec.VesselName})");

            SeatRecordedCrew(spawnSnapshot, rec, recIdx);

            // Correct unsafe snapshot situation before spawning (#169).
            // Same guard as SpawnOrRecoverIfTooClose - prevents on-rails pressure destruction.
            VesselSnapshotOps.CorrectUnsafeSnapshotSituation(spawnSnapshot, rec.TerminalStateValue);
            HashSet<string> excludeCrew = VesselSpawner.BuildExcludeCrewSet(rec);
            bool isEva = !string.IsNullOrEmpty(rec.EvaCrewName);
            bool isBreakupContinuous = rec.ChildBranchPointId != null && rec.TerminalStateValue.HasValue;
            bool routeThroughSpawnAtPosition = VesselSpawner.ShouldRouteThroughSpawnAtPosition(rec);
            bool useRecordedTerminalOrbit = VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec);
            double spawnUT = Planetarium.GetUniversalTime();
            TrajectoryPoint? lastPt = rec.Points != null && rec.Points.Count > 0
                ? (TrajectoryPoint?)rec.Points[rec.Points.Count - 1]
                : null;
            CelestialBody body = VesselSpawner.ResolveSpawnRotationBody(rec, lastPt);
            double spawnLat = 0.0;
            double spawnLon = 0.0;
            double spawnAlt = 0.0;
            Vector3d spawnVelocity = Vector3d.zero;
            Orbit orbitalSpawnOrbit = null;
            bool haveResolvedSpawnState = false;
            bool placeAsked = false;
            Quaternion? groundTurn = null;

            if (lastPt.HasValue)
            {
                VesselSpawner.ResolveSpawnPosition(
                    rec,
                    recIdx,
                    lastPt.Value,
                    out spawnLat,
                    out spawnLon,
                    out spawnAlt);
                haveResolvedSpawnState = true;

                if (useRecordedTerminalOrbit
                    && body != null
                    && VesselSpawner.TryResolveRecordedTerminalOrbitSpawnState(
                        rec,
                        body,
                        spawnUT,
                        out double orbitLat,
                        out double orbitLon,
                        out double orbitAlt,
                        out Vector3d orbitalSpawnVelocity,
                        out Orbit resolvedOrbit))
                {
                    spawnLat = orbitLat;
                    spawnLon = orbitLon;
                    spawnAlt = orbitAlt;
                    spawnVelocity = orbitalSpawnVelocity;
                    orbitalSpawnOrbit = resolvedOrbit;
                }
                else
                {
                    spawnVelocity = VesselSpawner.ResolveNoOverrideSpawnVelocity(
                        rec,
                        lastPt,
                        new Vector3d(
                            lastPt.Value.velocity.x,
                            lastPt.Value.velocity.y,
                            lastPt.Value.velocity.z),
                        body,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        orbitOverride: null,
                        site: "ksc-spawn-at-position",
                        logContext: rec.VesselName);
                }

                // De-overlap landed deliveries (#duplicate-stack): multiple committed
                // leaf recordings of the SAME craft delivered to the SAME ground base
                // resolve to (lat,lon) within a few metres of each other. At KSC nothing
                // is loaded, so CheckOverlapAgainstLoadedVessels finds no blockers and they
                // stack on top of each other, then explode when the player loads them into
                // physics. Nudge the new spawn clear of existing same-body landed protos
                // BEFORE the snapshot apply so both the SpawnAtPosition and the fallback
                // RespawnVessel paths use the corrected position. A standing kerbal is checked
                // too, his own ship exempt. Skipped for recorded-terminal-orbit spawns.
                if (body != null
                    && VesselSpawner.ShouldDeOverlapEndOfRecordingSpawn(
                        useRecordedTerminalOrbit, rec.TerminalStateValue))
                {
                    // excludePid=0: at this point the recording is NOT yet materialized
                    // (ShouldSpawnAtKscEnd already rejected already-spawned recordings),
                    // and VesselPersistentId is the craft-baked pid shared by every
                    // delivery of this craft - excluding it would wrongly drop sibling
                    // deliveries we must de-overlap against. Nudge clear of ALL existing
                    // same-body landed vessels except vessels of other members of THIS
                    // committed tree that stood beside this one in the recording (a
                    // placed-part cluster): those positions are the recorded layout. An
                    // EVA kerbal or placed part is also not pushed off its spot by a vessel
                    // of an earlier committed tree (the capsule it came from) that already
                    // stood there when it was recorded and has not moved since, and a ship
                    // stays on the ship it stood on unless another one is in the way.
                    SurfaceSpawnPlace place = VesselSpawner.ResolveSurfaceSpawnPlace(
                        rec, recIdx, body, spawnSnapshot, spawnLat, spawnLon, spawnAlt,
                        includeLoadedVessels: true, site: "ksc-de-overlap", existingCount: out int existingLanded);
                    SpawnCollisionDetector.DeOverlapResult deOverlap = place.Spot;
                    placeAsked = true;
                    if (deOverlap.Exhausted)
                    {
                        VesselSpawner.WaitForItsPlace(rec, recIdx, "ships around it", "no clear spot beside its place");
                        return;
                    }
                    if (deOverlap.Nudged)
                    {
                        // The ground at the new spot is higher or lower: a Landed ship moves
                        // with it, a Splashed one keeps its depth, never into the sea floor.
                        ParsekLog.Info("KSCSpawn",
                            $"De-overlap for #{recIdx} \"{rec.VesselName}\": " +
                            $"nudged {deOverlap.NudgeMeters.ToString("F1", CultureInfo.InvariantCulture)}m " +
                            $"(existing landed={existingLanded}, " +
                            $"nearest now={deOverlap.NearestBlockerMeters.ToString("F1", CultureInfo.InvariantCulture)}m, " +
                            $"min={SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters.ToString("F0", CultureInfo.InvariantCulture)}m" +
                            (deOverlap.NudgedForSize ? ", ships' size" : "") +
                            ") " +
                            $"lat {spawnLat.ToString("F6", CultureInfo.InvariantCulture)}->{deOverlap.Latitude.ToString("F6", CultureInfo.InvariantCulture)} " +
                            $"lon {spawnLon.ToString("F6", CultureInfo.InvariantCulture)}->{deOverlap.Longitude.ToString("F6", CultureInfo.InvariantCulture)} " +
                            $"alt {spawnAlt.ToString("F1", CultureInfo.InvariantCulture)}->{place.Altitude.ToString("F1", CultureInfo.InvariantCulture)}");
                        spawnLat = deOverlap.Latitude;
                        spawnLon = deOverlap.Longitude;
                        spawnAlt = place.Altitude;
                        groundTurn = place.GroundTurn;
                    }
                    else
                    {
                        ParsekLog.Verbose("KSCSpawn",
                            $"De-overlap for #{recIdx} \"{rec.VesselName}\": clear " +
                            $"(existing landed={existingLanded}, {VesselSpawner.FormatClearDistance(deOverlap)})");
                    }
                }
                else if (body != null)
                {
                    if (!VesselSpawner.TakePlaceOffTheGround(rec, recIdx, body, spawnSnapshot, spawnUT, "ksc-spawn",
                            ref orbitalSpawnOrbit, ref spawnVelocity, ref spawnLat, ref spawnLon, ref spawnAlt))
                        return;
                    placeAsked = true;
                }

                if (isEva)
                {
                    VesselSpawner.ApplyResolvedSpawnStateToSnapshot(
                        spawnSnapshot,
                        rec,
                        lastPt,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        recIdx,
                        rec.VesselName,
                        allowPreferredRotation: !useRecordedTerminalOrbit);
                }
                else if (isBreakupContinuous)
                {
                    VesselSpawner.ApplyResolvedSpawnStateToSnapshot(
                        spawnSnapshot,
                        rec,
                        lastPt,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        recIdx,
                        rec.VesselName,
                        allowPreferredRotation: !useRecordedTerminalOrbit,
                        stripEvaLadder: false,
                        groundTurn: groundTurn);
                }
                else if (VesselSpawner.IsSurfaceTerminal(rec.TerminalStateValue))
                {
                    VesselSpawner.ApplyResolvedSpawnStateToSnapshot(
                        spawnSnapshot,
                        rec,
                        lastPt,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        recIdx,
                        rec.VesselName,
                        stripEvaLadder: false,
                        groundTurn: groundTurn);
                }
            }

            if (placeAsked && ChainTipStaleVessel.StopAtFreePlace(rec))
                return;

            // An EVA kerbal who died in an uninstall gap stays dead (owner ruling 8).
            if (isEva && VesselSpawner.TryAbandonEvaSpawnForGapDeadKerbal(rec, "KSC eva #" + recIdx))
                return;

            if (!isEva
                && VesselSpawner.ShouldBlockSpawnForDeadCrewInSnapshot(
                    spawnSnapshot,
                    out List<string> snapshotCrew))
            {
                rec.VesselSpawned = true;
                rec.SpawnAbandoned = true;
                var classified = VesselSpawner.ClassifySnapshotCrew(snapshotCrew);
                ParsekLog.Warn("KSCSpawn",
                    $"Spawn ABANDONED for #{recIdx} \"{rec.VesselName}\": no spawnable crew — " +
                    VesselSpawner.FormatSpawnableClassificationSummary(classified));
                return;
            }

            uint spawnedPid = 0;
            if (routeThroughSpawnAtPosition && haveResolvedSpawnState)
            {
                if (body != null)
                {
                    Quaternion? surfaceRelativeRotationArg = null;
                    if (!useRecordedTerminalOrbit
                        && (isEva || isBreakupContinuous)
                        && VesselSpawner.TryGetPreferredSpawnRotationFrame(
                            rec,
                            lastPt,
                            out _,
                            out Quaternion preferredSurfaceRelativeRotation,
                            out _))
                    {
                        surfaceRelativeRotationArg = VesselSpawner.TurnWithGround(
                            groundTurn, preferredSurfaceRelativeRotation);
                    }

                    spawnedPid = VesselSpawner.SpawnAtPosition(
                        spawnSnapshot,
                        body,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        spawnVelocity,
                        spawnUT,
                        excludeCrew,
                        preserveIdentity: replacedStaleVessel,
                        terminalState: rec.TerminalStateValue,
                        surfaceRelativeRotation: surfaceRelativeRotationArg,
                        orbitOverride: orbitalSpawnOrbit,
                        nameSource: rec);
                    if (spawnedPid == 0 && rec.VesselSpawned && rec.SpawnAbandoned)
                        return; // refused for good (an EVA with no kerbal left)
                    if (spawnedPid == 0)
                    {
                        ParsekLog.Warn("KSCSpawn",
                            $"SpawnAtPosition returned 0 for #{recIdx} \"{rec.VesselName}\" — " +
                            "falling back to validated snapshot respawn");
                    }
                }
                else
                {
                    ParsekLog.Warn("KSCSpawn",
                        $"Spawn #{recIdx} \"{rec.VesselName}\": route-through spawn requested " +
                        "but body resolution failed — falling back to validated snapshot respawn");
                }
            }

            if (spawnedPid == 0)
            {
                ConfigNode validatedSpawnSnapshot = VesselSpawner.BuildValidatedRespawnSnapshot(
                    spawnSnapshot,
                    rec,
                    spawnUT,
                    $"KSC spawn #{recIdx} ({rec.VesselName})",
                    out string materializationRejectionReason);
                if (validatedSpawnSnapshot == null)
                {
                    if (!string.IsNullOrEmpty(materializationRejectionReason))
                    {
                        VesselSpawner.AbandonSpawnForInvalidMaterialization(
                            rec,
                            $"KSC spawn #{recIdx} ({rec.VesselName})",
                            materializationRejectionReason);
                        return;
                    }

                    ParsekLog.Warn("KSCSpawn",
                        $"Spawn FAILED for #{recIdx} \"{rec.VesselName}\" — spawn snapshot validation failed");
                    return;
                }

                // The snapshot carries the place asked for above, except an orbital end's own orbit.
                if ((!placeAsked || orbitalSpawnOrbit != null)
                    && !VesselSpawner.TakeCopyPlace(rec, recIdx, ref validatedSpawnSnapshot, "ksc-snapshot-place"))
                    return;
                if (ChainTipStaleVessel.StopAtFreePlace(rec))
                    return;
                spawnSnapshot = validatedSpawnSnapshot;
                spawnedPid = VesselSpawner.RespawnVessel(
                    validatedSpawnSnapshot, excludeCrew, preserveIdentity: replacedStaleVessel,
                    nameSource: rec);
            }

            if (spawnedPid != 0)
            {
                rec.VesselSpawned = true;
                rec.SpawnedVesselPersistentId = spawnedPid;

                // Log spawn position for post-spawn diagnosis (#BugB)
                string latStr = spawnSnapshot.GetValue("lat") ?? "?";
                string lonStr = spawnSnapshot.GetValue("lon") ?? "?";
                string altStr = spawnSnapshot.GetValue("alt") ?? "?";
                string sitStr = spawnSnapshot.GetValue("sit") ?? "?";
                ParsekLog.Info("KSCSpawn",
                    $"Vessel spawned for #{recIdx} \"{rec.VesselName}\" " +
                    $"pid={spawnedPid} sit={sitStr} lat={latStr} lon={lonStr} alt={altStr}" +
                    (isEva ? $" eva={rec.EvaCrewName}" : "") +
                    " — will appear in Tracking Station");
            }
            else if (!(rec.VesselSpawned && rec.SpawnAbandoned))
            {
                ParsekLog.Warn("KSCSpawn",
                    $"Spawn FAILED for #{recIdx} \"{rec.VesselName}\" — spawn path returned 0");
            }
        }

        /// <summary>
        /// Clean up a KSC ghost — stop FX, destroy canopies and GameObject.
        /// </summary>
        void DestroyKscGhost(GhostPlaybackState state, int index)
        {
            if (state == null) return;

            // Detach active particle systems so smoke trails linger (#107)
            if (state.engineInfos != null)
                foreach (var info in state.engineInfos.Values)
                    GhostPlaybackLogic.DetachAndLingerParticleSystems(info.particleSystems, info.kspEmitters);
            if (state.rcsInfos != null)
                foreach (var info in state.rcsInfos.Values)
                    GhostPlaybackLogic.DetachAndLingerParticleSystems(info.particleSystems, info.kspEmitters);

            GhostPlaybackLogic.DestroyAllFakeCanopies(state);
            if (state.ghost != null)
                Destroy(state.ghost);

            ParsekLog.VerboseRateLimited("KSCGhost", "ghost-destroyed",
                $"Ghost #{index} destroyed", 2.0);
        }

        #endregion

        /// <summary>
        /// The committed recording at <paramref name="index"/> is about to leave the list
        /// (list still unshifted): tear down its KSC ghost and overlap set so the slot is
        /// empty before the shift.
        /// </summary>
        private void OnCommittedRecordingRemoving(int index, Recording removed)
        {
            if (kscGhosts.TryGetValue(index, out var state))
            {
                ParsekLog.Verbose("KSCGhost",
                    $"Committed recording #{index} ('{removed?.VesselName}') removing - destroying its KSC ghost");
                DestroyKscGhost(state, index);
                kscGhosts.Remove(index);
            }
            if (kscOverlapGhosts.ContainsKey(index))
            {
                DestroyAllKscOverlapGhosts(index);
                kscOverlapGhosts.Remove(index);
            }
        }

        private void OnCommittedRecordingRemoved(int index, Recording removed, Recording absorbedInto)
        {
            ShiftKscIndexKeyedState(index, insert: false);
        }

        private void OnCommittedRecordingInserted(int index)
        {
            ShiftKscIndexKeyedState(index, insert: true);
        }

        private void ShiftKscIndexKeyedState(int pivot, bool insert)
        {
            int before = kscGhosts.Count + kscOverlapGhosts.Count;
            ShiftKscIndexKeyedState(
                pivot, insert,
                kscGhosts, kscOverlapGhosts, loggedGhostSpawn, loggedReshow,
                lastLoggedKscCadence, autoLoopLaunchSchedules, lastUnitSelection);
            if (before > 0)
                ParsekLog.Verbose("KSCGhost",
                    $"KSC ghost state reindexed after committed {(insert ? "insert" : "removal")} at #{pivot}: " +
                    $"primary={kscGhosts.Count} overlapSets={kscOverlapGhosts.Count}");
        }

        /// <summary>
        /// Pure: shifts every KSC index-keyed collection for a committed-list removal
        /// (<paramref name="insert"/> false: the pivot key is dropped, keys above move down)
        /// or insert (keys at or above the pivot move up). One list of collections so the
        /// two directions cannot drift apart.
        /// </summary>
        internal static void ShiftKscIndexKeyedState(
            int pivot, bool insert,
            Dictionary<int, GhostPlaybackState> primaryGhosts,
            Dictionary<int, List<GhostPlaybackState>> overlapGhosts,
            HashSet<int> loggedSpawn,
            HashSet<int> loggedReshowSet,
            Dictionary<int, (double userPeriod, double effectiveCadence, double duration)> loggedCadence,
            Dictionary<int, GhostPlaybackLogic.AutoLoopLaunchSchedule> launchSchedules,
            Dictionary<int, (long cycle, int liveMemberIdx)> unitSelection)
        {
            // Launch schedules and the unit-selection log are rebuilt from the list on the
            // next frame; clearing beats shifting a schedule that may reference other slots.
            launchSchedules.Clear();
            unitSelection.Clear();
            if (insert)
            {
                IndexShift.DictAfterInsert(primaryGhosts, pivot);
                IndexShift.DictAfterInsert(overlapGhosts, pivot);
                IndexShift.SetAfterInsert(loggedSpawn, pivot);
                IndexShift.SetAfterInsert(loggedReshowSet, pivot);
                IndexShift.DictAfterInsert(loggedCadence, pivot);
            }
            else
            {
                IndexShift.DictAfterDelete(primaryGhosts, pivot);
                IndexShift.DictAfterDelete(overlapGhosts, pivot);
                IndexShift.SetAfterDelete(loggedSpawn, pivot);
                IndexShift.SetAfterDelete(loggedReshowSet, pivot);
                IndexShift.DictAfterDelete(loggedCadence, pivot);
            }
        }

        void OnDestroy()
        {
            ParsekUiScale.ReleaseAllScaledLocks("ksc-destroy");
            if (inertForGameMode)
                return; // nothing was built or subscribed (S9 game-mode gate)
            RecordingStore.CommittedRecordingRemoving -= OnCommittedRecordingRemoving;
            RecordingStore.CommittedRecordingRemoved -= OnCommittedRecordingRemoved;
            RecordingStore.CommittedRecordingInserted -= OnCommittedRecordingInserted;
            GameEvents.onGamePause.Remove(OnGamePause);
            GameEvents.onGameUnpause.Remove(OnGameUnpause);
            markerRefresh.Unsubscribe();

            // Clean up all KSC ghosts (primary + overlap)
            int primaryCount = kscGhosts.Count;
            foreach (var kv in kscGhosts)
                DestroyKscGhost(kv.Value, kv.Key);
            kscGhosts.Clear();

            int overlapCount = 0;
            foreach (var kv in kscOverlapGhosts)
            {
                overlapCount += kv.Value.Count;
                for (int i = 0; i < kv.Value.Count; i++)
                    DestroyKscGhost(kv.Value[i], kv.Key);
            }
            kscOverlapGhosts.Clear();
            ClearHeldShipsKsc("scene-left");
            waitingShipsNoted.Clear();
            if (primaryCount + overlapCount > 0)
                ParsekLog.Info("KSCGhost", $"Destroyed {primaryCount} primary + {overlapCount} overlap KSC ghosts");
            loggedGhostSpawn.Clear();
            loggedReshow.Clear();
            loggedKscRelativeAnchorNotFound.Clear();
            kscSpawnAttempted.Clear();
            flagCatchUp.Reset();
            loggedPlaybackDisabledPastEndSpawnAttempts.Clear();
            lastLoggedKscCadence.Clear();
            lastUnitSelection.Clear();

            ParsekWindowsHost.Unregister(this);
            ParsekLog.Info("KSC", "ParsekKSC destroyed");
            ui?.Cleanup();
            if (toolbarControl != null)
            {
                toolbarControl.OnDestroy();
                Destroy(toolbarControl);
            }
        }
    }
}
