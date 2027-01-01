using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using KSP.UI.Screens;
using KSP.UI.Screens.Mapview;
using Parsek.Patches;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// Tracking station scene host for ghost map presence.
    /// Creates ghost ProtoVessels from committed recordings so ghosts appear
    /// in the tracking station vessel list with orbit lines and targeting.
    /// Per-frame lifecycle: removes/creates ghosts when UT crosses segment bounds.
    /// OnGUI draws icons for atmospheric phases (no ProtoVessel — direct rendering
    /// from trajectory data, same approach as ParsekFlightMapMarkers.DrawMapMarkers in flight).
    /// </summary>
    // [ERS-exempt — Phase 3] ParsekTrackingStation pairs with GhostMapPresence
    // which keys ghost vessels by committed recording index. The count-change
    // detection + atmospheric-marker pass in this file use the same raw index
    // space; converting to EffectiveState.ComputeERS() would decouple marker
    // positions from the underlying ghost lifecycle bookkeeping.
    // TODO(phase 6+): migrate atmosCachedIndices + GhostMapPresence to
    // recording-id keying and route this file through ComputeERS().
    [KSPAddon(KSPAddon.Startup.TrackingStation, false)]
    public class ParsekTrackingStation : MonoBehaviour
    {
        private const string Tag = "TrackingStation";
        // Cadence of the TS ghost create/remove + orbit-refresh pass. Kept short so the
        // map stays responsive: a looped mission hands off between members (each one's
        // proto-vessel orbit line) every cycle, and at the old 2 s cadence the OUTGOING
        // member's orbit line was gone for up to ~2 s before the INCOMING member's was
        // created -- a visible handoff blackout (during a member's orbital phase the
        // orbit line is the ONLY thing on screen). A short interval makes that handoff
        // prompt, and also makes ordinary (non-loop) recordings refresh promptly. This is
        // cheap to run often: a no-mutation tick only re-scans sources and reseeds a few
        // already-tracked ghost orbits; the expensive create/destroy + stock vessel-list
        // rebuild fire only at actual boundaries regardless of cadence.
        private const float LifecycleCheckIntervalSec = 0.25f;
        // The UT the lifecycle gate last read, for the head-crossed-a-conic-edge signal.
        private double lastLifecycleGateUT = double.NaN;
        private const float GhostPopupWidth = 180f;
        private const float MaterializedFocusRetryDurationSec = 20.0f;
        private const float MaterializedFocusRetryIntervalSec = 0.1f;
        private float nextLifecycleCheckTime;

        // Ghost CommNet relay / control-point nodes (design 15.6). Registration runs at the
        // lifecycle cadence; the node's own CommNet pre-update hook keeps position and powers
        // exact on every rebuild in between.
        private GhostCommNetManager ghostCommNet;
        private readonly List<GhostCommNetCandidate> ghostCommNetCandidates = new List<GhostCommNetCandidate>();
        private readonly Dictionary<string, KeyValuePair<OrbitSegment, Orbit>> ghostCommNetOrbitCache =
            new Dictionary<string, KeyValuePair<OrbitSegment, Orbit>>(System.StringComparer.Ordinal);
        private readonly List<double> ghostCommNetClaimScratch = new List<double>();
        private readonly List<KeyValuePair<double, double>> ghostCommNetCarrierScratch =
            new List<KeyValuePair<double, double>>();
        private readonly GhostMarkerPopup ghostPopup =
            new GhostMarkerPopup(Tag, "Tracking Station ghost popup");
        private string currentGhostPopupKey;
        internal const string GhostPopupDialogName = "ParsekTrackingStationGhostMenu";
        private MapObject atmosphericFocusTarget;
        private string atmosphericFocusRecordingId;
        private int atmosphericFocusCachedIndex = -1;
        // The marker the camera follows (its draw key, cycle included) and where it was last drawn,
        // held relative to the body whose space it is in: world and scaled origins move between frames.
        private string atmosphericFocusMarkerKey;
        private bool atmosphericFocusOnLiveClock;
        private int atmosphericFocusDrawnFrame = int.MinValue;
        private CelestialBody atmosphericFocusBody;
        private Vector3d atmosphericFocusBodyOffset;
        // DisplayNames.Version the focus target's name was built against (vessel names design 7.11).
        private int atmosphericFocusNameVersion = int.MinValue;
        private int ghostActionCacheFrame = -1;
        private double ghostActionCurrentUT;
        private Dictionary<uint, GhostChain> ghostActionChains = new Dictionary<uint, GhostChain>();
        private uint pendingMaterializedFocusPid;
        private string pendingMaterializedFocusReason;
        private float pendingMaterializedFocusDeadlineTime;
        private float nextMaterializedFocusAttemptTime;
        private int pendingMaterializedFocusAttempts;
        private bool pendingMaterializedFocusBaselineHasSelectedGhost;
        private uint pendingMaterializedFocusBaselineGhostPid;
        private string pendingMaterializedFocusBaselineRecordingId;
        private bool pendingMaterializedFocusBaselineSelectedPidAvailable;
        private uint pendingMaterializedFocusBaselineSelectedPid;

        /// <summary>Cached interpolation indices for atmospheric ghost icon rendering (per recording index).</summary>
        private readonly Dictionary<int, int> atmosCachedIndices = new Dictionary<int, int>();

        // The plain-icon position: the one resolver the flight map marker reads too.
        private readonly GhostMapPlacementResolver placementResolver =
            new GhostMapPlacementResolver(Tag, "TS marker", "ts-marker-", null);

        // Loop turn-back bodies per committed index (todo LOOP-BODY-FIXED-PHASE-MISMATCH).
        private readonly LoopTurnBackBodiesCache markerLoopTurnBackCache =
            new LoopTurnBackBodiesCache();

        // Slice (iii) TS port: reusable per-recording head-UT buffer for the per-instance overlap marker
        // branch (mirror of ParsekFlightMapMarkers.overlapHeadUtBuffer). Cleared (not reallocated) per overlap recording inside
        // GhostMapPresence.TryGetLiveOverlapHeadUTs, so drawing N markers on the one shared polyline in the
        // tracking station allocates nothing per frame.
        private static readonly List<(long cycle, double headUT)> tsOverlapHeadUtBuffer =
            new List<(long, double)>();

        /// <summary>Tracks the last known committed recording count for live-update detection.</summary>
        private int lastKnownCommittedCount;

        /// <summary>Applies committed ledger actions the TS clock reaches (TS warp), since the
        /// scene loads with the current-UT cutoff like the Space Center.</summary>
        private readonly CareerLedgerClockCursor tsLedgerClock = new CareerLedgerClockCursor(
            "ts", passesWithoutRecalculation: LedgerOrchestrator.ClockPassesRecalculatedRowsOnly);

        // Mission loop-unit descriptors for THIS frame (Phase F: TS span-clock parity). Built from
        // the SAME MissionLoopUnitBuilder.Build the flight engine and KSC consume, so a looped
        // Mission renders in the tracking station identically. Empty (LoopUnitSet.Empty) means no
        // Mission loops, which keeps the feature dormant and TS behavior byte-identical to before.
        // Rebuilt only when the cheap signature changes (cachedLoopUnits + lastLoopUnitSignature),
        // then read by BOTH the ProtoVessel lifecycle pass (passed into
        // GhostMapPresence.UpdateTrackingStationGhostLifecycle once per Update tick) and the OnGUI
        // atmospheric-marker pass (DrawAtmosphericMarkers reads cachedLoopUnits directly), so the
        // (allocating, Verbose-logging) Build never runs per OnGUI frame.
        // builtLoopUnits is the signature-cached build; cachedLoopUnits is its per-Update LIVE view
        // (MissionLoopUnitBuilder.ResolveLiveUnits: a unit still before its first loop instance is left
        // out, so its first run plays as an ordinary recording), and every reader above reads that.
        private GhostPlaybackLogic.LoopUnitSet builtLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;
        private GhostPlaybackLogic.LoopUnitSet cachedLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;
        private string lastLoopUnitSignature;

        /// <summary>
        /// Read-only accessor on the current frame's cached loop unit set.
        /// Exposed for <see cref="Parsek.Display.GhostTrajectoryPolylineRenderer"/>'s
        /// DDOL Driver: it has no direct handle to the per-scene controller's
        /// private <c>cachedLoopUnits</c>, so it looks the controller up
        /// via FindObjectOfType and reads through this accessor. The field
        /// itself stays private.
        /// </summary>
        internal GhostPlaybackLogic.LoopUnitSet CurrentCachedLoopUnits => cachedLoopUnits;

        // The map group lookup over this controller's own recording-to-sections cache
        // (docs/dev/design-map-lines-by-section.md 2.2, 2.7): the Recordings table's tree
        // builder (the whole committed tree as the mission, ERS-effective ids, live body
        // facts), read by the polyline Driver through IRecordingSectionSource to decide each
        // run's forward window (3.1). Instance state, built on the first question.
        private RecordingSectionCache mapSectionCache;
        private MapGroupLookup mapGroupLookup;

        /// <summary>
        /// The map group lookup, synced to the current section cache key (the committed list,
        /// the supersede rows, the display names): when the key moved the cache drops its
        /// trees and the lookup its groups. A steady frame reads three integers.
        /// </summary>
        internal MapGroupLookup CurrentMapGroupLookup
        {
            get
            {
                if (mapSectionCache == null)
                {
                    mapSectionCache = new RecordingSectionCache(RecordingsTableUI.BuildSectionMap);
                    mapGroupLookup = new MapGroupLookup(mapSectionCache, RecordingOptimizer.ResolveBodyFacts);
                }
                if (mapSectionCache.Sync(RecordingsTableUI.CurrentSectionCacheKey()))
                    mapGroupLookup.Invalidate();
                return mapGroupLookup;
            }
        }

        // Phase 7a decision-only shadow (design §6.7): the TS scene adapter the ShadowRenderDriver runs
        // the new pipeline against. The shadow is always enabled (ShadowRenderDriver.Enabled is always
        // true now that 8e S4 dropped the director-drive gate; the Director pipeline is unconditional).
        private readonly MapRender.TrackingStationScene shadowScene = new MapRender.TrackingStationScene();

        internal enum AtmosphericMarkerSkipReason
        {
            None,
            NativeIconActive,
            NullRecording,
            Debris,
            NoTrajectoryPoints,
            OutsideTimeRange,
            SuppressedByChainFilter,
            OrbitSegmentActive,
            // GUI-P1: the player unticked this recording's playback box, so it has no
            // presence anywhere - including this non-proto marker, which is the only TS
            // surface that survives the proto being retired.
            PlaybackDisabled,
            // MAP-FORWARD-LINE-OF-LIVE-VESSEL: the recording plays no ghost the player could see
            // (historical, its real vessel is its own visual, or its predicted tail while the
            // vessel is live), the same decision the polyline walk hides its line by.
            GhostNotVisible
        }

        internal struct AtmosphericMarkerSummary
        {
            public string EventTypeName;
            public int Candidates;
            public int Drawn;
            public int CameraUnavailable;
            public int NoCommittedRecordings;
            public int NativeIconActive;
            public int NullRecording;
            public int Debris;
            public int NoTrajectoryPoints;
            public int OutsideTimeRange;
            public int SuppressedByChainFilter;
            public int OrbitSegmentActive;
            public int BracketMiss;
            public int MissingBody;
            public int LoopMemberHidden; // Phase F: member outside its loop window this cycle
            // GUI-P1: recordings hidden by the per-recording playback tick box.
            public int PlaybackDisabled;
            public int GhostNotVisible;
            // The map's vessel type filter hides the ship (GhostMapFilter).
            public int MapFilterHidden;

            internal bool HasSignal =>
                Candidates > 0
                || Drawn > 0
                || CameraUnavailable > 0
                || NoCommittedRecordings > 0
                || NativeIconActive > 0
                || NullRecording > 0
                || Debris > 0
                || NoTrajectoryPoints > 0
                || OutsideTimeRange > 0
                || SuppressedByChainFilter > 0
                || OrbitSegmentActive > 0
                || BracketMiss > 0
                || MissingBody > 0
                || LoopMemberHidden > 0
                || PlaybackDisabled > 0
                || GhostNotVisible > 0
                || MapFilterHidden > 0;
        }

        internal static string FormatAtmosphericMarkerSummary(AtmosphericMarkerSummary summary)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Atmospheric marker summary: event={0} candidates={1} drawn={2} cameraUnavailable={3} noCommitted={4} nativeIcon={5} nullRecording={6} debris={7} noPoints={8} outsideTimeRange={9} chainSuppressed={10} orbitSegment={11} bracketMiss={12} missingBody={13} loopMemberHidden={14} playbackDisabled={15} ghostNotVisible={16} mapFilter={17}",
                string.IsNullOrEmpty(summary.EventTypeName) ? "(unknown)" : summary.EventTypeName,
                summary.Candidates,
                summary.Drawn,
                summary.CameraUnavailable,
                summary.NoCommittedRecordings,
                summary.NativeIconActive,
                summary.NullRecording,
                summary.Debris,
                summary.NoTrajectoryPoints,
                summary.OutsideTimeRange,
                summary.SuppressedByChainFilter,
                summary.OrbitSegmentActive,
                summary.BracketMiss,
                summary.MissingBody,
                summary.LoopMemberHidden,
                summary.PlaybackDisabled,
                summary.GhostNotVisible,
                summary.MapFilterHidden);
        }

        private static void LogAtmosphericMarkerSummary(AtmosphericMarkerSummary summary)
        {
            if (!summary.HasSignal)
                return;

            ParsekLog.VerboseRateLimited(Tag,
                "atmos-marker-summary",
                FormatAtmosphericMarkerSummary(summary),
                2.0);
        }

        private static void CountAtmosphericMarkerSkip(
            ref AtmosphericMarkerSummary summary,
            AtmosphericMarkerSkipReason reason)
        {
            switch (reason)
            {
                case AtmosphericMarkerSkipReason.NativeIconActive:
                    summary.NativeIconActive++;
                    break;
                case AtmosphericMarkerSkipReason.NullRecording:
                    summary.NullRecording++;
                    break;
                case AtmosphericMarkerSkipReason.Debris:
                    summary.Debris++;
                    break;
                case AtmosphericMarkerSkipReason.NoTrajectoryPoints:
                    summary.NoTrajectoryPoints++;
                    break;
                case AtmosphericMarkerSkipReason.OutsideTimeRange:
                    summary.OutsideTimeRange++;
                    break;
                case AtmosphericMarkerSkipReason.SuppressedByChainFilter:
                    summary.SuppressedByChainFilter++;
                    break;
                case AtmosphericMarkerSkipReason.OrbitSegmentActive:
                    summary.OrbitSegmentActive++;
                    break;
                case AtmosphericMarkerSkipReason.PlaybackDisabled:
                    summary.PlaybackDisabled++;
                    break;
                case AtmosphericMarkerSkipReason.GhostNotVisible:
                    summary.GhostNotVisible++;
                    break;
            }
        }

        /// <summary>The rivals of a running race; null in single player.</summary>
        private ParsekTrackingStationRivalLane rivalLane;

        /// <summary>Null outside a running race.</summary>
        internal ParsekTrackingStationRivalLane RivalLane => rivalLane;

        // S9: true when this instance started in an inert game mode (ParsekGameModeGate).
        private bool inertForGameMode;

        private readonly ScenarioAbsenceGate scenarioGate = new ScenarioAbsenceGate(Tag);

        void Start()
        {
            // S9 game-mode gate: no ghost map vessels, markers or store subscriptions in a
            // mission / scenario game.
            if (ParsekGameModeGate.CheckInert("ParsekTrackingStation.Start"))
            {
                inertForGameMode = true;
                enabled = false;
                Destroy(this);
                return;
            }

            int created = GhostMapPresence.CreateGhostVesselsFromCommittedRecordings();
            int renderersFixed = GhostMapPresence.EnsureGhostOrbitRenderers();
            int suppressedForGhosts = GhostMapPresence.CachedTrackingStationSuppressedIds?.Count ?? 0;

            // Run the first lifecycle tick on the first Update after all scene Start
            // methods have completed, so real-vessel handoff sees the loaded vessel list
            // instead of the earlier SpaceTracking.Awake precreate state.
            nextLifecycleCheckTime = 0f;
            atmosCachedIndices.Clear();
            lastKnownCommittedCount = RecordingStore.CommittedRecordings?.Count ?? 0;
            // The rows of further ships the creation above published stay: its ghosts stand on them.
            // The map-presence stores this scene drives are keyed by committed index; a
            // table delete or a deferred merge dialog can restructure the list mid-scene.
            RecordingStore.CommittedRecordingRemoving += OnCommittedRecordingRemoving;
            RecordingStore.CommittedRecordingRemoved += OnCommittedRecordingRemoved;
            RecordingStore.CommittedRecordingInserted += OnCommittedRecordingInserted;
            RecordingStore.RecordingPlaybackEnabledChanged += OnRecordingPlaybackEnabledChanged;

            ParsekLog.Info(Tag,
                $"ParsekTrackingStation initialized: created {created} ghost vessel(s), " +
                $"fixed {renderersFixed} orbit renderer(s), " +
                $"trackingStationSuppressed={suppressedForGhosts}, " +
                "orbitSourceDiagnostics=aggregated");
            // Owner default Q2a: no ghost water splash here (no ghost meshes); the reason, once per scene.
            GhostPlaybackLogic.LogGhostSplashSceneSkip(GhostSplashScene.TrackingStation);
        }

        void Update()
        {
            // The scene is being left and its scenario is gone: nothing below may read the
            // timeline without the supersede rows.
            if (scenarioGate.SkipFrame(!object.ReferenceEquals(null, ParsekScenario.Instance))) return;

            // Vessel name decisions re-applied when the committed set moved (vessel names
            // design 7.4). Inert with no decision.
            VesselNameStore.SelfHealTick(inFlight: false, realtime: Time.realtimeSinceStartup);
            // Alarms kept across a rewind follow their ships (flight recorder design 14.1).
            AlarmShipLinks.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);
            KerbalAlarmClockAlarms.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);

            // Detect live recording commits (merge dialog, approval dialog) and force
            // an immediate lifecycle tick so proto-vessel ghosts appear without waiting
            // for the next LifecycleCheckIntervalSec tick.
            // NOTE: count-based detection has a blind spot if a recording is removed and
            // another added in the same frame (net zero change). This can't happen in TS
            // today — removals only occur via clear-all which resets the entire session.
            int currentCount = RecordingStore.CommittedRecordings?.Count ?? 0;
            if (currentCount != lastKnownCommittedCount)
            {
                ParsekLog.Info(Tag,
                    $"Committed recording count changed ({lastKnownCommittedCount} → {currentCount}) " +
                    "— forcing immediate lifecycle tick");
                lastKnownCommittedCount = currentCount;
                nextLifecycleCheckTime = 0f; // force tick this frame
            }

            // Time passes here (TS warp) with no scene change. The TS loads with the current-UT
            // ledger cutoff, so a committed action the clock reaches is applied by one
            // recalculation, and a Recovered flight's crew hold that the clock has just
            // reached is released by one. Each costs two comparisons per frame and runs once
            // per crossing. Skipped while a rewind's UT adjustment is pending: the clock still
            // reads the pre-rewind value then.
            double tsNowUT = Planetarium.GetUniversalTime();
            if (!RecordingStore.RewindUTAdjustmentPending)
                tsLedgerClock.Advance(tsNowUT);
            LedgerOrchestrator.RecalculateIfKerbalReservationReleaseDue(
                tsNowUT, "ts-reservation-release");

            // BUG-B replay scope: note the playhead for every committed recording every frame,
            // as FLIGHT and the Space Center do, so a Tracking Station entered first latches a
            // recording whose window is still ahead (a hidden one included) for every TS
            // consumer (map presence, spawn handoff, ghost CommNet).
            NoteReplayScopePlayheads();

            if (GhostTrackingStationSelection.HasSelectedGhost)
                RefreshGhostActionCache();
            UpdatePendingMaterializedFocus();
            UpdateSelectedGhostPopup();
            UpdateAtmosphericFocusTarget();

            // Phase F: refresh the Mission loop-unit set once per Update tick (change-detected),
            // before both the lifecycle pass below and the OnGUI atmospheric-marker pass that reads
            // the cached field. The OnGUI pass never rebuilds.
            DriveMissionLoopUnits(RecordingStore.CommittedRecordings);
            // Before the spine, which seeds a circling ship's icon with the shift applied here.
            GhostMapPresence.RunCirclingMapPass(tsNowUT, cachedLoopUnits, trackingStation: true);

            // The map-render spine pass over the TS map ghosts. NOT tracing-gated and NOT diagnostic
            // (the pre-cutover comment said "gated on mapRenderTracing" - false since the 8e S4 /
            // Phase-3 cutover): RunFrame's intent stamp is the SOLE TracedPath ownership signal and its
            // StockConic seed is what the icon-drive bakes, so this call IS the render drive.
            // try/catch so a spine bug can never break the TS update. Runs every Update tick
            // (cachedLoopUnits is fresh) before the rate-limited lifecycle pass.
            if (MapRender.ShadowRenderDriver.Enabled)
            {
                try
                {
                    shadowScene.SetFrameInputs(cachedLoopUnits, Planetarium.GetUniversalTime());
                    long frameCostDirectorT0 = FrameCostProbe.Begin();
                    MapRender.ShadowRenderDriver.RunFrame(shadowScene);
                    FrameCostProbe.End(FrameCostSection.Director, frameCostDirectorT0);
                }
                catch (System.Exception ex)
                {
                    ParsekLog.VerboseRateLimited("MapRender", "ts-shadow-run-exception",
                        "TS shadow RunFrame threw (suppressed): " + ex.GetType().Name + ": " + ex.Message, 10.0);
                }
            }

            if (!RecordingStore.RewindUTAdjustmentPending)
                ParsekTrackingStationRivalLane.Drive(ref rivalLane);

            // A ghost's head crossed the edge of its applied conic this frame: the visible bounds
            // already moved to the next conic, so run the lifecycle now (it applies that conic)
            // instead of drawing a piece of the old orbit until the next tick (todo
            // MAP-GHOST-ORBIT-APPLIED-ON-A-TICK). An edge, so once per crossing.
            double previousLifecycleGateUT = lastLifecycleGateUT;
            lastLifecycleGateUT = tsNowUT;
            bool timerElapsed = Time.time >= nextLifecycleCheckTime;
            bool headCrossedEdge = !timerElapsed
                && (GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge(previousLifecycleGateUT, tsNowUT)
                    || GhostMapPresence.AnyGhostHeadReachedItsNextConic(previousLifecycleGateUT, tsNowUT));
            if (!timerElapsed && !headCrossedEdge) return;
            if (headCrossedEdge)
                ParsekLog.VerboseRateLimited(Tag, "ts-lifecycle-edge",
                    string.Format(CultureInfo.InvariantCulture,
                        "Lifecycle tick forced by a head at the edge of a conic: {0:F2} -> {1:F2}",
                        previousLifecycleGateUT, tsNowUT),
                    5.0);
            nextLifecycleCheckTime = Time.time + LifecycleCheckIntervalSec;

            GhostMapPresence.UpdateTrackingStationGhostLifecycle(cachedLoopUnits);
            DriveGhostCommNet();
        }

        /// <summary>
        /// The Tracking Station's per-frame replay-scope sweep (BUG-B). Logs once per sweep
        /// that latched anything, which happens at most once per recording.
        /// </summary>
        private void NoteReplayScopePlayheads()
        {
            double currentUT = Planetarium.GetUniversalTime();
            int latched = PlaybackScopeTracker.NotePlayheadSweep(RecordingStore.CommittedRecordings, currentUT);
            if (latched > 0)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Replay-scope sweep latched {0} committed recording(s) at ut={1:F1} (window still ahead of the playhead)",
                    latched, currentUT));
        }

        private static readonly System.Func<uint, string, bool> RealVesselOfLaunchExistsDelegate =
            GhostPlaybackLogic.RealVesselOfLaunchExists;

        /// <summary>
        /// Feeds every committed recording's relay-window verdict to the ghost CommNet
        /// manager. Same gates as flight: timeline-inactive, re-fly session, real vessel
        /// present, historical scope (spawn variant), window, spawn hold, continuation hold.
        /// Then the ships a rewind holds back for a saved flight, which are not in the world here
        /// (<see cref="GhostCommNetDerivation.AddRewindHolds"/>); a claimed vessel that is real
        /// carries its own stock node.
        /// </summary>
        private void DriveGhostCommNet()
        {
            try
            {
                if (ghostCommNet == null)
                    ghostCommNet = new GhostCommNetManager("TRACKSTATION", TryResolveGhostCommNetRecordingPosition);

                var committed = RecordingStore.CommittedRecordings;
                double currentUT = Planetarium.GetUniversalTime();
                ghostCommNetCandidates.Clear();
                int count = committed != null ? committed.Count : 0;
                var scenario = ParsekScenario.Instance;
                IReadOnlyDictionary<string, TimelineInactiveReason> inactive = count > 0
                    ? EffectiveState.ComputeTimelineInactiveRecordingIds(
                        committed,
                        object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes,
                        object.ReferenceEquals(null, scenario) ? null : scenario.RecordingRewindRetirements)
                    : null;
                bool reFlyActive = SessionSuppressionState.ActiveMarker != null;
                double holdLookahead = GhostCommNetMath.HoldPredictionLookaheadSeconds(
                    LifecycleCheckIntervalSec, TimeWarp.CurrentRate);
                Dictionary<uint, GhostChain> chains = null;
                for (int i = 0; i < count; i++)
                {
                    Recording rec = committed[i];
                    if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                        continue;
                    var input = new GhostCommNetEligibilityInput
                    {
                        HasRecordingId = true,
                        IsDebris = rec.IsDebris,
                    };
                    if (!rec.IsDebris)
                    {
                        TimelineInactiveReason reason = TimelineInactiveReason.None;
                        if (inactive != null) inactive.TryGetValue(rec.RecordingId, out reason);
                        GhostReplayScope replayScope = GhostPlaybackLogic.ResolveReplayScope(
                            rec, rec.LoopPlayback || cachedLoopUnits.IsMember(i), currentUT,
                            SessionSuppressionState.ActiveMarker, notePlayhead: false);
                        input.HasRenderableData = GhostPlaybackEngine.HasRenderableGhostData(rec);
                        input.SupersededByRelation = reason == TimelineInactiveReason.SupersededByRelation;
                        input.RewindRetired = reason == TimelineInactiveReason.RewindRetired;
                        input.SessionSuppressed = reFlyActive
                            && SessionSuppressionState.IsSuppressedRecordingIndex(i);
                        input.ExternalVesselSuppressed = GhostPlaybackLogic.ShouldSkipExternalVesselGhost(rec, false);
                        input.RealVesselRelays = !input.ExternalVesselSuppressed
                            && GhostPlaybackLogic.RealVesselRelaysForRecording(rec);
                        input.HistoricalNeverReplayed = replayScope.HoldsSpawn;
                        input.ActivationStartUT = replayScope.ActivationStartUT;
                        input.EndUT = rec.EndUT;
                        input.VesselSpawned = rec.VesselSpawned;
                        input.SpawnAbandoned = rec.SpawnAbandoned;
                        input.CannotSpawnSafely = rec.TerminalSpawnCannotSpawnSafely;
                    }
                    GhostCommNetEligibility eligibility = GhostCommNetMath.EvaluateEligibility(input, currentUT);
                    // The spawn / chain-hold / continuation-hold inputs are only worth their cost
                    // for a recording that passed every other gate and is either past its end
                    // without a hold yet, or in its window close enough to its end that the next
                    // tick may come after it (so the hook keeps the node lit across EndUT, as
                    // FLIGHT does every frame).
                    bool windowEnded = eligibility.Reason == GhostCommNetMath.ReasonWindowEnded;
                    bool nearEnd = eligibility.Eligible
                        && eligibility.Reason == GhostCommNetMath.ReasonInWindow
                        && GhostCommNetMath.ShouldPredictHoldPastEnd(currentUT, rec.EndUT, holdLookahead);
                    if (windowEnded || nearEnd)
                    {
                        if (chains == null)
                            chains = GhostChainWalker.ComputeAllGhostChains(RecordingStore.CommittedTrees, currentUT);
                        // Asked at the end UT when still in the window: the TS spawn predicate
                        // answers "not yet" before EndUT.
                        var spawn = GhostMapPresence.ShouldSpawnAtTrackingStationEnd(
                            rec, System.Math.Max(currentUT, rec.EndUT), chains, (HashSet<string>)null);
                        input.NeedsSpawn = spawn.needsSpawn;
                        input.IsMidChain = RecordingChainQueries.IsChainMidSegment(rec);
                        input.ChainEndUT = RecordingChainQueries.GetChainEndUT(rec);
                        GhostCommNetMath.ApplyContinuationHold(
                            ref input, rec, committed, chains,
                            spawn.reason == GhostMapPresence.TrackingStationSpawnSkipIntermediateGhostChainLink,
                            GhostPlaybackLogic.RealVesselExistsForRecording,
                            "TRACKSTATION", ghostCommNetClaimScratch, ghostCommNetCarrierScratch, inactive);
                        eligibility = GhostCommNetMath.EvaluateEligibility(input, currentUT);
                        if (eligibility.Reason == GhostCommNetMath.ReasonChainGapHold)
                        {
                            int next = GhostPlaybackLogic.ResolveChainNextSlotIndex(
                                i, committed,
                                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes);
                            input.ChainSuccessorStarted = next >= 0
                                && currentUT >= GhostPlaybackEngine.ResolveGhostActivationStartUT(committed[next]);
                            if (input.ChainSuccessorStarted)
                                eligibility = GhostCommNetMath.EvaluateEligibility(input, currentUT);
                        }
                    }
                    ghostCommNetCandidates.Add(new GhostCommNetCandidate
                    {
                        Key = rec.RecordingId,
                        RecordingId = rec.RecordingId,
                        RecordingIndex = i,
                        Recording = rec,
                        VesselName = rec.VesselName,
                        VesselPid = rec.VesselPersistentId,
                        LaunchGuid = rec.RecordedVesselGuid,
                        Eligibility = eligibility,
                        WindowStartUT = input.ActivationStartUT,
                        EndUT = input.EndUT,
                    });
                }

                GhostCommNetDerivation.AddRewindHolds(
                    ghostCommNetCandidates, RewindVesselHold.Holds, RealVesselOfLaunchExistsDelegate, currentUT);

                ghostCommNet.Tick(ghostCommNetCandidates, currentUT);
            }
            catch (System.Exception ex)
            {
                ParsekLog.WarnRateLimited(GhostCommNetMath.Tag, "ts-drive-exception",
                    "TS DriveGhostCommNet threw (suppressed): " + ex.GetType().Name + ": " + ex.Message, 10.0);
            }
        }

        /// <summary>
        /// World position of a committed recording at a UT for its ghost CommNet node in the
        /// Tracking Station: the recording's map ProtoVessel when one is drawn (not for loop
        /// members, whose ProtoVessel follows the loop clock), else the recorded orbit segment
        /// covering the UT, else body-fixed frames that actually cover the UT. Anything else is
        /// unresolved (the node goes dark for that rebuild rather than sit at a stale point).
        /// </summary>
        internal bool TryResolveGhostCommNetRecordingPosition(
            string recordingId, int indexHint, double ut, out Vector3d worldPos)
        {
            worldPos = Vector3d.zero;
            var committed = RecordingStore.CommittedRecordings;
            if (committed == null || string.IsNullOrEmpty(recordingId))
                return false;
            int index = indexHint;
            if (index < 0 || index >= committed.Count || committed[index] == null
                || committed[index].RecordingId != recordingId)
            {
                index = -1;
                for (int i = 0; i < committed.Count; i++)
                {
                    if (committed[i] != null && committed[i].RecordingId == recordingId)
                    {
                        index = i;
                        break;
                    }
                }
                if (index < 0)
                    return false;
            }
            Recording rec = committed[index];
            bool loopingLike = rec.LoopPlayback || cachedLoopUnits.IsMember(index);
            if (!loopingLike && GhostMapPresence.TryGetGhostWorldPosForRecording(index, out worldPos))
                return true;

            if (!TrajectoryMath.IsSurfaceAtUT(rec.TrackSections, ut))
            {
                OrbitSegment? seg = TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, ut);
                if (seg.HasValue && TryGetGhostCommNetOrbit(recordingId, seg.Value, out Orbit orbit))
                {
                    worldPos = orbit.getPositionAtUT(ut);
                    return true;
                }
            }

            // The plain icon's own placement, from recorded samples only (the resolver never
            // clamps to a sample it does not bracket); a tail answer is left to the orbit branch.
            int cachedIndex = -1;
            if (placementResolver.TryResolve(
                    rec, index, ut, 0.0, ref cachedIndex,
                    out GhostMapPlacementResolver.GhostMapPlacement placement)
                && placement.Source == GhostMapPlacementResolver.PlacementSource.Samples)
            {
                worldPos = placement.WorldPos;
                return true;
            }
            worldPos = Vector3d.zero;
            return false;
        }

        private bool TryGetGhostCommNetOrbit(string recordingId, OrbitSegment seg, out Orbit orbit)
        {
            orbit = null;
            if (ghostCommNetOrbitCache.TryGetValue(recordingId, out var cached)
                && cached.Key.startUT == seg.startUT
                && cached.Key.endUT == seg.endUT
                && cached.Key.bodyName == seg.bodyName
                && cached.Key.semiMajorAxis == seg.semiMajorAxis)
            {
                orbit = cached.Value;
                return orbit != null;
            }
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(seg))
                return false;
            CelestialBody body = FlightGlobals.Bodies?.Find(b => b.name == seg.bodyName);
            if (body == null)
                return false;
            try
            {
                orbit = new Orbit(
                    seg.inclination,
                    seg.eccentricity,
                    seg.semiMajorAxis,
                    seg.longitudeOfAscendingNode,
                    seg.argumentOfPeriapsis,
                    seg.meanAnomalyAtEpoch,
                    seg.epoch,
                    body);
            }
            catch (System.Exception)
            {
                orbit = null;
            }
            ghostCommNetOrbitCache[recordingId] = new KeyValuePair<OrbitSegment, Orbit>(seg, orbit);
            return orbit != null;
        }

        /// <summary>The Tracking Station's ghost CommNet manager (in-game tests); null before the first tick.</summary>
        internal GhostCommNetManager GhostCommNet => ghostCommNet;

        /// <summary>
        /// Recompute the Mission LoopUnitSet only when its inputs change (cheap signature compare),
        /// caching it on the addon. Mirrors <c>ParsekKSC.DriveMissionLoopUnits</c> /
        /// <c>ParsekFlight.DriveMissionLoopUnits</c>: the SAME committed list passed to
        /// <see cref="MissionLoopUnitBuilder.BuildSignature"/> and
        /// <see cref="MissionLoopUnitBuilder.Build"/> is what the per-recording lifecycle and
        /// atmospheric passes iterate, so member indices align. Build (and its Verbose log) only
        /// fires on an actual input change; the cached set is read every frame by both passes.
        /// </summary>
        private void DriveMissionLoopUnits(IReadOnlyList<Recording> committed)
        {
            double autoLoopIntervalSeconds = ParsekSettings.Current?.autoLoopIntervalSeconds
                                             ?? LoopTiming.DefaultLoopIntervalSeconds;
            // Phase-lock (mission periodicity): the same live-body seam the flight engine + KSC use,
            // so all three scenes phase-lock identically.
            IBodyInfo bodyInfo = FlightGlobalsBodyInfo.Instance;
            TransitedBodyRotationMode tbrMode = ParsekSettings.LandingBodyAlignmentMode;
            // Force-faithful product knob (mirrors ParsekFlight / ParsekKSC).
            bool forceFaithful = ParsekSettings.Current?.forceFaithfulLoopPlayback ?? false;

            // === Supply-route render union (Phase 3) ===
            // Same append shape as ParsekFlight / ParsekKSC. The union lands HERE inside
            // DriveMissionLoopUnits writing to cachedLoopUnits, which is invoked (in Update) BEFORE
            // GhostMapPresence.UpdateTrackingStationGhostLifecycle(cachedLoopUnits) reads it, so that
            // read sees the unioned set automatically — no separate field, no reorder.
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
            if (!string.Equals(signature, lastLoopUnitSignature, System.StringComparison.Ordinal))
            {
                // A looped fall is drawn one map vessel / marker per launch, as on the flight map
                // (LoopUnitSet.DrawsFallCopies, read only by the per-instance overlap path).
                builtLoopUnits = MissionLoopUnitBuilder.Build(
                    unioned, RecordingStore.CommittedTrees, committed, autoLoopIntervalSeconds, bodyInfo, tbrMode,
                    forceFaithful, supersedes: supersedes).WithFallCopies();
                lastLoopUnitSignature = signature;
                // Re-aim window entries are keyed by a digest of their inputs, so an edit made from the
                // Tracking Station gets new entries and an unchanged window keeps its answer (mirrors ParsekFlight).
                Parsek.Reaim.ReaimPlaybackResolver.Shared.OnLoopUnitsRebuilt();
                ParsekLog.Verbose("Mission",
                    $"TS Mission loop units rebuilt (signature changed): committed={committed?.Count ?? 0} " +
                    $"routeMissions={routeMissions.Count} fallCopies={builtLoopUnits.DrawsFallCopies}");
            }
            // The further ships' rows go with the units that name them, before anything reads either.
            PlaybackRows.Publish(builtLoopUnits.Ships?.Rows);
            PlannedLoops.Note(builtLoopUnits, bodyInfo, routeSelectUT, unioned);
            PlaybackRows.Refresh();
            IReadOnlyList<Recording> rows = PlaybackRows.WithoutTails;
            // M-A7 render-composition PLAN capture (mirrors ParsekFlight / ParsekKSC). Every frame so
            // the recorder holds the live unit set; the plan RECORD is signature-deduped inside
            // NotePlan. Instant no-op when the manifest env gate is unarmed.
            Parsek.MapRender.RenderCompositionRecorder.NotePlan(
                "TrackingStation", signature, builtLoopUnits, rows, unioned, routeSelectUT);
            cachedLoopUnits = MissionLoopUnitBuilder.ResolveLiveUnits(
                "TrackingStation", builtLoopUnits, cachedLoopUnits, routeSelectUT, rows, unioned);
            LoopTails.Show(cachedLoopUnits);
        }

        void OnGUI()
        {
            // The Esc / pause overlay lives on KSP's Canvas and sorts above
            // our IMGUI layer, so without this gate the ghost icons and ghost
            // action panel visually punch through the pause menu. Both the
            // Layout pass AND the Repaint draw are skipped so width-clamped
            // layouts can't flicker between events.
            if (PauseMenuGate.IsPauseMenuOpen())
                return;

            // As in Update: without the scenario a replaced flight's marker would draw.
            if (object.ReferenceEquals(null, ParsekScenario.Instance))
                return;

            DrawAtmosphericMarkers();
        }

        private void DrawAtmosphericMarkers()
        {
            // Draw icons for recordings in atmospheric phases (no ProtoVessel).
            // Position comes directly from trajectory point interpolation —
            // same approach as ParsekFlightMapMarkers.DrawMapMarkers in the flight scene.
            // NOTE: we must let MouseDown events through so the hover/click
            // sticky-label handling in MapMarkerRenderer (#386) can consume
            // clicks. Previously this gate short-circuited on anything but
            // Repaint, which made the click-to-pin interaction dead in TS.
            Event currentEvent = Event.current;
            EventType etype = currentEvent.type;
            var summary = new AtmosphericMarkerSummary
            {
                EventTypeName = etype.ToString()
            };
            bool pointerOverGhostPopup =
                GhostMarkerPopup.IsMarkerClickEvent(etype)
                && ghostPopup.IsMouseOver();
            if (GhostMarkerPopup.ShouldBlockMarkerClick(
                    etype,
                    pointerOverGhostPopup))
            {
                ParsekLog.VerboseRateLimited(Tag,
                    "atmos-marker-popup-click-blocked",
                    "Atmospheric marker click ignored: pointer over ghost popup event=" + etype,
                    1.0);
                return;
            }

            // No Parsek window is hosted in the Tracking Station scene, so a
            // marker click can never land on a Parsek window here.
            if (!ShouldProcessAtmosphericMarkerEvent(etype, pointerOverParsekWindow: false))
                return;
            if (PlanetariumCamera.Camera == null)
            {
                summary.CameraUnavailable++;
                LogAtmosphericMarkerSummary(summary);
                return;
            }

            var committed = PlaybackRows.All;
            if (committed == null || committed.Count == 0)
            {
                summary.NoCommittedRecordings++;
                LogAtmosphericMarkerSummary(summary);
                return;
            }

            double currentUT = Planetarium.GetUniversalTime();

            var suppressed = GhostMapPresence.CachedTrackingStationSuppressedIds;
            // Phase F: the per-frame cached Mission loop-unit set (built by DriveMissionLoopUnits in
            // Update, never rebuilt here). Empty => the substitution below is inert.
            var loopUnits = cachedLoopUnits;
            markerLoopTurnBackCache.BeginFrame();

            bool traceOn = MapRenderTrace.IsEnabled;
            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                summary.Candidates++;

                // ---- Marker-decision tracer state (per-pid, change-based; gated, off in normal play) ----
                // Mirrors the flight-map DrawMapMarkers tracer: one change-based line per ghost saying
                // WHY its atmospheric marker drew or was skipped, carrying the four
                // ResolveMarkerDrawDecision disjuncts (resolved only when a proto ghost vessel exists,
                // false otherwise). This NON-OVERLAP single-marker path does NOT ride the polyline today
                // (it draws at the body-fixed head), so the ride reason stays NotAttempted and the
                // position source is "traj" - honest. The OVERLAP instance path
                // (DrawOneTsOverlapInstanceMarker) DOES ride the shared polyline and emits its OWN
                // per-instance decision line carrying the real ride reason + posSource=polyline (GAP-1),
                // so this closure is correct ONLY for the single-marker tail below.
                //
                // C-1: this path also threads the raw AtmosphericMarkerSkipReason token as a tsSkip=
                // field so the finer TS taxonomy (which MapSkipReasonToMarkerOutcome folds into the
                // shared MarkerOutcome) survives on the per-ghost decision line, not just the aggregate
                // summary. Pass tsSkipReason=None on the draw path -> the optional field is omitted.
                bool decDirectorTraced = false, decPolylineOwning = false,
                    decIconSuppressed = false, decShouldDraw = false;
                // decisionEffUT: the REAL loop-shifted sample UT (ResolveTrackingStationSampleUT result)
                // to thread into the trace line's effUT slot, NaN -> fall back to currentUT. The
                // span-clock-substituted callers below (post-effUT-resolution) pass the true effUT so the
                // line shows the loop-shifted UT the classifier used (e.g. the ~2.5e9 Duna-region UT) rather
                // than mislabeling effUT==currentUT. The pre-effUT overlap-branch caller keeps the NaN
                // default (its instance head is the live sample, byte-identical to before).
                void EmitMarkerDecision(MapRenderTrace.MarkerOutcome outcome,
                    AtmosphericMarkerSkipReason tsSkipReason = AtmosphericMarkerSkipReason.None,
                    double decisionEffUT = double.NaN)
                {
                    if (!traceOn || rec == null || string.IsNullOrEmpty(rec.RecordingId))
                        return;
                    MapRenderTrace.EmitMarkerDecisionOnChange(
                        MapRenderTrace.RenderSurface.AtmosphericMarker, rec.RecordingId, currentUT,
                        MapRenderTrace.BuildMarkerDecisionSignature(
                            i, rec.VesselName, decDirectorTraced, decPolylineOwning,
                            decIconSuppressed, decShouldDraw, outcome,
                            MapRenderTrace.MarkerRideReason.NotAttempted, -1, "traj",
                            tsSkipReason: tsSkipReason == AtmosphericMarkerSkipReason.None
                                ? null
                                : AtmosphericMarkerSkipReasonToken(tsSkipReason)),
                        decisionEffUT);
                }

                // ---- Slice (iii) TS port: per-instance overlap markers riding the ONE shared polyline ----
                // Port of the flight-map DrawMapMarkers per-instance branch (ParsekFlightMapMarkers.DrawMapMarkers) to the
                // tracking-station marker path. For an OVERLAPPING looped mission rendered via the trajectory
                // polyline, draw N markers - one per live overlap instance - each at its own
                // ComputeOverlapCyclePlaybackUT head along the SINGLE shared polyline (the polyline Driver
                // draws once keyed by RecordingId in TS too), so the tracking station shows the SAME N
                // markers the flight scene does. Gated behind ShouldDriveOverlapPerInstance (inside
                // TryGetLiveOverlapHeadUTs = overlap recordings only, 8e S4): non-overlap recordings
                // return false and fall straight through to the UNCHANGED span-clock effUT block + 8c proto
                // gate (ClassifyAtmosphericMarkerSkip) + single-marker tail below, byte-identically.
                //
                // HOISTED above the span-clock effUT/renderHidden block AND the
                // ClassifyAtmosphericMarkerSkip 8c proto gate (which consults ONLY the newest instance's
                // pid). This matches the flight slice (iii) hoist: a MIXED overlap recording - newest cycle
                // mid-orbit (visible proto icon) while OLDER cycles are simultaneously in a non-orbital
                // reentry/descent phase - must not get pre-empted by the newest-only skip and silently drop
                // the older instances' polyline markers. Safe to hoist because the PER-CYCLE no-double rule
                // inside DrawOneTsOverlapInstanceMarker (TryGetOverlapInstancePidForCycle +
                // ShouldDrawNonProtoMarkerForGhost) makes the correct per-cycle orbital-vs-polyline decision.
                // Uses cachedLoopUnits (the SAME TS span-clock set the lifecycle + legacy marker path read)
                // and the TS-valid currentUT = Planetarium.GetUniversalTime(). Debris is guarded here to
                // preserve the IsDebris filter the 8c block below applies.
                if (i < committed.Count && rec != null && !rec.IsDebris
                    && GhostMapPresence.TryGetLiveOverlapHeadUTs(
                        rec, i, committed, cachedLoopUnits, currentUT, tsOverlapHeadUtBuffer))
                {
                    int instancesDrawn = 0;
                    int liveCycles = tsOverlapHeadUtBuffer.Count;
                    for (int hi = 0; hi < tsOverlapHeadUtBuffer.Count; hi++)
                    {
                        var (cycle, headUT) = tsOverlapHeadUtBuffer[hi];
                        if (DrawOneTsOverlapInstanceMarker(i, committed, rec, headUT, cycle, currentUT))
                            instancesDrawn++;
                    }
                    summary.Candidates += instancesDrawn > 1 ? instancesDrawn - 1 : 0;
                    summary.Drawn += instancesDrawn;

                    EmitMarkerDecision(MapRenderTrace.MarkerOutcome.DrawnNonProto);

                    // One rate-limited per-recording summary (batch-counting convention): how many of the N
                    // live cycles actually drew a marker this frame (an instance skips when its head is
                    // out-of-window or has neither a drawn line nor a recorded place, or its cycle is drawn
                    // by a live non-suppressed proto icon). Mirrors the flight branch's liveCycles/drawn
                    // summary.
                    int recIdxForLog = i;
                    string overlapNameForLog = rec.VesselName;
                    ParsekLog.VerboseRateLimited(Tag,
                        "ts-overlap-instance-markers-"
                            + recIdxForLog.ToString(CultureInfo.InvariantCulture),
                        () => string.Format(CultureInfo.InvariantCulture,
                            "TS overlap per-instance markers: rec={0} vessel={1} liveCycles={2} drawn={3}",
                            recIdxForLog, overlapNameForLog ?? "Ghost", liveCycles, instancesDrawn),
                        2.0);
                    continue; // per-instance markers drew (or all skipped) — bypass effUT + 8c gate + tail
                }

                // ---- Boundary-overlap secondary marker (launch->escape seam render), TS port ----
                // Mirror of the flight-map DrawMapMarkers branch: draw the early-launching instance N+1's
                // in-SOI ASCENT icon riding the shared polyline during the borrow window of a zero-slack
                // re-aim launch loop, covering the pre-Segment gap where the secondary's proto icon cannot
                // exist yet (an atmospheric ascent has no orbit Segment to seed a map vessel). TS is always
                // a map surface. NO continue: the primary marker still draws below. Inert for every
                // non-launch-hold member / aligned loop (no live secondary head).
                if (GhostMapPresence.TryResolveBoundaryOverlapSecondaryMarker(
                        true, rec, i, currentUT, loopUnits,
                        out double tsBoundarySecondaryUT, out long tsBoundarySecondaryCycle)
                    && DrawOneTsOverlapInstanceMarker(
                        i, committed, rec, tsBoundarySecondaryUT, tsBoundarySecondaryCycle, currentUT))
                {
                    summary.Drawn++;
                }

                // The older launches of a falling member that have no map icon to stand for them, as the flight
                // map marks them. NO continue: the newest launch's marker is drawn below.
                if (rec != null && !rec.IsDebris
                    && GhostMapPresence.TryGetOlderLaunchHeadUTs(rec, i, loopUnits, currentUT, tsOverlapHeadUtBuffer))
                {
                    int olderDrawn = 0;
                    for (int k = 0; k < tsOverlapHeadUtBuffer.Count; k++)
                        if (DrawOneTsOverlapInstanceMarker(i, committed, rec,
                                tsOverlapHeadUtBuffer[k].headUT, tsOverlapHeadUtBuffer[k].cycle, currentUT))
                            olderDrawn++;
                    summary.Drawn += olderDrawn;
                    ParsekLog.VerboseRateLimited(Tag, "ts-older-launch-markers-" + i.ToString(CultureInfo.InvariantCulture),
                        string.Format(CultureInfo.InvariantCulture,
                            "TS older launch markers: rec={0} vessel={1} underWay={2} drawn={3} (the others have a map icon)",
                            i, rec.VesselName ?? "Ghost", tsOverlapHeadUtBuffer.Count, olderDrawn),
                        5.0);
                }

                // Phase F: substitute the shared Mission span-clock loopUT for the live UT when this
                // committed index is a loop-unit member. A member outside its loop window this cycle
                // is skipped (no marker). Inert (effUT == currentUT, renderHidden false) for
                // non-members and when loopUnits is Empty.
                double effUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    i, rec != null ? rec.StartUT : currentUT, rec != null ? rec.EndUT : currentUT,
                    currentUT, loopUnits, out bool renderHidden);
                if (renderHidden)
                {
                    summary.LoopMemberHidden++;
                    EmitMarkerDecision(MapRenderTrace.MarkerOutcome.SkippedLoopHidden,
                        decisionEffUT: effUT);
                    continue;
                }

                // Tracer: surface the decision disjuncts when a proto ghost vessel exists (the only
                // case ShouldDrawNonProtoMarkerForGhost is consulted). Behavior-identical to the
                // bare predicate ClassifyAtmosphericMarkerSkip already calls; this only reads them out.
                if (traceOn && GhostMapPresence.HasGhostVesselForRecording(i))
                {
                    uint ghostPidTrace = GhostMapPresence.GetGhostVesselPidForRecording(i);
                    if (ghostPidTrace != 0)
                        decShouldDraw = GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(
                            ghostPidTrace, out decDirectorTraced,
                            out decPolylineOwning, out decIconSuppressed);
                }

                MapLineGhostHideReason ghostHide = GhostMapPresence.ResolveMapLineGhostHideReasonNow(
                    rec, i, committed, loopUnits, currentUT);
                AtmosphericMarkerSkipReason skipReason =
                    ClassifyAtmosphericMarkerSkip(rec, i, effUT, suppressed, ghostHide);
                if (skipReason != AtmosphericMarkerSkipReason.None)
                {
                    CountAtmosphericMarkerSkip(ref summary, skipReason);
                    // GUI-P1: one line per recording when the playback tick box starts hiding
                    // this marker, not once per TS frame (the aggregate stays in the summary).
                    if (skipReason == AtmosphericMarkerSkipReason.PlaybackDisabled)
                        GhostMapPresence.LogMapPresencePlaybackSuppressedOnChange(
                            "ts-atmospheric-marker", rec.RecordingId, rec.VesselName);
                    // C-1: pass the RAW skip reason so the finer TS taxonomy (folded away by
                    // MapSkipReasonToMarkerOutcome) survives as the tsSkip= field on this ghost's line.
                    EmitMarkerDecision(MapSkipReasonToMarkerOutcome(skipReason), skipReason,
                        decisionEffUT: effUT);
                    continue;
                }

                if (!atmosCachedIndices.ContainsKey(i))
                    atmosCachedIndices[i] = -1;
                int cached = atmosCachedIndices[i];
                bool rodePolyline = false;
                Vector3d worldPos = default(Vector3d);
                TrajectoryPoint sampledPoint = default(TrajectoryPoint);
                string resolveReason = null;
                bool resolved = false;

                // COSMETIC fix (descent icon ride): a descent-SET member's marker rides the SAME re-anchored
                // descent head the descent LINE uses. effUT here is the descentHead from
                // ResolveTrackingStationSampleUT, and the polyline primary pass heads its descent legs off the
                // same ResolveTrackingStationSampleFrame, so anchoring to the DRAWN polyline FIRST keeps the icon
                // glued to the descent curve all the way to the landing. The body-fixed resolve at the descent
                // head can pin off the gap-filled below-surface chord or bracket-miss (the icon vanishing / not
                // following the descent down - the symptom this fixes), so for descent-set members try the ride
                // first; only fall through to the unchanged body-fixed-first chain when the leg has not drawn
                // this frame. Overlap descent members never reach here (the per-instance overlap branch above
                // already rides + continues), so this is the non-overlap gap.
                //
                // GENERALIZED to every polyline-OWNED phase (2026-07-03 Duna One escape-burn icon offset,
                // aligning TS with the flight map's ordering - ParsekFlightMapMarkers.DrawMapMarkers rides FIRST whenever
                // the polyline owns the phase): a CONIC-ANCHORED leg (TryAnchorLegToConicSeam) is drawn
                // ROTATED off the raw body-fixed track (the live burn leg drew at rotAngle=1.7deg, ~27km),
                // so the body-fixed-first resolve painted the marker OFF the visible line while the proto
                // icon was suppressed - the ghost's only indicator sat away from its own trajectory. Riding
                // first fixes the anchored case; for NON-anchored owned legs the ridden position lies on
                // the same per-frame drawn body-fixed points the resolve computes (visually identical -
                // a chord point ON the drawn line rather than the independent body-fixed re-resolve). The
                // ride self-gates on the leg having drawn this frame OR TryAnchorMarkerToPolyline's brief
                // bounded HeldLastGood hold (a recently-drawn leg's last on-line position, <=8 frames /
                // 5 s of head UT - the same hold the flight map and the descent ride already use), so
                // un-owned / never-recently-drawn phases keep the body-fixed-first chain byte-identically.
                bool isDescentSetMember =
                    Parsek.Display.GhostTrajectoryPolylineRenderer.IsDescentTriggerMember(i, loopUnits);
                bool polylineOwnsMarkerPhase =
                    Parsek.Display.GhostTrajectoryPolylineRenderer.IsRenderingNonOrbitalLeg(rec.RecordingId);
                if ((isDescentSetMember || polylineOwnsMarkerPhase)
                    && Parsek.Display.GhostTrajectoryPolylineRenderer.TryAnchorMarkerToPolyline(
                        rec.RecordingId, effUT, out Vector3 descentRiddenPos))
                {
                    worldPos = descentRiddenPos;
                    rodePolyline = true;
                    resolved = true;
                }

                // M4b: derotate body-fixed marker sampling by the member's per-launch shift
                // (0 for non-members / knob-less schedules).
                double tsBodyFixedShift =
                    GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                        i, currentUT, effUT, loopUnits);
                if (!resolved)
                {
                    resolved = TryResolveRecordingWorldPosition(
                        GhostPlaybackLogic.DrawnRecording(loopUnits, i, rec, currentUT, headUT: effUT),
                        i,
                        effUT,
                        ref cached,
                        out worldPos,
                        out _,
                        out sampledPoint,
                        out resolveReason,
                        out GhostMapPlacementResolver.PlacementRefusal tsRefusal,
                        tsBodyFixedShift,
                        GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            i, currentUT, effUT, committed, loopUnits, markerLoopTurnBackCache),
                        GhostMapPresence.AimedOrbitAt(i, rec, effUT, currentUT, loopUnits));
                    if (resolved)
                    {
                        atmosCachedIndices[i] = cached;
                    }
                    else if (GhostMapPlacementResolver.ShouldRidePolylineOnRefusal(
                            tsRefusal, polylineOwnsPhase: true)
                        && Parsek.Display.GhostTrajectoryPolylineRenderer.TryAnchorMarkerToPolyline(
                            rec.RecordingId, effUT, out Vector3 riddenWorldPos))
                    {
                        // Playtest-12 follow-up (icon vanished on the gap-filled landing chord): the
                        // recording-side resolver has nothing to bracket inside a FRAMELESS recorded span
                        // (the OrbitalCheckpoint section under the below-surface descent), but the POLYLINE
                        // is drawing that span - including the conic gap-fill points, which live only in
                        // the renderer's leg cache. RIDE the drawn line (the same contract the flight-map
                        // marker and the TS overlap-instance markers use) so the icon stays on the curve
                        // instead of vanishing. The ride self-gates on the leg having drawn this frame
                        // (or the short HeldLastGood pan-hold of a recently-on-line position), so this can
                        // never paint a marker for an undrawn phase.
                        worldPos = riddenWorldPos;
                        rodePolyline = true;
                        resolved = true;
                    }
                }
                if (!resolved)
                {
                    if (resolveReason == "body-missing")
                        summary.MissingBody++;
                    else
                        summary.BracketMiss++;
                    EmitMarkerDecision(MapRenderTrace.MarkerOutcome.SkippedPositionFail,
                        decisionEffUT: effUT);
                    continue;
                }

                VesselType vtype = ResolveVesselTypeWithFallback(committed, rec);
                Color markerColor = MapMarkerRenderer.GetColorForType(vtype);
                int recordingIndex = i;
                Recording markerRecording = rec;
                Vector3d drawnPos = worldPos;
                bool onLiveClock = IsMarkerOnLiveClock(effUT, currentUT);
                // The camera goes on following a marker the map filter hides, as it does a filtered ship.
                FollowDrawnMarker(rec.RecordingId, drawnPos);
                if (GhostMapFilter.Hides(GhostMapPresence.GetGhostVesselPidForRecording(i), rec, vtype))
                {
                    summary.MapFilterHidden++;
                    EmitMarkerDecision(MapRenderTrace.MarkerOutcome.SkippedMapFilter,
                        decisionEffUT: effUT);
                    continue;
                }
                MapMarkerRenderer.DrawMarker(
                    drawnPos,
                    rec.RecordingId,
                    rec.VesselName ?? "(unknown)",
                    markerColor,
                    vtype,
                    context => OnAtmosphericMarkerClicked(
                        recordingIndex, markerRecording, markerRecording.RecordingId,
                        drawnPos, onLiveClock, context));
                summary.Drawn++;

                // Tracer: the atmospheric (non-proto) marker drew.
                EmitMarkerDecision(MapRenderTrace.MarkerOutcome.DrawnNonProto,
                    decisionEffUT: effUT);

                // A ridden marker never resolved a body-fixed sample, so sampledPoint is default - label
                // the position source instead of printing misleading lat=0.00 lon=0.00 alt=0 fields.
                // InvariantCulture on the numeric fields (house hard rule: comma-locale systems otherwise
                // produce broken lat/lon/alt output).
                ParsekLog.VerboseRateLimited(Tag, $"atmosMarker-{i}",
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Drawing atmospheric marker #{0} \"{1}\" terminal={2} {3}rodePolyline={4}",
                        i, rec.VesselName, rec.TerminalStateValue?.ToString() ?? "null",
                        rodePolyline
                            ? "pos=on-line(ridden) "
                            : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "lat={0:F2} lon={1:F2} alt={2:F0} ",
                                sampledPoint.latitude, sampledPoint.longitude, sampledPoint.altitude),
                        rodePolyline));

                // MapRenderTrace IMGUI surface coverage (AtmosphericMarker). Decision-only: this
                // marker draws here in OnGUI, so the position IS the truth (no end-of-frame
                // reconciliation). Gated + rate-limited inside EmitMarker.
                if (MapRenderTrace.IsEnabled)
                    MapRenderTrace.EmitMarker(
                        MapRenderTrace.RenderSurface.AtmosphericMarker, rec.RecordingId,
                        Planetarium.GetUniversalTime(),
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "vessel={0} worldPos={1} {2} terminal={3}",
                            rec.VesselName, worldPos,
                            rodePolyline
                                ? "pos=on-line(ridden)"
                                : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "lat={0:F2} lon={1:F2} alt={2:F0}",
                                    sampledPoint.latitude, sampledPoint.longitude, sampledPoint.altitude),
                            rec.TerminalStateValue?.ToString() ?? "null"));
            }

            LogAtmosphericMarkerSummary(summary);
        }

        internal static bool ShouldProcessAtmosphericMarkerEvent(
            EventType eventType,
            bool pointerOverParsekWindow)
        {
            if (eventType != EventType.Repaint
                && eventType != EventType.MouseDown
                && eventType != EventType.MouseUp)
                return false;

            if (pointerOverParsekWindow
                && (eventType == EventType.MouseDown || eventType == EventType.MouseUp))
                return false;

            return true;
        }

        /// <summary>
        /// Resolve VesselType for a recording. If neither of the recording's snapshots names a type,
        /// searches other recordings of the same vessel (by VesselPersistentId) for a snapshot.
        /// Ensures consistent icon type across chain recordings of the same vessel.
        /// O(n) scan per call — acceptable for small committed recording counts (typically under 30).
        /// </summary>
        private static VesselType ResolveVesselTypeWithFallback(IReadOnlyList<Recording> committed, Recording rec)
        {
            if (GhostMapPresence.TryResolveShownType(rec, out VesselType shown))
                return shown;

            // No snapshot — search for a sibling recording of the same vessel
            uint vpid = rec.VesselPersistentId;
            if (vpid != 0)
            {
                for (int j = 0; j < committed.Count; j++)
                {
                    if (committed[j].VesselPersistentId == vpid && committed[j].VesselSnapshot != null)
                        return GhostMapPresence.ResolveVesselType(committed[j].VesselSnapshot);
                }
            }

            return VesselType.Ship;
        }

        /// <summary>
        /// Pure: should an atmospheric trajectory marker be drawn for this recording?
        /// Returns true if the recording is eligible for trajectory-interpolated icon rendering
        /// (no ProtoVessel ghost, has trajectory data at currentUT, not suppressed by the
        /// current tracking-station chain filter, not in orbit segment).
        /// Deliberately does NOT filter by terminal state — atmospheric markers show the ghost's
        /// flight path during its time window regardless of how the recording ended.
        /// </summary>
        internal static bool ShouldDrawAtmosphericMarker(
            Recording rec, int recordingIndex, double currentUT,
            HashSet<string> suppressedIds)
        {
            return ClassifyAtmosphericMarkerSkip(rec, recordingIndex, currentUT, suppressedIds)
                == AtmosphericMarkerSkipReason.None;
        }

        /// <summary>
        /// Pure: map an <see cref="AtmosphericMarkerSkipReason"/> to the shared
        /// <see cref="MapRenderTrace.MarkerOutcome"/> the marker tracer logs, so the TS marker path
        /// and the flight-map path emit one common outcome vocabulary. <c>None</c> means the marker
        /// will draw (the caller upgrades it to <see cref="MapRenderTrace.MarkerOutcome.DrawnNonProto"/>
        /// after a successful position resolve, or to
        /// <see cref="MapRenderTrace.MarkerOutcome.SkippedPositionFail"/> if the resolve fails).
        /// </summary>
        internal static MapRenderTrace.MarkerOutcome MapSkipReasonToMarkerOutcome(
            AtmosphericMarkerSkipReason skipReason)
        {
            switch (skipReason)
            {
                case AtmosphericMarkerSkipReason.None:
                    // Eligible to draw; the caller finalizes after the position resolve.
                    return MapRenderTrace.MarkerOutcome.DrawnNonProto;
                case AtmosphericMarkerSkipReason.NativeIconActive:
                    return MapRenderTrace.MarkerOutcome.DrawnProtoIcon;
                case AtmosphericMarkerSkipReason.Debris:
                    return MapRenderTrace.MarkerOutcome.SkippedDebris;
                // NullRecording / NoTrajectoryPoints / OutsideTimeRange / SuppressedByChainFilter /
                // OrbitSegmentActive all collapse to "the decision said do not draw this marker".
                default:
                    return MapRenderTrace.MarkerOutcome.SkippedDecisionFalse;
            }
        }

        /// <summary>
        /// C-1: stable lowercase-token name for the FINER <see cref="AtmosphericMarkerSkipReason"/>,
        /// appended verbatim as the optional <c>tsSkip=</c> field on the TS marker-decision line so the
        /// distinct reasons that <see cref="MapSkipReasonToMarkerOutcome"/> folds into a single shared
        /// <see cref="MapRenderTrace.MarkerOutcome"/> survive per-ghost (not just in the aggregate
        /// summary). Pure; unit-testable. <c>None</c> maps to <c>none</c> but the call site omits the
        /// field entirely for <c>None</c>, so this token is only emitted for an actual skip reason.
        /// </summary>
        internal static string AtmosphericMarkerSkipReasonToken(AtmosphericMarkerSkipReason reason)
        {
            switch (reason)
            {
                case AtmosphericMarkerSkipReason.None: return "none";
                case AtmosphericMarkerSkipReason.NativeIconActive: return "native-icon-active";
                case AtmosphericMarkerSkipReason.NullRecording: return "null-recording";
                case AtmosphericMarkerSkipReason.Debris: return "debris";
                case AtmosphericMarkerSkipReason.NoTrajectoryPoints: return "no-trajectory-points";
                case AtmosphericMarkerSkipReason.OutsideTimeRange: return "outside-time-range";
                case AtmosphericMarkerSkipReason.SuppressedByChainFilter: return "suppressed-by-chain-filter";
                case AtmosphericMarkerSkipReason.OrbitSegmentActive: return "orbit-segment-active";
                case AtmosphericMarkerSkipReason.PlaybackDisabled:
                    return GhostMapPresence.TrackingStationGhostSkipPlaybackDisabled;
                case AtmosphericMarkerSkipReason.GhostNotVisible: return "ghost-not-visible";
                default: return "unknown";
            }
        }

        /// <remarks><paramref name="ghostHide"/> is the recording's ghost-visibility answer (todo
        /// MAP-FORWARD-LINE-OF-LIVE-VESSEL, <see cref="GhostMapPresence.ResolveMapLineGhostHideReasonNow"/>):
        /// a ghost the player cannot see draws no marker, as it draws no line. Read after the proto
        /// gate, so a ghost map vessel's own icon keeps its decision (ShouldDrawNonProtoMarkerForGhost
        /// stays a superset of its line hide).</remarks>
        internal static AtmosphericMarkerSkipReason ClassifyAtmosphericMarkerSkip(
            Recording rec, int recordingIndex, double currentUT,
            HashSet<string> suppressedIds, MapLineGhostHideReason ghostHide = MapLineGhostHideReason.None)
        {
            // A ProtoVessel exists but its icon may be suppressed (below atmosphere).
            // When suppressed, the atmospheric marker should still draw. The pid is hoisted so the
            // OrbitSegmentActive veto below can consult the SAME ghost's live icon-suppressed state.
            uint ghostPid = 0;
            if (GhostMapPresence.HasGhostVesselForRecording(recordingIndex))
            {
                ghostPid = GhostMapPresence.GetGhostVesselPidForRecording(recordingIndex);
                // The native proto icon is NOT visible when the marker-draw decision
                // (GhostMapPresence.ShouldDrawNonProtoMarkerForGhost, Phase 8c - the SAME
                // source the flight-map DrawMapMarkers uses) says draw our marker: gate ON
                // the Director's TracedPath decision + polyline-owns (8b.2) are authoritative
                // with the legacy icon-suppressed flag kept as the fallback, gate OFF the
                // legacy IsIconSuppressed || IsPolylineOwningGhostPhase predicate (byte-identical).
                // Otherwise the atmospheric marker must still draw as the sole position indicator
                // (an airless descent would show the polyline with no ghost icon).
                if (ghostPid == 0
                    || !GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(ghostPid))
                    return AtmosphericMarkerSkipReason.NativeIconActive;
            }
            if (rec == null) return AtmosphericMarkerSkipReason.NullRecording;
            // GUI-P1: the per-recording playback tick box is OFF. This marker is the ONE
            // Tracking Station surface that outlives the retired ProtoVessel (the block above
            // only fires while a proto exists), so without this gate an unticked recording
            // still painted its labelled marker over the TS map.
            if (GhostMapPresence.IsMapPresenceHiddenByPlaybackToggle(rec))
                return AtmosphericMarkerSkipReason.PlaybackDisabled;
            if (ghostHide != MapLineGhostHideReason.None)
                return AtmosphericMarkerSkipReason.GhostNotVisible;
            if (rec.IsDebris) return AtmosphericMarkerSkipReason.Debris;
            if (rec.Points == null || rec.Points.Count == 0)
                return AtmosphericMarkerSkipReason.NoTrajectoryPoints;
            // Past the last recorded point the ghost rides its orbit tail (the marker draws there
            // whenever the ghost has no stock icon this frame): inside the tail the marker draws,
            // past the recording's end it does not.
            if (!GhostMapPlacementResolver.IsInsidePlacementSpan(rec, currentUT))
                return AtmosphericMarkerSkipReason.OutsideTimeRange;
            if (suppressedIds != null && suppressedIds.Contains(ShipRowId.Recorded(rec.RecordingId)))
                return AtmosphericMarkerSkipReason.SuppressedByChainFilter;
            // OrbitSegmentActive veto - BYPASSED when the polyline OWNS this recording's current
            // phase (playtest-12 icon fix): ownership means the proto orbit line/icon is hidden (or
            // the proto is destroyed entirely, e.g. the below-surface Duna descent), so the marker is
            // the SOLE position indicator. Without the bypass, a recorded conic covering the current
            // UT - including a BELOW-SURFACE one that draws no arc, or short mid-burn fragments under
            // an owned leg - silently vetoed the marker and the icon vanished on the landing chord
            // and on the escape-burn leg. ALSO bypassed while the ghost's proto icon is SUPPRESSED
            // (the chain member-handoff blank, 2026-07-03 Duna One): at a member boundary the effUT
            // jumps to the next member's clock, whose covering conic re-arms this veto a few frames
            // BEFORE the icon-drive un-suppresses the proto icon (its arc window / coalesce updates on
            // its own pass) - the veto presumed an icon that was still hidden, so NEITHER the icon nor
            // the marker drew (~28 blank frames on the escape-burn -> hyperbola handoff). A suppressed
            // icon cannot produce the duplicate this veto exists to prevent, so it must never fire
            // then. When the polyline does not own the phase AND the icon is live, the veto keeps its
            // original job: no duplicate marker next to a live proto orbit icon. Decision is the pure
            // ShouldVetoMarkerForActiveOrbitSegment (xUnit truth table).
            bool hasCoveringOrbitSegment = rec.HasOrbitSegments
                && TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, currentUT).HasValue;
            if (ShouldVetoMarkerForActiveOrbitSegment(
                    hasCoveringOrbitSegment: hasCoveringOrbitSegment,
                    polylineOwnsPhase: Parsek.Display.GhostTrajectoryPolylineRenderer
                        .IsRenderingNonOrbitalLeg(rec.RecordingId),
                    iconSuppressed: ghostPid != 0 && GhostMapPresence.IsIconSuppressed(ghostPid),
                    // Only read when a conic covers: a recording the presence gate refuses (a
                    // recovery, a boarding) never gets a proto icon, so the marker is its only
                    // one. Since map icons step 9 a crash or a landing has one for its life.
                    protoIconPossible: !hasCoveringOrbitSegment
                        || GhostMapPresence.IsTerminalStateEligibleForGhostProtoPresence(
                            GhostMapPresence.ResolveGhostProtoPresenceTerminal(rec))))
                return AtmosphericMarkerSkipReason.OrbitSegmentActive;
            return AtmosphericMarkerSkipReason.None;
        }

        /// <summary>
        /// Pure core of the OrbitSegmentActive marker veto: the veto's ONLY job is preventing a
        /// duplicate marker NEXT TO a live proto orbit icon, so it fires only when a recorded conic
        /// covers the current UT AND the proto icon can actually represent the ghost - i.e. the
        /// polyline does NOT own the phase (ownership hides the icon) AND the icon is NOT suppressed
        /// (a suppressed icon draws nothing; vetoing the marker then leaves the ghost BLANK - the
        /// member-handoff gap where the next member's conic covers the new effUT a few frames before
        /// the icon-drive un-suppresses) AND the recording can have a proto icon at all
        /// (<paramref name="protoIconPossible"/> false for a recording the map-presence terminal
        /// gate refuses, e.g. a flight ending in a recovery: vetoing its marker would leave the
        /// Tracking Station showing no icon for the whole recorded coast). internal + pure for the xUnit
        /// truth table.
        /// </summary>
        internal static bool ShouldVetoMarkerForActiveOrbitSegment(
            bool hasCoveringOrbitSegment, bool polylineOwnsPhase, bool iconSuppressed,
            bool protoIconPossible)
        {
            return hasCoveringOrbitSegment && !polylineOwnsPhase && !iconSuppressed
                && protoIconPossible;
        }

        private void OnCommittedRecordingRemoving(int index, Recording removed)
        {
            GhostMapPresence.HandleCommittedRecordingRemoving(index);
        }

        private void OnCommittedRecordingRemoved(int index, Recording removed, Recording absorbedInto)
        {
            GhostMapPresence.ReindexPresenceAfterDelete(index);
            atmosCachedIndices.Clear();
            nextLifecycleCheckTime = 0f;
        }

        private void OnCommittedRecordingInserted(int index)
        {
            GhostMapPresence.ReindexPresenceAfterInsert(index);
            atmosCachedIndices.Clear();
            nextLifecycleCheckTime = 0f;
        }

        /// <summary>
        /// GUI-P1: the per-recording playback tick box flipped while the Tracking Station is
        /// open. The atmospheric-marker pass already re-derives every frame, but the PROTO
        /// lifecycle (icon + orbit line + the stock TS row) runs on a 0.25 s tick, so force
        /// the next tick NOW - the same treatment a committed-list mutation gets - and the
        /// row comes back on the next frame instead of up to a quarter second later.
        /// </summary>
        private void OnRecordingPlaybackEnabledChanged(Recording rec, bool enabled)
        {
            nextLifecycleCheckTime = 0f;
            ParsekLog.Verbose(Tag,
                "Playback tick box changed for rec="
                    + (rec?.RecordingId ?? "(null)")
                    + " enabled=" + enabled
                    + " - forcing the map-presence lifecycle tick this frame");
        }

        void OnDestroy()
        {
            if (inertForGameMode)
                return; // nothing was built or subscribed (S9 game-mode gate)
            PlannedLoops.Clear();
            if (ghostCommNet != null)
            {
                ghostCommNet.Shutdown("ParsekTrackingStation destroyed");
                ghostCommNet = null;
            }
            RecordingStore.CommittedRecordingRemoving -= OnCommittedRecordingRemoving;
            RecordingStore.CommittedRecordingRemoved -= OnCommittedRecordingRemoved;
            RecordingStore.CommittedRecordingInserted -= OnCommittedRecordingInserted;
            RecordingStore.RecordingPlaybackEnabledChanged -= OnRecordingPlaybackEnabledChanged;
            DismissCurrentGhostPopup("tracking-station-cleanup");
            DestroyAtmosphericFocusTarget("tracking-station-cleanup");
            GhostTrackingStationSelection.ClearSelectedGhost("tracking-station-cleanup");
            rivalLane?.Dispose(sceneEnds: true);
            rivalLane = null;
            GhostMapPresence.RemoveAllGhostVessels("tracking-station-cleanup", sceneTeardown: true);
            // Clear ghost-icon sticky state and force atlas re-init when leaving TS.
            // Flight scene's own OnSceneChangeRequested hook runs too, but this
            // addon is the only always-present TS listener — keep it defensive.
            MapMarkerRenderer.ResetForSceneChange();
            ParsekLog.Info(Tag, "ParsekTrackingStation destroyed");
        }

        private bool OnAtmosphericMarkerClicked(
            int recordingIndex,
            Recording recording,
            string markerKey,
            Vector3d drawnPos,
            bool onLiveClock,
            MapMarkerRenderer.MarkerClickContext context,
            long loopCopyCycle = -1)
        {
            if (recording == null)
                return false;

            GhostTrackingStationSelection.SelectRecordingMarker(
                recordingIndex,
                recording,
                "atmospheric marker",
                loopCopyCycle);
            LockStockActionsForAtmosphericGhostSelection("atmospheric marker");
            if (GhostTrackingStationSelection.HasSelectedGhost)
                FocusSelectedGhost(
                    GhostTrackingStationSelection.SelectedGhost, markerKey, drawnPos, onLiveClock);
            ParsekLog.Info(Tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Atmospheric marker selected: recIndex={0} recId={1} label={2} button={3} screen=({4:F0},{5:F0})",
                    recordingIndex,
                    recording.RecordingId ?? "(none)",
                    recording.VesselName ?? "(unknown)",
                    context.Button,
                    context.ScreenPosition.x,
                    context.ScreenPosition.y));
            return true;
        }

        /// <summary>
        /// Slice (iii) TS port: draw ONE per-instance overlap marker for a single live overlap cycle at its
        /// own playback head UT (<paramref name="headUT"/> = <c>ComputeOverlapCyclePlaybackUT(cycle)</c>),
        /// riding the SINGLE shared polyline keyed by RecordingId in the tracking station, or at the copy's
        /// own recorded place where that line is not drawn. Returns true when a marker drew, false when the
        /// instance was skipped (head out-of-window, neither a drawn line nor a recorded place, or the cycle
        /// is currently represented by a live non-suppressed proto icon). TS-local analogue of
        /// the flight <c>ParsekFlightMapMarkers.DrawOneOverlapInstanceMarker</c> using TS primitives (the TS resolver +
        /// the world-pos <see cref="MapMarkerRenderer.DrawMarker"/> overload + the TS click handler).
        ///
        /// Orbital no-double-marker rule: for an ORBITAL overlap recording slice (i) creates N ProtoVessels
        /// with orbit icons. If this cycle has a live instance proto AND its icon is NOT suppressed, the
        /// proto icon already draws the cycle - skip the polyline marker. Otherwise (pid 0: pure-suborbital
        /// or pre-materialize, OR the icon is suppressed for a non-orbital phase) the polyline marker is the
        /// sole indicator - draw it.
        ///
        /// Position contract mirrors the TS single-marker tail: resolve the body-fixed head via
        /// <see cref="TryResolveRecordingWorldPosition"/> at the per-cycle headUT (NOT the span-clock
        /// effUT), skip on failure, then <c>PlaceOverlapCopyMarker</c> - the on-line position when the
        /// shared line is drawn at this head, else the resolved head itself, where
        /// <see cref="GhostMapPresence.MayMarkOverlapCopyOffLine"/> allows it. The per-instance marker key
        /// is <c>recId + "#" + cycle</c> so hover/sticky state is independent across instances; the visible label is the shared mission name for all N (they ARE the same mission).
        /// The click handler is the SAME <see cref="OnAtmosphericMarkerClicked"/> the single TS marker wires,
        /// so per-instance markers stay clickable (a TS nuance: flight markers are not clickable).
        /// </summary>
        private bool DrawOneTsOverlapInstanceMarker(
            int recordingIndex, IReadOnlyList<Recording> committed, Recording rec,
            double headUT, long cycle, double currentUT)
        {
            if (rec == null || committed == null
                || recordingIndex < 0 || recordingIndex >= committed.Count)
                return false;

            // Orbital no-double-marker join: if a live, non-suppressed proto icon already draws this cycle,
            // skip the marker. pid 0 means no proto for the cycle (pure-suborbital or not yet
            // materialized) -> draw the marker.
            uint instancePid = GhostMapPresence.TryGetOverlapInstancePidForCycle(recordingIndex, cycle);
            if (instancePid != 0
                && !GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(instancePid))
            {
                // The proto icon owns this cycle this frame — no polyline marker (no double).
                return false;
            }

            // Body-fixed head for the instance at the PER-CYCLE headUT; skip on failure (out-of-window /
            // between legs). A fresh local cache index per call is fine (N <= 20 cycles).
            int cached = -1;
            bool placed = TryResolveRecordingWorldPosition(
                GhostPlaybackLogic.DrawnRecording(cachedLoopUnits, recordingIndex, rec, currentUT, cycle, headUT),
                recordingIndex, headUT, ref cached, out Vector3d worldPos, out _, out _, out _,
                out GhostMapPlacementResolver.PlacementRefusal refusal,
                GhostPlaybackLogic.ResolveCopyMarkerShiftSeconds(recordingIndex, headUT, cachedLoopUnits, currentUT),
                GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    recordingIndex, currentUT, headUT, committed,
                    cachedLoopUnits, markerLoopTurnBackCache),
                GhostMapPresence.AimedOrbitAt(recordingIndex, rec, headUT, currentUT, cachedLoopUnits, cycle));
            if (!placed
                && !GhostMapPlacementResolver.ShouldRidePolylineOnRefusal(refusal, polylineOwnsPhase: true))
                return false;

            // On the SINGLE shared line while it is drawn at this copy's instant, else at the copy's own
            // recorded place (the line follows the recording's one head, not this copy). The ride reason
            // and leg index feed this instance's marker-decision line below.
            var place = Parsek.Display.GhostTrajectoryPolylineRenderer.PlaceOverlapCopyMarker(
                rec.RecordingId, headUT, placed, (Vector3)worldPos,
                GhostMapPresence.MayMarkOverlapCopyOffLine(
                    rec, recordingIndex, instancePid, GhostMapPresence.CachedTrackingStationSuppressedIds,
                    committed, cachedLoopUnits),
                out Vector3 markerPos,
                out MapRenderTrace.MarkerRideReason rideReason, out int rideLegIndex);
            if (place == Parsek.Display.GhostTrajectoryPolylineRenderer.OverlapCopyMarkerPlace.None)
                return false;
            bool onLine = place == Parsek.Display.GhostTrajectoryPolylineRenderer.OverlapCopyMarkerPlace.OnLine;

            // Per-instance key (hover-collision fix): distinct keys, identical labels are fine
            // (MapMarkerRenderer keys hover/sticky on markerKey, not the label).
            string markerKey = string.IsNullOrEmpty(rec.RecordingId)
                ? null
                : rec.RecordingId + "#" + cycle.ToString(CultureInfo.InvariantCulture);
            string label = rec.VesselName ?? "(unknown)";
            VesselType vtype = ResolveVesselTypeWithFallback(committed, rec);
            Color markerColor = MapMarkerRenderer.GetColorForType(vtype);
            int recordingIndexForClick = recordingIndex;
            Recording markerRecording = rec;
            FollowDrawnMarker(markerKey, markerPos);
            if (GhostMapFilter.Hides(instancePid, rec, vtype))
                return false;
            MapMarkerRenderer.DrawMarker(
                markerPos,
                markerKey,
                label,
                markerColor,
                vtype,
                context => OnAtmosphericMarkerClicked(
                    recordingIndexForClick, markerRecording, markerKey,
                    markerPos, false, context, cycle));

            // GAP-1: per-INSTANCE marker-decision line, keyed by the SAME per-instance markerKey
            // (recId#cycle) the EmitMarker call below uses - NOT the bare recordingId. The overlap path
            // runs N instances under ONE recordingId; keying the change-detection signature on the bare
            // recordingId would let the N instances thrash a single signature (false "changed" churn /
            // masking). This is the TS analogue the flight overlap path lacks: the flight branch emits
            // one per-RECORDING decision line with ride=not-attempted, so its ride field cannot
            // represent a specific instance. Here each instance's line carries ITS OWN real ride reason
            // and posSource (polyline, or traj for the recorded place), answering the TS debug
            // question "did this icon ride its line or fall off?" per instance.
            if (MapRenderTrace.IsEnabled && !string.IsNullOrEmpty(markerKey))
                MapRenderTrace.EmitMarkerDecisionOnChange(
                    MapRenderTrace.RenderSurface.AtmosphericMarker, markerKey, headUT,
                    MapRenderTrace.BuildMarkerDecisionSignature(
                        recordingIndex, label,
                        // shouldDraw is true because this instance's marker just drew; polylineOwning
                        // says whether it drew on the shared line or at its own recorded place.
                        directorTracedPathActive: false,
                        polylineOwning: onLine,
                        iconSuppressed: false,
                        shouldDrawNonProto: true,
                        outcome: MapRenderTrace.MarkerOutcome.DrawnNonProto,
                        rideReason: rideReason,
                        legIndex: rideLegIndex,
                        posSource: onLine ? "polyline" : "traj"));

            // Throttle key is per-RECORDING (rec.RecordingId), NOT the per-cycle markerKey: at high
            // time warp the overlap cycle index advances every frame, so a per-cycle key yields a fresh
            // key each frame and defeats VerboseRateLimited (a per-marker flood). The cycle stays in the
            // detail; the per-recording `ts-overlap-instance-markers` summary carries the drawn count.
            if (MapRenderTrace.IsEnabled)
                MapRenderTrace.EmitMarker(
                    MapRenderTrace.RenderSurface.AtmosphericMarker, rec.RecordingId, headUT,
                    string.Format(CultureInfo.InvariantCulture,
                        "vessel={0} cycle={1} markerPos={2} overlapInstance=True place={3}",
                        label, cycle, MapRenderTrace.FormatVector3(markerPos), place));

            return true;
        }

        private static void LockStockActionsForAtmosphericGhostSelection(string source)
        {
            SpaceTracking tracking = FindObjectOfType<SpaceTracking>();
            if (tracking == null)
            {
                ParsekLog.Warn(Tag,
                    "Atmospheric marker ghost selection could not lock stock actions: SpaceTracking instance not found");
                return;
            }

            bool cleared = GhostTrackingStationSelection.TryClearSelectedVessel(
                tracking,
                out object previousSelection,
                out string clearError);
            if (!string.IsNullOrEmpty(clearError))
                ParsekLog.Warn(Tag,
                    "Atmospheric marker ghost selection failed to clear stock selection: " + clearError);

            GhostTrackingStationSelection.DisableStockActionButtons(
                tracking,
                out bool flyDisabled,
                out bool deleteDisabled,
                out bool recoverDisabled);
            ParsekLog.Info(Tag,
                FormatAtmosphericMarkerStockActionLockLine(
                    cleared,
                    previousSelection != null,
                    flyDisabled,
                    deleteDisabled,
                    recoverDisabled,
                    clearError,
                    source));
        }

        internal static string FormatAtmosphericMarkerStockActionLockLine(
            bool clearedSelection,
            bool hadPreviousSelection,
            bool flyDisabled,
            bool deleteDisabled,
            bool recoverDisabled,
            string clearError,
            string source)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "Atmospheric marker ghost selection locked stock actions: clearedSelection={0} hadPreviousSelection={1} flyDisabled={2} deleteDisabled={3} recoverDisabled={4} clearError={5} source={6}",
                clearedSelection,
                hadPreviousSelection,
                flyDisabled,
                deleteDisabled,
                recoverDisabled,
                string.IsNullOrEmpty(clearError) ? "(none)" : clearError,
                source ?? "(unknown)");
        }

        private void UpdateSelectedGhostPopup()
        {
            if (PauseMenuGate.IsPauseMenuOpen())
            {
                DismissCurrentGhostPopup("pause-menu-open");
                return;
            }

            if (!GhostTrackingStationSelection.HasSelectedGhost)
            {
                DismissCurrentGhostPopup("ghost-selection-cleared");
                return;
            }

            if (WasGhostPopupClosedByStock(currentGhostPopupKey, ghostPopup.IsOpen))
            {
                ParsekLog.Info(Tag, "Tracking Station ghost popup closed with Esc: selection cleared");
                DismissCurrentGhostPopup("closed-by-escape", clearSelection: true);
                return;
            }

            TrackingStationGhostSelectionInfo selection = GhostTrackingStationSelection.SelectedGhost;
            if (GhostTrackingStationSelection.TryResolveRecording(
                    selection,
                    out Recording selectedRecording,
                    out _)
                && GhostMapPresence.IsTrackingStationRecordingAlreadyMaterialized(selectedRecording))
            {
                DismissCurrentGhostPopup("selected-recording-spawned");
                GhostTrackingStationSelection.ClearSelectedGhost("selected-recording-spawned");
                return;
            }

            double currentUT = ghostActionCurrentUT;
            if (!ShouldOpenSelectedGhostPopup(selection))
            {
                DismissCurrentGhostPopup("ghost-selection-focus-only");
                return;
            }

            // The key carries it, so a popup left open while the first run turns into the first
            // replay is reopened with its button greyed.
            bool loopReplay = IsLoopReplaySelection(selection, currentUT);
            string key = BuildGhostPopupKey(selection, currentUT, loopReplay);
            if (!ghostPopup.IsOpen || currentGhostPopupKey != key)
            {
                DismissCurrentGhostPopup("opening-new-ghost-popup");
                OpenSelectedGhostPopup(selection, key, loopReplay);
            }

            CheckGhostPopupOutsideClick();
        }

        /// <summary>
        /// Pure: the popup this window opened is gone and nothing here closed it (every close of
        /// ours clears the key first), so stock closed it: the player pressed Esc.
        /// </summary>
        internal static bool WasGhostPopupClosedByStock(string openPopupKey, bool popupOpen)
            => openPopupKey != null && !popupOpen;

        internal static bool ShouldOpenSelectedGhostPopup(TrackingStationGhostSelectionInfo selection)
        {
            // A ship held back for a later flight has no recording: the popup would name none and offer nothing.
            return selection.ShowPopup && selection.HasRecording;
        }

        /// <summary>True while the ghost popup is open for the ghost vessel <paramref name="ghostPid"/>.</summary>
        internal bool IsGhostPopupOpenForGhost(uint ghostPid)
        {
            return ghostPopup.IsOpen && IsGhostPopupKeyForGhost(currentGhostPopupKey, ghostPid);
        }

        /// <summary>Pure: whether a popup key (<c>ghost:&lt;pid&gt;:&lt;phase&gt;</c>) names <paramref name="ghostPid"/>.</summary>
        internal static bool IsGhostPopupKeyForGhost(string key, uint ghostPid)
        {
            if (string.IsNullOrEmpty(key) || ghostPid == 0)
                return false;
            string prefix = "ghost:" + ghostPid.ToString(CultureInfo.InvariantCulture) + ":";
            return key.StartsWith(prefix, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether the selected ghost is a loop replay now (a looped mission's or supply route's
        /// copy, or a Recordings-tab loop past its first run), which never becomes a real vessel.
        /// </summary>
        internal bool IsLoopReplaySelection(TrackingStationGhostSelectionInfo selection, double currentUT)
        {
            if (!selection.HasRecording
                || !GhostTrackingStationSelection.TryResolveRecording(selection, out _, out int index))
                return false;
            long copyCycle = GhostMapPresence.TryGetOverlapCycleForPid(selection.GhostPid, out _, out long cycle)
                ? cycle
                : selection.LoopCopyCycle;
            // A further ship of a looped flight is a replay whatever its own clock says.
            return PlaybackRows.IsShipRow(index) || GhostPlaybackLogic.IsLoopReplay(
                index,
                PlaybackRows.All,
                cachedLoopUnits,
                GhostPlaybackLogic.ResolveGlobalAutoLoopIntervalSeconds(),
                currentUT,
                copyCycle);
        }

        internal static string BuildGhostPopupKey(
            TrackingStationGhostSelectionInfo selection,
            double currentUT,
            bool loopReplay)
        {
            string phase = BuildGhostPopupStatusPhase(selection, currentUT, loopReplay);
            if (selection.GhostPid != 0)
            {
                return "ghost:"
                    + selection.GhostPid.ToString(CultureInfo.InvariantCulture)
                    + ":"
                    + phase;
            }

            // Copies of one recording share its id, and only the first may offer Warp to Spawn.
            return "recording:" + (selection.RecordingId ?? "(none)")
                + (selection.LoopCopyCycle >= 0
                    ? "#" + selection.LoopCopyCycle.ToString(CultureInfo.InvariantCulture)
                    : string.Empty)
                + ":" + phase;
        }

        internal static string BuildGhostPopupStatusPhase(
            TrackingStationGhostSelectionInfo selection,
            double currentUT,
            bool loopReplay = false)
        {
            if (!selection.HasRecording)
                return "no-recording";
            if (selection.VesselSpawned || selection.SpawnedVesselPersistentId != 0)
                return "spawned";
            if (loopReplay)
                return "loop-replay";
            if (double.IsNaN(selection.EndUT) || double.IsInfinity(selection.EndUT))
                return "unknown-end";

            return currentUT < selection.EndUT
                ? "before-end"
                : "endpoint";
        }

        private void OpenSelectedGhostPopup(
            TrackingStationGhostSelectionInfo selection,
            string key,
            bool loopReplay)
        {
            double currentUT = ghostActionCurrentUT;
            Vessel vessel = FindGhostVessel(selection.GhostPid);
            TrackingStationGhostActionContext context =
                GhostTrackingStationSelection.BuildActionContext(
                    selection,
                    hasGhostVessel: vessel != null,
                    canFocus: false,
                    canSetTarget: false,
                    currentUT: currentUT,
                    chains: ghostActionChains,
                    loopReplay: loopReplay);
            TrackingStationGhostActionState[] actions =
                TrackingStationGhostActionPresentation.BuildActionStates(context);
            TrackingStationGhostActionState materialize =
                FindAction(actions, TrackingStationGhostActionKind.Materialize);

            // The press asks nothing, so the popup says before it which ships the jump loses.
            string losses = materialize.Enabled && context.MaterializeFastForwardEligible
                ? TimeJumpManager.LossHoverBeforeJump(JumpAlarmStop.Preview(currentUT, selection.EndUT).UT)
                : null;

            // KSP dismisses DialogGUIButton after the handler returns. Clear our
            // popup reference first so lifecycle code does not touch a stale dialog.
            var options = new DialogGUIBase[]
            {
                new DialogGUIButton(
                    () => BuildMaterializeButtonLabel(
                        materialize.Label,
                        selection,
                        context,
                        Planetarium.GetUniversalTime()),
                    () =>
                    {
                        ghostPopup.ForgetDismissedByButton();
                        currentGhostPopupKey = null;
                        MaterializeSelectedGhost(selection, Planetarium.GetUniversalTime());
                    },
                    () => materialize.Enabled,
                    160f,
                    30f,
                    true,
                    (DialogGUIBase[])null)
            };

            ghostPopup.Show(
                new MultiOptionDialog(
                    GhostPopupDialogName,
                    BuildGhostPopupText(selection, currentUT, loopReplay, losses),
                    "Ghost",
                    HighLogic.UISkin,
                    GhostPopupWidth,
                    options));
            currentGhostPopupKey = key;
            ParsekLog.Verbose(Tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Tracking Station ghost popup opened: key={0} ghostPid={1} recId={2} warpToSpawn={3} loopReplay={4} losses='{5}'",
                    key ?? "(none)",
                    selection.GhostPid,
                    selection.RecordingId ?? "(none)",
                    materialize.Enabled,
                    loopReplay,
                    losses ?? string.Empty));
        }

        private void DismissCurrentGhostPopup(string reason, bool clearSelection = false)
        {
            if (ghostPopup.Dismiss())
            {
                ParsekLog.Verbose(Tag,
                    "Tracking Station ghost popup dismissed: reason=" + (reason ?? "(none)"));
            }
            currentGhostPopupKey = null;

            if (clearSelection)
                GhostTrackingStationSelection.ClearSelectedGhost(reason);
        }

        private void CheckGhostPopupOutsideClick()
        {
            switch (ghostPopup.PollOutsideClick())
            {
                case GhostMarkerPopup.OutsideClickResult.InsideIgnored:
                    ParsekLog.Verbose(Tag,
                        "Tracking Station ghost popup click ignored: inside-popup");
                    return;
                case GhostMarkerPopup.OutsideClickResult.Dismiss:
                    DismissCurrentGhostPopup("outside-click", clearSelection: true);
                    return;
            }
        }

        private static TrackingStationGhostActionState FindAction(
            TrackingStationGhostActionState[] actions,
            TrackingStationGhostActionKind kind)
        {
            for (int i = 0; i < actions.Length; i++)
                if (actions[i].Kind == kind)
                    return actions[i];

            return new TrackingStationGhostActionState(
                kind,
                kind.ToString(),
                TrackingStationGhostActionSafety.BlockedOnGhost,
                false,
                "Action unavailable.");
        }

        internal static string BuildGhostPopupText(
            TrackingStationGhostSelectionInfo selection,
            double currentUT,
            bool loopReplay = false,
            string losses = null)
        {
            string vesselName = GhostMarkerPopup.FormatVesselName(selection.VesselName);
            string recordingStatus = BuildGhostPopupRecordingStatus(selection, currentUT, loopReplay);
            // A crash the ship flew on from is not its ending, and a row like that names none.
            string endState = selection.EndingWasFlownPast
                ? string.Empty
                : "\nEnd state: " + (selection.TerminalState.HasValue
                    ? selection.TerminalState.Value.ToString()
                    : "(unknown)");

            return string.Format(
                CultureInfo.InvariantCulture,
                "Name: {0}\nRecording: {1}{2}{3}",
                vesselName,
                recordingStatus,
                endState,
                string.IsNullOrEmpty(losses) ? string.Empty : "\n" + losses);
        }

        internal static string BuildMaterializeButtonLabel(
            string baseLabel,
            TrackingStationGhostSelectionInfo selection,
            TrackingStationGhostActionContext actionContext,
            double currentUT)
        {
            if (!actionContext.MaterializeFastForwardEligible)
                return string.IsNullOrEmpty(baseLabel) ? "Warp to Spawn" : baseLabel;

            double remaining = selection.EndUT - currentUT;
            if (!(remaining > 0.0))
                return string.IsNullOrEmpty(baseLabel) ? "Warp to Spawn" : baseLabel;

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} ({1})",
                string.IsNullOrEmpty(baseLabel) ? "Warp to Spawn" : baseLabel,
                ParsekTimeFormat.FormatDuration(remaining));
        }

        private static string BuildGhostPopupRecordingStatus(
            TrackingStationGhostSelectionInfo selection,
            double currentUT,
            bool loopReplay)
        {
            if (!selection.HasRecording)
                return "unavailable";
            if (selection.VesselSpawned || selection.SpawnedVesselPersistentId != 0)
                return "spawned";
            if (loopReplay)
                return "looped replay";
            if (double.IsNaN(selection.EndUT))
                return "unknown";

            double remaining = selection.EndUT - currentUT;
            return remaining > 0.0
                ? "before endpoint"
                : "endpoint reached";
        }

        private void FocusSelectedGhost(
            TrackingStationGhostSelectionInfo selection,
            string markerKey,
            Vector3d drawnPos,
            bool onLiveClock)
        {
            Vessel vessel = FindGhostVessel(selection.GhostPid);
            if (vessel != null && PlanetariumCamera.fetch != null && vessel.mapObject != null)
            {
                DestroyAtmosphericFocusTarget("proto-ghost-focused");
                PlanetariumCamera.fetch.SetTarget(vessel.mapObject);
                ParsekLog.Info(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Focused Tracking Station ghost '{0}' pid={1}",
                        vessel.vesselName,
                        vessel.persistentId));
                return;
            }

            if (TryFocusAtmosphericGhost(selection, markerKey, drawnPos, onLiveClock))
                return;

            ParsekLog.Warn(Tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Focus selected ghost failed: ghostPid={0} recId={1} vessel={2} camera={3} mapObj={4}",
                    selection.GhostPid,
                    selection.RecordingId ?? "(none)",
                    vessel != null,
                    PlanetariumCamera.fetch != null,
                    vessel != null && vessel.mapObject != null));
        }

        /// <summary>
        /// Points the camera at the clicked plain marker. <paramref name="drawnPos"/> is where the
        /// marker was drawn: a replayed flight's marker is drawn at its replay time, so asking the
        /// recording for its place at the live time finds nothing outside the original flight.
        /// </summary>
        private bool TryFocusAtmosphericGhost(
            TrackingStationGhostSelectionInfo selection,
            string markerKey,
            Vector3d drawnPos,
            bool onLiveClock)
        {
            if (PlanetariumCamera.fetch == null || !selection.HasRecording)
                return false;

            CelestialBody body = FlightGlobals.getMainBody(drawnPos);
            if (atmosphericFocusTarget == null
                || atmosphericFocusRecordingId != selection.RecordingId)
            {
                DestroyAtmosphericFocusTarget("new-atmospheric-focus");
                string targetName = GhostMapPresence.ComposeGhostVesselName(selection.VesselName ?? "Ghost", null);
                atmosphericFocusTarget = MapObject.Create(
                    targetName,
                    targetName,
                    body != null ? body.orbit : null,
                    MapObject.ObjectType.Generic);
                atmosphericFocusRecordingId = selection.RecordingId;
                atmosphericFocusNameVersion = DisplayNames.Version;
            }

            atmosphericFocusCachedIndex = -1;
            atmosphericFocusMarkerKey = markerKey;
            atmosphericFocusOnLiveClock = onLiveClock;
            HoldAtmosphericFocusAt(body, drawnPos);
            UpdateAtmosphericFocusTransform(atmosphericFocusTarget, drawnPos);
            PlanetariumCamera.fetch.SetTarget(atmosphericFocusTarget);
            ParsekLog.Info(Tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Focused atmospheric Tracking Station ghost '{0}' recId={1} marker={2} body={3} liveClock={4}",
                    selection.VesselName ?? "(ghost)",
                    selection.RecordingId ?? "(none)",
                    markerKey ?? "(none)",
                    body != null ? body.bodyName : "(none)",
                    onLiveClock));
            return true;
        }

        /// <summary>Where the camera target of a clicked plain marker takes its position from.</summary>
        internal enum MarkerFocusSource
        {
            /// <summary>The marker drew this or the last frame: follow its drawn position.</summary>
            DrawnMarker,
            /// <summary>Not drawn, and the marker runs on the live clock: ask the recording at the live time.</summary>
            RecordingAtLiveTime,
            /// <summary>Not drawn, and the marker is a replay: stay where it was last drawn.</summary>
            HoldLastDrawn
        }

        internal static MarkerFocusSource DecideMarkerFocusSource(
            int currentFrame, int lastDrawnFrame, bool onLiveClock)
        {
            if (lastDrawnFrame >= currentFrame - 1)
                return MarkerFocusSource.DrawnMarker;
            return onLiveClock ? MarkerFocusSource.RecordingAtLiveTime : MarkerFocusSource.HoldLastDrawn;
        }

        /// <summary>True when a marker is drawn at the live time, false when it replays another one.</summary>
        internal static bool IsMarkerOnLiveClock(double sampleUT, double currentUT)
        {
            return System.Math.Abs(sampleUT - currentUT) < 1e-3;
        }

        private void HoldAtmosphericFocusAt(CelestialBody body, Vector3d worldPos)
        {
            atmosphericFocusBody = body;
            atmosphericFocusBodyOffset = body != null ? worldPos - body.position : worldPos;
            atmosphericFocusDrawnFrame = Time.frameCount;
        }

        /// <summary>Keeps the camera target on the followed marker as that marker draws.</summary>
        private void FollowDrawnMarker(string markerKey, Vector3d drawnPos)
        {
            if (atmosphericFocusTarget == null
                || string.IsNullOrEmpty(markerKey)
                || !string.Equals(markerKey, atmosphericFocusMarkerKey, System.StringComparison.Ordinal))
                return;

            HoldAtmosphericFocusAt(FlightGlobals.getMainBody(drawnPos), drawnPos);
        }

        private void UpdateAtmosphericFocusTarget()
        {
            if (atmosphericFocusTarget == null
                || string.IsNullOrEmpty(atmosphericFocusRecordingId))
                return;

            if (!GhostMapPresence.TryGetCommittedRecordingById(
                    atmosphericFocusRecordingId,
                    out _,
                    out Recording recording))
            {
                DestroyAtmosphericFocusTarget("focused-recording-missing");
                return;
            }

            if (atmosphericFocusNameVersion != DisplayNames.Version)
            {
                // A rename moved the recording's display name: rename the target in place
                // (recreating it would drop the camera's focus).
                atmosphericFocusNameVersion = DisplayNames.Version;
                string targetName = GhostMapPresence.ComposeGhostVesselName(recording.VesselName, null);
                if (!string.Equals(atmosphericFocusTarget.DisplayName, targetName, System.StringComparison.Ordinal))
                {
                    atmosphericFocusTarget.DisplayName = targetName;
                    atmosphericFocusTarget.name = targetName;
                    ParsekLog.Verbose(Tag, "Atmospheric focus target renamed: recId=" +
                        atmosphericFocusRecordingId + " name='" + targetName + "'");
                }
            }

            if (recording.SpawnedVesselPersistentId != 0)
            {
                if (!FocusSpawnedTrackingStationVessel(
                        recording.SpawnedVesselPersistentId,
                        "atmospheric-focus-spawned",
                        restoreStockSelection: true,
                        warnOnFailure: true,
                        out _))
                {
                    ScheduleMaterializedFocusRetry(
                        recording.SpawnedVesselPersistentId,
                        "atmospheric-focus-spawned");
                }
                DestroyAtmosphericFocusTarget("atmospheric-focus-spawned");
                return;
            }

            MarkerFocusSource focusSource = DecideMarkerFocusSource(
                Time.frameCount, atmosphericFocusDrawnFrame, atmosphericFocusOnLiveClock);
            int cached = atmosphericFocusCachedIndex;
            string reason = "marker-not-drawn";
            if (focusSource == MarkerFocusSource.RecordingAtLiveTime
                && TryResolveRecordingWorldPosition(
                    recording,
                    -1,
                    Planetarium.GetUniversalTime(),
                    ref cached,
                    out Vector3d worldPos,
                    out _,
                    out _,
                    out reason))
            {
                atmosphericFocusCachedIndex = cached;
                UpdateAtmosphericFocusTransform(atmosphericFocusTarget, worldPos);
                return;
            }

            UpdateAtmosphericFocusTransform(
                atmosphericFocusTarget,
                atmosphericFocusBody != null
                    ? atmosphericFocusBody.position + atmosphericFocusBodyOffset
                    : atmosphericFocusBodyOffset);
            if (focusSource == MarkerFocusSource.DrawnMarker)
                return;

            ParsekLog.VerboseRateLimited(Tag,
                "atmospheric-focus-update-failed|" + atmosphericFocusRecordingId,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Atmospheric focus target holds its last drawn place: recId={0} reason={1}",
                    atmosphericFocusRecordingId,
                    reason ?? "(none)"),
                5.0);
        }

        /// <summary>
        /// The plain icon's world position for <paramref name="recording"/> at
        /// <paramref name="currentUT"/>, read from <see cref="GhostMapPlacementResolver"/> (the
        /// rules the flight map marker reads too). <paramref name="reason"/> carries the
        /// refusal (<see cref="GhostMapPlacementResolver.DescribeRefusal"/>) on false.
        /// </summary>
        private bool TryResolveRecordingWorldPosition(
            Recording recording,
            int recordingIndex,
            double currentUT,
            ref int cachedIndex,
            out Vector3d worldPos,
            out CelestialBody body,
            out TrajectoryPoint sampledPoint,
            out string reason)
        {
            return TryResolveRecordingWorldPosition(
                recording, recordingIndex, currentUT, ref cachedIndex,
                out worldPos, out body, out sampledPoint, out reason, out _);
        }

        /// <summary>
        /// <see cref="TryResolveRecordingWorldPosition(Recording,int,double,ref int,out Vector3d,out CelestialBody,out TrajectoryPoint,out string)"/>
        /// with the refusal itself, for the callers that ride the polyline on a refusal
        /// (<see cref="GhostMapPlacementResolver.ShouldRidePolylineOnRefusal"/>).
        /// </summary>
        private bool TryResolveRecordingWorldPosition(
            Recording recording,
            int recordingIndex,
            double currentUT,
            ref int cachedIndex,
            out Vector3d worldPos,
            out CelestialBody body,
            out TrajectoryPoint sampledPoint,
            out string reason,
            out GhostMapPlacementResolver.PlacementRefusal refusal,
            double bodyFixedShiftSeconds = 0.0,
            LoopTurnBack turnBack = default(LoopTurnBack),
            OrbitSegment? aimedOrbit = null)
        {
            bool placed = placementResolver.TryResolve(
                recording, recordingIndex, currentUT, bodyFixedShiftSeconds, ref cachedIndex,
                out GhostMapPlacementResolver.GhostMapPlacement placement, turnBack, aimedOrbit);
            worldPos = placement.WorldPos;
            body = placement.Body;
            sampledPoint = placement.Sampled;
            refusal = placement.Refusal;
            reason = placed ? null : GhostMapPlacementResolver.DescribeRefusal(placement.Refusal);
            return placed;
        }

        private static void UpdateAtmosphericFocusTransform(
            MapObject target,
            Vector3d worldPos)
        {
            if (target == null)
                return;

            Vector3 scaledPos = ScaledSpace.LocalToScaledSpace(worldPos);
            target.transform.position = scaledPos;
            if (target.trf != null)
                target.trf.position = scaledPos;
        }

        private void DestroyAtmosphericFocusTarget(string reason)
        {
            if (atmosphericFocusTarget == null)
                return;

            MapObject target = atmosphericFocusTarget;
            atmosphericFocusTarget = null;
            atmosphericFocusRecordingId = null;
            atmosphericFocusCachedIndex = -1;
            atmosphericFocusMarkerKey = null;
            atmosphericFocusBody = null;
            atmosphericFocusDrawnFrame = int.MinValue;

            try
            {
                PlanetariumCamera camera = PlanetariumCamera.fetch;
                if (camera != null && ReferenceEquals(camera.target, target))
                {
                    MapObject fallback = camera.FindNearestTarget();
                    if (fallback != null && !ReferenceEquals(fallback, target))
                        camera.SetTarget(fallback);
                }
                target.Terminate();
                ParsekLog.Verbose(Tag,
                    "Destroyed atmospheric ghost focus target: reason=" + (reason ?? "(none)"));
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Destroy atmospheric ghost focus target failed: reason={0} {1}: {2}",
                        reason ?? "(none)",
                        ex.GetType().Name,
                        ex.Message));
            }
        }

        private void MaterializeSelectedGhost(
            TrackingStationGhostSelectionInfo selection,
            double currentUT)
        {
            var committed = RecordingStore.CommittedRecordings;
            if (committed == null
                || string.IsNullOrEmpty(selection.RecordingId)
                || !GhostTrackingStationSelection.TryResolveRecording(
                    selection,
                    out Recording recording,
                    out _))
            {
                ParsekLog.Warn(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Warp to Spawn selected ghost failed: missing recording for ghostPid={0} recId={1}",
                        selection.GhostPid,
                        selection.RecordingId ?? "(none)"));
                return;
            }

            // The popup button was greyed or live at its opening; the loop may have started since.
            if (IsLoopReplaySelection(selection, currentUT))
            {
                ParsekLog.Info(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Warp to Spawn refused: ghostPid={0} recId={1} is a looped replay, which never becomes a real vessel",
                        selection.GhostPid,
                        selection.RecordingId ?? "(none)"));
                GhostTrackingStationSelection.ClearSelectedGhost("spawn loop replay");
                return;
            }

            if (currentUT < recording.EndUT)
            {
                var endpointMaterialize =
                    GhostTrackingStationSelection.EvaluateMaterializeAtEndpoint(recording);
                if (!endpointMaterialize.needsSpawn)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Warp to Spawn fast-forward refused: recId={0} fromUT={1:F1} endpointUT={2:F1} reason={3}",
                            recording.RecordingId ?? "(none)",
                            currentUT,
                            recording.EndUT,
                            endpointMaterialize.reason ?? "(none)"));
                    ParsekLog.ScreenMessage(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Cannot warp to spawn \"{0}\": {1}",
                            recording.VesselName ?? "ghost",
                            endpointMaterialize.reason ?? "endpoint blocked"),
                        4f);
                    GhostTrackingStationSelection.ClearSelectedGhost("spawn endpoint ineligible");
                    return;
                }

                JumpEnd end = JumpAlarmStop.ForJump("Warp to Spawn", currentUT, recording.EndUT);
                // The ghost stays selected: the ship is not real yet, and the next press goes on.
                if (end.AlarmDueNow)
                    return;
                double jumpDelta = end.UT - currentUT;
                ParsekLog.Info(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Warp to Spawn fast-forward requested: recId={0} fromUT={1:F1} endpointUT={2:F1} delta={3:F1}s",
                        recording.RecordingId ?? "(none)",
                        currentUT,
                        recording.EndUT,
                        jumpDelta));
                TimeJumpManager.ExecuteForwardJump(end.UT);
                if (end.StopsAtAlarm)
                {
                    JumpAlarmStop.AnnounceStop(end, currentUT);
                    return;
                }
                ParsekLog.ScreenMessage(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Warped to spawn \"{0}\" ({1})",
                        recording.VesselName ?? "ghost",
                        ParsekTimeFormat.FormatSpanShort(jumpDelta)),
                    3f);
                currentUT = Planetarium.GetUniversalTime();
            }

            bool handled = GhostMapPresence.TryRunTrackingStationSpawnHandoffForRecordingId(
                committed,
                selection.RecordingId,
                currentUT,
                reselectSpawnedVessel: true);
            ParsekLog.Info(Tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Warp to Spawn requested for Tracking Station ghost pid={0} recId={1} ut={2:F1} handled={3}",
                    selection.GhostPid,
                    selection.RecordingId ?? "(none)",
                    currentUT,
                    handled));

            if (handled)
            {
                ParsekLog.Info(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Warp to Spawn handoff forcing immediate Tracking Station lifecycle tick: recId={0}",
                        selection.RecordingId ?? "(none)"));
                GhostMapPresence.UpdateTrackingStationGhostLifecycle(
                    cachedLoopUnits, refreshStockList: false);
                nextLifecycleCheckTime = Time.time + LifecycleCheckIntervalSec;
                GhostMapPresence.TryRefreshLiveTrackingStationVesselList("tracking-station-spawn-handoff");

                if (recording.SpawnedVesselPersistentId != 0)
                {
                    if (!FocusSpawnedTrackingStationVessel(
                            recording.SpawnedVesselPersistentId,
                            "tracking-station-spawn",
                            restoreStockSelection: true,
                            warnOnFailure: true,
                            out _))
                    {
                        ScheduleMaterializedFocusRetry(
                            recording.SpawnedVesselPersistentId,
                            "tracking-station-spawn");
                    }
                }
                DestroyAtmosphericFocusTarget("spawn handoff");
            }

            GhostTrackingStationSelection.ClearSelectedGhost("spawn handoff");
        }

        private void ScheduleMaterializedFocusRetry(uint spawnedPid, string reason)
        {
            if (spawnedPid == 0)
                return;

            pendingMaterializedFocusPid = spawnedPid;
            pendingMaterializedFocusReason = string.IsNullOrEmpty(reason)
                ? "tracking-station-spawn"
                : reason;
            pendingMaterializedFocusDeadlineTime =
                Time.time + MaterializedFocusRetryDurationSec;
            nextMaterializedFocusAttemptTime = Time.time;
            pendingMaterializedFocusAttempts = 0;
            CaptureMaterializedFocusSelectionBaseline(spawnedPid);

            ParsekLog.Info(Tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Scheduled spawned Tracking Station focus retry: pid={0} reason={1} duration={2:F1}s interval={3:F2}s",
                    spawnedPid,
                    pendingMaterializedFocusReason,
                    MaterializedFocusRetryDurationSec,
                    MaterializedFocusRetryIntervalSec));
        }

        private void CaptureMaterializedFocusSelectionBaseline(uint spawnedPid)
        {
            pendingMaterializedFocusBaselineHasSelectedGhost =
                GhostTrackingStationSelection.HasSelectedGhost;
            pendingMaterializedFocusBaselineGhostPid =
                pendingMaterializedFocusBaselineHasSelectedGhost
                    ? GhostTrackingStationSelection.SelectedGhost.GhostPid
                    : 0u;
            pendingMaterializedFocusBaselineRecordingId =
                pendingMaterializedFocusBaselineHasSelectedGhost
                    ? GhostTrackingStationSelection.SelectedGhost.RecordingId
                    : null;
            pendingMaterializedFocusBaselineSelectedPidAvailable = false;
            pendingMaterializedFocusBaselineSelectedPid = 0;

            SpaceTracking tracking = UnityEngine.Object.FindObjectOfType<SpaceTracking>();
            string selectedError = null;
            if (tracking != null
                && GhostTrackingStationSelection.TryGetSelectedVesselPid(
                    tracking,
                    out uint selectedPid,
                    out selectedError))
            {
                pendingMaterializedFocusBaselineSelectedPidAvailable = true;
                pendingMaterializedFocusBaselineSelectedPid = selectedPid;
            }
            else if (tracking != null)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Spawned Tracking Station focus retry baseline stock-selection probe failed: pid={0} error={1}",
                        spawnedPid,
                        selectedError ?? "(none)"));
            }

            ParsekLog.Verbose(Tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Captured spawned Tracking Station focus retry selection baseline: pid={0} ghostSelected={1} ghostPid={2} recId={3} stockAvailable={4} stockPid={5}",
                    spawnedPid,
                    pendingMaterializedFocusBaselineHasSelectedGhost,
                    pendingMaterializedFocusBaselineGhostPid,
                    pendingMaterializedFocusBaselineRecordingId ?? "(none)",
                    pendingMaterializedFocusBaselineSelectedPidAvailable,
                    pendingMaterializedFocusBaselineSelectedPid));
        }

        private void UpdatePendingMaterializedFocus()
        {
            bool expired;
            if (!ShouldAttemptMaterializedFocusRetry(
                    pendingMaterializedFocusPid,
                    Time.time,
                    nextMaterializedFocusAttemptTime,
                    pendingMaterializedFocusDeadlineTime,
                    out expired))
            {
                if (expired)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Spawned Tracking Station focus retry expired: pid={0} reason={1} attempts={2}",
                            pendingMaterializedFocusPid,
                            pendingMaterializedFocusReason ?? "(none)",
                            pendingMaterializedFocusAttempts));
                    ClearPendingMaterializedFocus();
                }
                return;
            }

            uint spawnedPid = pendingMaterializedFocusPid;
            string reason = pendingMaterializedFocusReason ?? "tracking-station-spawn";
            if (ShouldAbortMaterializedFocusRetryForCurrentSelection(
                    spawnedPid,
                    out string abortReason))
            {
                ParsekLog.Info(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Spawned Tracking Station focus retry cancelled: pid={0} reason={1} attempts={2} abort={3}",
                        spawnedPid,
                        reason,
                        pendingMaterializedFocusAttempts,
                        abortReason ?? "(none)"));
                ClearPendingMaterializedFocus();
                return;
            }

            pendingMaterializedFocusAttempts++;
            nextMaterializedFocusAttemptTime = Time.time + MaterializedFocusRetryIntervalSec;

            if (FocusSpawnedTrackingStationVessel(
                    spawnedPid,
                    reason + "-retry",
                    restoreStockSelection: true,
                    warnOnFailure: false,
                    out string focusError))
            {
                ParsekLog.Info(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Spawned Tracking Station focus retry succeeded: pid={0} reason={1} attempts={2}",
                        spawnedPid,
                        reason,
                        pendingMaterializedFocusAttempts));
                ClearPendingMaterializedFocus();
                return;
            }

            ParsekLog.VerboseRateLimited(Tag,
                "spawned-focus-retry-pending|" + spawnedPid,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Spawned Tracking Station focus retry pending: pid={0} reason={1} attempts={2} error={3}",
                    spawnedPid,
                    reason,
                    pendingMaterializedFocusAttempts,
                    focusError ?? "(none)"),
                1.0);
        }

        private bool ShouldAbortMaterializedFocusRetryForCurrentSelection(
            uint spawnedPid,
            out string abortReason)
        {
            uint selectedGhostPid = GhostTrackingStationSelection.HasSelectedGhost
                ? GhostTrackingStationSelection.SelectedGhost.GhostPid
                : 0u;
            string selectedRecordingId = GhostTrackingStationSelection.HasSelectedGhost
                ? GhostTrackingStationSelection.SelectedGhost.RecordingId
                : null;
            if (ShouldAbortMaterializedFocusRetryForUserSelection(
                    spawnedPid,
                    pendingMaterializedFocusBaselineHasSelectedGhost,
                    pendingMaterializedFocusBaselineGhostPid,
                    pendingMaterializedFocusBaselineRecordingId,
                    pendingMaterializedFocusBaselineSelectedPidAvailable,
                    pendingMaterializedFocusBaselineSelectedPid,
                    GhostTrackingStationSelection.HasSelectedGhost,
                    selectedGhostPid,
                    selectedRecordingId,
                    selectedGhostPid != 0,
                    false,
                    0u,
                    out abortReason))
            {
                return true;
            }

            SpaceTracking tracking = UnityEngine.Object.FindObjectOfType<SpaceTracking>();
            if (tracking == null)
                return false;

            if (!GhostTrackingStationSelection.TryGetSelectedVesselPid(
                    tracking,
                    out uint selectedPid,
                    out string selectedError))
            {
                ParsekLog.VerboseRateLimited(Tag,
                    "spawned-focus-selected-vessel-probe-failed",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Spawned Tracking Station focus retry selection probe failed: pid={0} error={1}",
                        spawnedPid,
                        selectedError ?? "(none)"),
                    1.0);
                return false;
            }

            if (!pendingMaterializedFocusBaselineSelectedPidAvailable)
            {
                pendingMaterializedFocusBaselineSelectedPidAvailable = true;
                pendingMaterializedFocusBaselineSelectedPid = selectedPid;
                ParsekLog.Verbose(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Captured deferred spawned Tracking Station focus retry stock-selection baseline: pid={0} stockPid={1}",
                        spawnedPid,
                        selectedPid));
                return false;
            }

            return ShouldAbortMaterializedFocusRetryForUserSelection(
                spawnedPid,
                pendingMaterializedFocusBaselineHasSelectedGhost,
                pendingMaterializedFocusBaselineGhostPid,
                pendingMaterializedFocusBaselineRecordingId,
                pendingMaterializedFocusBaselineSelectedPidAvailable,
                pendingMaterializedFocusBaselineSelectedPid,
                false,
                0u,
                null,
                false,
                true,
                selectedPid,
                out abortReason);
        }

        internal static bool ShouldAbortMaterializedFocusRetryForUserSelection(
            uint pendingPid,
            bool baselineHasSelectedGhost,
            uint baselineGhostPid,
            string baselineRecordingId,
            bool baselineSelectedPidAvailable,
            uint baselineSelectedPid,
            bool currentHasSelectedGhost,
            uint currentGhostPid,
            string currentRecordingId,
            bool currentGhostPidAvailable,
            bool currentSelectedPidAvailable,
            uint currentSelectedPid,
            out string reason)
        {
            reason = null;
            if (pendingPid == 0)
                return false;

            if (currentHasSelectedGhost)
            {
                if (IsSameMaterializedFocusGhostSelection(
                        baselineHasSelectedGhost,
                        baselineGhostPid,
                        baselineRecordingId,
                        currentGhostPid,
                        currentRecordingId,
                        currentGhostPidAvailable))
                    return false;

                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "ghost-selection-changed ghostPid={0} baselineGhostPid={1} recId={2} baselineRecId={3}",
                    currentGhostPid,
                    baselineGhostPid,
                    currentRecordingId ?? "(none)",
                    baselineRecordingId ?? "(none)");
                return true;
            }

            if (currentSelectedPidAvailable
                && baselineSelectedPidAvailable
                && currentSelectedPid != 0
                && currentSelectedPid != pendingPid
                && currentSelectedPid != baselineSelectedPid)
            {
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "stock-selection-changed selectedPid={0} baselinePid={1}",
                    currentSelectedPid,
                    baselineSelectedPid);
                return true;
            }

            return false;
        }

        internal static bool IsSameMaterializedFocusGhostSelection(
            bool baselineHasSelectedGhost,
            uint baselineGhostPid,
            string baselineRecordingId,
            uint currentGhostPid,
            string currentRecordingId,
            bool currentGhostPidAvailable)
        {
            if (!baselineHasSelectedGhost)
                return false;

            if (currentGhostPidAvailable)
                return currentGhostPid == baselineGhostPid;

            return baselineGhostPid == 0
                && !string.IsNullOrEmpty(baselineRecordingId)
                && string.Equals(
                    baselineRecordingId,
                    currentRecordingId,
                    System.StringComparison.Ordinal);
        }

        private void ClearPendingMaterializedFocus()
        {
            pendingMaterializedFocusPid = 0;
            pendingMaterializedFocusReason = null;
            pendingMaterializedFocusDeadlineTime = 0f;
            nextMaterializedFocusAttemptTime = 0f;
            pendingMaterializedFocusAttempts = 0;
            pendingMaterializedFocusBaselineHasSelectedGhost = false;
            pendingMaterializedFocusBaselineGhostPid = 0;
            pendingMaterializedFocusBaselineRecordingId = null;
            pendingMaterializedFocusBaselineSelectedPidAvailable = false;
            pendingMaterializedFocusBaselineSelectedPid = 0;
        }

        internal static bool ShouldAttemptMaterializedFocusRetry(
            uint pendingPid,
            float now,
            float nextAttemptTime,
            float deadlineTime,
            out bool expired)
        {
            expired = false;
            if (pendingPid == 0)
                return false;

            if (now > deadlineTime)
            {
                expired = true;
                return false;
            }

            return now >= nextAttemptTime;
        }

        private static bool FocusSpawnedTrackingStationVessel(
            uint spawnedPid,
            string reason,
            bool restoreStockSelection,
            bool warnOnFailure,
            out string error)
        {
            error = null;
            Vessel spawned = FlightRecorder.FindVesselByPid(spawnedPid);
            if (spawned != null
                && spawned.mapObject != null
                && PlanetariumCamera.fetch != null)
            {
                if (GhostMapPresence.TrySetReadyMapObjectTarget(
                        () => spawned.mapObject.GetName(),
                        () => MapCameraZoom.SetTargetKeepingZoom(
                            PlanetariumCamera.fetch, spawned.mapObject, reason),
                        out string mapObjectName,
                        out string mapObjectError))
                {
                    if (restoreStockSelection)
                    {
                        SpaceTracking tracking = UnityEngine.Object.FindObjectOfType<SpaceTracking>();
                        if (tracking == null)
                        {
                            error = "SpaceTracking instance not found";
                            if (warnOnFailure)
                            {
                                ParsekLog.Warn(Tag,
                                    string.Format(
                                        CultureInfo.InvariantCulture,
                                        "Focus spawned Tracking Station vessel failed: pid={0} reason={1} error={2}",
                                        spawnedPid,
                                        reason ?? "(none)",
                                        error));
                            }
                            return false;
                        }

                        if (!GhostMapPresence.TrySelectTrackingStationVessel(
                                tracking,
                                spawned,
                                out string selectError))
                        {
                            error = string.IsNullOrEmpty(selectError)
                                ? "stock selection failed"
                                : selectError;
                            if (warnOnFailure)
                            {
                                ParsekLog.Warn(Tag,
                                    string.Format(
                                        CultureInfo.InvariantCulture,
                                        "Focus spawned Tracking Station vessel failed: pid={0} reason={1} mapObject='{2}' error={3}",
                                        spawnedPid,
                                        reason ?? "(none)",
                                        mapObjectName ?? "(null)",
                                        error));
                            }
                            return false;
                        }
                    }

                    ParsekLog.Info(Tag,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Focused spawned Tracking Station vessel '{0}' pid={1} mapObject='{2}' reason={3} stockSelected={4}",
                            spawned.vesselName ?? "(unknown)",
                            spawned.persistentId,
                            mapObjectName ?? "(null)",
                            reason ?? "(none)",
                            restoreStockSelection));
                    return true;
                }

                error = mapObjectError ?? "map object focus failed";
                if (warnOnFailure)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Focus spawned Tracking Station vessel failed: pid={0} reason={1} vessel={2} camera={3} mapObj={4} error={5}",
                            spawnedPid,
                            reason ?? "(none)",
                            true,
                            true,
                            true,
                            error));
                }
                return false;
            }

            error = string.Format(
                CultureInfo.InvariantCulture,
                "vessel={0} camera={1} mapObj={2}",
                spawned != null,
                PlanetariumCamera.fetch != null,
                spawned != null && spawned.mapObject != null);
            if (warnOnFailure)
            {
                ParsekLog.Warn(Tag,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Focus spawned Tracking Station vessel failed: pid={0} reason={1} {2}",
                        spawnedPid,
                        reason ?? "(none)",
                        error));
            }
            return false;
        }

        private static Vessel FindGhostVessel(uint persistentId)
        {
            if (persistentId == 0 || !GhostMapPresence.IsGhostMapVessel(persistentId))
                return null;

            var vessels = FlightGlobals.Vessels;
            if (vessels == null)
                return null;

            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel vessel = vessels[i];
                if (vessel != null && vessel.persistentId == persistentId)
                    return vessel;
            }

            return null;
        }

        private void RefreshGhostActionCache()
        {
            if (ghostActionCacheFrame == Time.frameCount)
                return;

            ghostActionCurrentUT = Planetarium.GetUniversalTime();
            ghostActionChains = GhostChainWalker.ComputeAllGhostChains(
                RecordingStore.CommittedTrees,
                ghostActionCurrentUT);
            ghostActionCacheFrame = Time.frameCount;
        }
    }
}
