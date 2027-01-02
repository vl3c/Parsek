using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using ToolbarControl_NS;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Main flight-scene controller for Parsek.
    /// Handles recording, playback, timeline management, and UI.
    /// </summary>
    // [ERS-exempt — Phase 3] ParsekFlight is the top-level playback host: its
    // ghostStates dictionary is keyed by committed recording index, and it hands
    // off the raw list to WatchModeController / policy
    // events that share the same index space. Routing through
    // EffectiveState.ComputeERS() file-wide would require simultaneous
    // refactors across GhostPlaybackEngine, ghostStates, and every ParsekFlight
    // -> policy event handoff; deferred to a recording-id-keyed pass.
    // TODO(phase 6+): migrate ParsekFlight ghost-state dicts + event indices
    // to recording-id keying and route every read here through ComputeERS().
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public partial class ParsekFlight : MonoBehaviour
    {
        internal enum DeferredSplitCheckTrigger
        {
            None,
            JointBreak,
            DecoupleCreatedVessel
        }

        internal enum AutoRecordLaunchDecision
        {
            SkipAlreadyRecording,
            SkipInactiveVessel,
            SkipBounce,
            SkipNotLaunchTransition,
            SkipDisabled,
            SkipTimeJumpTransient,
            SkipPostSwitchWatchOwns,
            StartFromPrelaunch,
            StartFromSettledLanded
        }

        // Auto-record trigger for staging while still on the pad. The launch trigger
        // (EvaluateAutoRecordLaunchDecision) only fires on the ACTIVE vessel's
        // PRELAUNCH->FLYING transition, so a stage that detaches debris (e.g. SRBs
        // that fly off the pad) before the main stage lifts off is never recorded.
        // Triggering on the first staging action while PRELAUNCH starts the recorder
        // before that decouple so the debris is captured as a branch of the main.
        internal enum AutoRecordStagingDecision
        {
            SkipAlreadyRecording,
            SkipTimeJumpTransient,
            SkipNoActiveVessel,
            SkipNotOnPad,
            SkipDisabled,
            StartFromPrelaunchStaging
        }

        internal enum CommittedSpawnedVesselRestoreAction
        {
            None,
            PromoteFromBackground,
            ResumeActiveRecording
        }

        public enum EvaBackgroundParentRouteDecision
        {
            NotHandled,
            HandledSkipPendingSplit,
            HandledUntrackedSource,
            HandledInvalidMapEntry,
            HandledMissingCrewName,
            StartDeferredBackgroundParentBranch
        }

        public enum EvaBackgroundParentFocusDecision
        {
            Invalid,
            EvaKerbalActive,
            SourceVesselActive
        }

        /// <summary>
        /// Board-time rebind of an EVA branch recording that is still only tracked in
        /// <see cref="RecordingTree.BackgroundMap"/>. The board merge
        /// (<see cref="HandleTreeBoardMerge"/>) needs the EVA recording to be the tree's
        /// ACTIVE recording behind a live recorder; the post-switch first-modification
        /// watcher normally promotes it, but a kerbal that hops out and re-boards without
        /// moving never trips a trigger, so the promotion must also happen at the board.
        /// </summary>
        internal enum EvaBoardPromotionDecision
        {
            /// <summary>Live recorder already owns the boarding EVA kerbal - nothing to do.</summary>
            NotNeeded,
            Promote,
            SkipNoTree,
            SkipRestoring,
            SkipNotEva,
            SkipGhostVessel,
            SkipRecorderBusy,
            SkipEvaNotActiveVessel,
            SkipNoTrackedRecording,

            /// <summary>The tree still names some OTHER recording as its active one even though
            /// no live recorder owns it (e.g. a merge child whose StartRecording failed - see
            /// <c>CreateMergeBranch</c> step 10, which nulls the recorder but leaves
            /// <c>ActiveRecordingId</c> set). Promoting here would overwrite that id, and
            /// <see cref="PromoteRecordingFromBackground"/> never parks the previous value back
            /// into BackgroundMap, so the earlier recording would be silently orphaned.</summary>
            SkipTreeActiveRecordingBusy
        }

        internal static ParsekFlight Instance { get; private set; }

        /// <summary>
        /// #431: returns the id of the currently-live recording for GameStateEvent tagging.
        /// Empty string when there is no active flight, no active tree, or the tree has no active leaf.
        /// The secondary fallback to <see cref="PendingTreeSlot.PendingTree"/> while
        /// <see cref="PendingTreeState.LimboVesselSwitch"/> is owned by the Emit resolver —
        /// this accessor only exposes the live flight-scene value.
        /// </summary>
        internal static string GetActiveRecordingIdForTagging()
            => Instance?.activeTree?.ActiveRecordingId ?? "";

        /// <summary>
        /// BUG #2: pure id-selection guard for
        /// <see cref="GetLiveResumedRecordingIdForDialog"/>. Returns the active
        /// recording id only when a recorder is actively recording AND there is an
        /// active tree id; null otherwise. Extracted so the guard is unit-testable
        /// without a Unity <see cref="Instance"/>.
        /// </summary>
        internal static string ResolveLiveResumedRecordingId(
            bool recorderIsRecording, string activeRecordingId)
            => recorderIsRecording && !string.IsNullOrEmpty(activeRecordingId)
                ? activeRecordingId
                : null;

        /// <summary>
        /// BUG #2: the currently-live resumed recording id the pre-switch Merge/Discard
        /// dialog ties its live-segment duration to. Returns the active tree's leaf id
        /// only while a recorder is actively recording; null off-Unity (Instance null),
        /// when not recording, or when there is no active tree. The dialog's
        /// <c>tree.Recordings.ContainsKey</c> guard then confirms the id belongs to the
        /// tree being rendered (cross-tree safety).
        /// </summary>
        internal static string GetLiveResumedRecordingIdForDialog()
            => Instance != null && Instance.recorder != null
               && Instance.activeTree != null
                ? ResolveLiveResumedRecordingId(
                    Instance.recorder.IsRecording, Instance.activeTree.ActiveRecordingId)
                : null;

        /// <summary>
        /// BUG #2: UT at which the current recorder session began appending (the
        /// live-resume anchor). <c>double.NaN</c> off-Unity (Instance null) or when no
        /// resume/promote session armed it; the dialog falls back to the tree-wide
        /// duration on NaN.
        /// </summary>
        internal static double GetLiveResumeSessionStartUT()
            => Instance != null ? Instance.liveResumeSessionStartUT : double.NaN;

        /// <summary>
        /// BUG #2: reads the current Planetarium UT for the live-resume anchor, returning
        /// <c>double.NaN</c> when no Planetarium singleton exists (headless / pre-scene).
        /// A NaN anchor falls the dialog back to the safe tree-wide duration.
        /// </summary>
        private static double SafeCurrentUtForResumeAnchor()
        {
            try { return Planetarium.GetUniversalTime(); }
            catch { return double.NaN; }
        }

        /// <summary>
        /// #431: true when the flight scene has a live tree with a recorder attached.
        /// Used by <see cref="GameStateRecorder.Emit"/> to decide whether an in-flight
        /// untagged event is a drift signal worth a warn log.
        /// </summary>
        internal static bool HasLiveRecorderForTagging()
            => Instance != null && Instance.activeTree != null && Instance.recorder != null && Instance.recorder.IsRecording;

        /// <summary>
        /// True when <paramref name="persistentId"/> is the live recorder's vessel or a
        /// background member of the active tree; false off-flight or for 0.
        /// </summary>
        internal static bool IsLiveFlightVesselForTagging(uint persistentId)
            => persistentId != 0u && Instance != null && Instance.activeTree != null
                && ((Instance.recorder != null && Instance.recorder.RecordingVesselId == persistentId)
                    || (Instance.activeTree.BackgroundMap != null
                        && Instance.activeTree.BackgroundMap.ContainsKey(persistentId)));

        /// <summary>
        /// True when the live flight's tree holds a recording of the vessel, a finished one
        /// included; false off-flight.
        /// </summary>
        internal static bool LiveTreeRecordsVessel(RecoveredVesselIdentity identity, uint persistentId)
            => IsLiveFlightVesselForTagging(persistentId)
                || (Instance != null
                    && ParsekScenario.TreeRecordsVessel(Instance.activeTree, identity, persistentId));

        /// <summary>
        /// The recording of the active tree's BACKGROUND member <paramref name="persistentId"/>
        /// (the tree's vessel the player is not flying), or null off-flight, for 0 or for a
        /// vessel the tree does not background.
        /// </summary>
        internal static string GetBackgroundRecordingIdForTagging(uint persistentId)
        {
            if (persistentId == 0u || Instance == null || Instance.activeTree == null
                || Instance.activeTree.BackgroundMap == null)
                return null;
            string recordingId;
            return Instance.activeTree.BackgroundMap.TryGetValue(persistentId, out recordingId)
                && !string.IsNullOrEmpty(recordingId)
                ? recordingId
                : null;
        }

        /// <summary>
        /// The recording of the ship or kerbal the player flies while it waits for its first
        /// change (flight recorder design 5.4, row 3): the live flight records it in the
        /// background and no recorder runs. Empty in every other case.
        /// </summary>
        internal static string GetWaitingFlownRecordingIdForTagging()
        {
            RecordingTree tree = Instance?.activeTree;
            if (tree == null || !string.IsNullOrEmpty(tree.ActiveRecordingId) || HasLiveRecorderForTagging())
                return "";
            Vessel flown = FarWatchPlayerVessel.Resolve();
            return flown == null ? "" : ResolveWaitingFlownRecordingId(tree, flown.persistentId);
        }

        /// <summary>Pure half of <see cref="GetWaitingFlownRecordingIdForTagging"/>.</summary>
        internal static string ResolveWaitingFlownRecordingId(RecordingTree tree, uint flownPid)
        {
            string recordingId;
            return flownPid != 0u && tree != null && string.IsNullOrEmpty(tree.ActiveRecordingId)
                && tree.BackgroundMap != null
                && tree.BackgroundMap.TryGetValue(flownPid, out recordingId)
                ? recordingId ?? ""
                : "";
        }

        /// <summary>
        /// #466: returns true whenever the flight scene is carrying an uncommitted tree,
        /// including outsider-state restores where <see cref="recorder"/> is intentionally
        /// null until the player returns to a tracked vessel.
        /// </summary>
        internal static bool HasUncommittedTreeForKspPatchDeferral()
            => Instance != null
                && Instance.activeTree != null
                && !RecordingStore.CommittedTrees.Contains(Instance.activeTree);

        /// <summary>
        /// The live active tree when it is not a committed tree (the same test as
        /// <see cref="HasUncommittedTreeForKspPatchDeferral"/>), else null. Read by the
        /// live-pool reputation seed to name the recordings whose hits the pool holds.
        /// </summary>
        internal static RecordingTree UncommittedActiveTreeForLedger()
            => HasUncommittedTreeForKspPatchDeferral() ? Instance.activeTree : null;

        /// <summary>
        /// Returns true when <paramref name="recordingId"/> belongs to the currently-live
        /// active tree. Used by the post-epoch timeline visibility helpers so events from
        /// a reverted-away flight stay hidden until the matching quickload-resume tree is
        /// restored.
        /// </summary>
        internal static bool IsActiveTreeRecordingId(string recordingId)
            => !string.IsNullOrEmpty(recordingId)
                && Instance?.activeTree?.Recordings != null
                && Instance.activeTree.Recordings.ContainsKey(recordingId);

        internal static bool IsActiveTreeRecordingIdForTree(string recordingId, string treeId)
            => !string.IsNullOrEmpty(recordingId)
                && !string.IsNullOrEmpty(treeId)
                && string.Equals(Instance?.activeTree?.Id, treeId, StringComparison.Ordinal)
                && Instance.activeTree.Recordings != null
                && Instance.activeTree.Recordings.ContainsKey(recordingId);

        internal const string MODID = "Parsek_NS";
        internal const string MODNAME = "Parsek";

        // Recording (delegated to FlightRecorder)
        internal FlightRecorder recorder;

        /// <summary>
        /// BUG #2: UT at which the CURRENT recorder session began appending.
        /// Captured per-session-start in <see cref="PrepareSessionStateForRecorderStart"/>
        /// (reset to NaN there) and re-armed only on the no-session resume / promote
        /// paths (<see cref="ResumeCommittedActiveRecording"/>,
        /// <see cref="PromoteRecordingFromBackground"/>). The pre-switch Merge/Discard
        /// dialog reads it (via <see cref="GetLiveResumeSessionStartUT"/>) to show the
        /// short live segment the player just flew instead of the resumed committed
        /// recording's whole multi-year span — that recording's Points are appended in
        /// place, so its <c>StartUT</c> is the original launch UT and is the wrong
        /// anchor. Session-transient (NOT serialized); NaN falls the dialog back to the
        /// safe tree-wide duration.
        /// </summary>
        internal double liveResumeSessionStartUT = double.NaN;
        internal List<TrajectoryPoint> recording => recorder?.Recording ?? noRecording;
        internal List<OrbitSegment> orbitSegments => recorder?.OrbitSegments ?? noOrbitSegments;
        private static readonly List<TrajectoryPoint> noRecording = new List<TrajectoryPoint>();
        private static readonly List<OrbitSegment> noOrbitSegments = new List<OrbitSegment>();

        // Auto-record from LANDED: tracks when the active vessel last entered LANDED state.
        // Only triggers auto-record if the vessel was settled for at least this long,
        // filtering out physics bounces (rovers, crashes, EVA kerbals).
        private double lastLandedUT = -1;
        internal const double LandedSettleThreshold = 5.0; // seconds
        private const double PostSwitchManifestEvaluateNextFrameUt = 0.0;
        internal const double MissedVesselSwitchRecoveryRecStateIntervalSeconds = 5.0;

        // Set true in OnSceneChangeRequested — suppresses Update() to prevent
        // ghost spawns and other processing into the dying scene.
        private bool sceneChangeInProgress;
        // Marks a world-first the committed timeline credits complete in stock when the
        // flight clock passes its row (the ledger cursor's recalculation under a live
        // recorder defers the patch), so a re-earning flight is not paid for it again.
        private readonly CommittedMilestoneClockCursor committedMilestoneClock =
            new CommittedMilestoneClockCursor("flight");
        // Applies a committed ledger row (a building collapse or repair, a Space Center
        // purchase, a contract outcome) when the flight clock reaches it, at 1x or in warp, as
        // the Space Center and Tracking Station cursors do. A live flight tree defers the
        // recalculation's KSP patch; the crossed building rows still apply through the hook.
        private readonly CareerLedgerClockCursor flightLedgerClock = new CareerLedgerClockCursor(
            "flight",
            recalculate: RecalculateLedgerAtFlightClockCrossing,
            afterRecalculate: ApplyCrossedBuildingRowsAtFlightClockCrossing,
            passesWithoutRecalculation: FlightClockPassesWithoutRecalculation);
        // Pid of the active vessel the M-A2 DiscardTree seam verb asked to leave idle
        // (0 = none). While it matches the active vessel, TryRestoreCommittedTreeForSpawnedActiveVessel
        // refuses to re-adopt that vessel's committed tree; otherwise the 1 Hz Update
        // retry re-clones it within a second of the discard. Instance-scoped, so a scene
        // load (a new ParsekFlight) drops it; cleared per frame by
        // ResolveCommittedSpawnedRestoreSuppressionClearReason.
        internal uint committedSpawnedRestoreSuppressedPid;
        internal MissedVesselSwitchRecoveryDiagnosticContext currentVesselSwitchRecoveryDiagnosticContext;

        // Captured at Start when FlightDriver.StartupBehaviour reports a fresh
        // launch. Identifies the one specific vessel that was rolled out from
        // the editor for this FLIGHT scene, so the committed-tree restore guard
        // skips ONLY that vessel's pid — switching to another already-spawned
        // committed vessel mid-scene still resumes that vessel's recording.
        // Zero if the scene was loaded from a save / revert (RESUME_SAVED_*).
        private uint freshRolloutVesselPid;

        // The player came back to that vessel after its own flight was saved
        // (NoteSwitchBackToFreshRollout): from then on it is the end of a saved flight like any
        // other, and the committed-tree restore takes it. The pid above stays as captured: the
        // crew placement and the quickload and chain guards ask whether the vessel rolled out in
        // this scene, which a saved flight does not change.
        private bool freshRolloutFlightSaved;

        // Deferred watch target after fast-forward — the ghost needs one frame
        // to be positioned after the time jump before we can enter watch mode.
        // Uses recording ID (not index) to be safe against list reordering.
        internal string pendingWatchAfterFFId;

        // Manual playback state (preview of current recording)
        internal bool isPlaying = false;
        internal double playbackStartUT;
        internal double recordingStartUT;
        internal GameObject ghostObject;
        internal int lastPlaybackIndex = 0;

        // Ghost state is owned by the engine (T25). This property forwards to the engine field
        // so existing ParsekFlight code accesses engine-owned collections transparently.
        internal Dictionary<int, GhostPlaybackState> ghostStates => engine.ghostStates;

        // Real Spawn Control: proximity-based nearby craft detection
        internal readonly List<NearbySpawnCandidate> nearbySpawnCandidates = new List<NearbySpawnCandidate>();
        // Real Spawn Control's limits (owner, 2026-12-31). The main window's button and the list: a
        // ghost within NearbySpawnRadius and under MaxListRelativeSpeed; a ship flown past at speed is
        // no approach. The Warp: under SpawnWarpRadius and MaxRelativeSpeed. Relative speed is
        // d(active_pos - ghost_pos)/dt across consecutive proximity scans (CollectNearbySpawnCandidates).
        // The scan SAMPLES ghosts out to NearbySpawnTrackRadius, so one that closes inside the list
        // radius is listed on that scan with its speed already measured.
        internal const double NearbySpawnRadius = 200.0;
        internal const double MaxListRelativeSpeed = 20.0;
        internal const double SpawnWarpRadius = 100.0;
        internal const double MaxRelativeSpeed = 1.0;
        internal const double NearbySpawnTrackRadius = 1000.0;
        // Per-recording position samples from the prior proximity scan, used to derive a
        // frame-agnostic relative speed without depending on which frame
        // GhostPlaybackState.lastInterpolatedVelocity happens to be in (it varies by
        // playback path — orbit-only ghosts never seed it; trajectory-replay velocity is
        // not guaranteed surface-relative).
        internal struct ProximityVelocitySample
        {
            public Vector3d activePos;
            public Vector3d ghostPos;
            public float time;
            /// <summary>The ship the ghost shows: its next flight's ghost goes on from this sample.</summary>
            public uint shipPid;
            /// <summary>The player's ship was on rails (<see cref="JumpedRows.CanCompare"/>).</summary>
            public bool onRails;
        }

        internal struct RelativeAnchorPose
        {
            public Vector3d worldPos;
            public Quaternion worldRotation;
            public bool fromRecordedTrajectory;
            public bool hasSurfacePose;
            public CelestialBody bodyBefore;
            public CelestialBody bodyAfter;
            public double latBefore, lonBefore, altBefore;
            public double latAfter, lonAfter, altAfter;
            public float t;
            public Quaternion surfaceRot;
        }

        internal sealed class RelativeAnchorPoseSnapshot
        {
            public Vector3d worldPos;
            public Quaternion worldRotation;
            public bool hasSurfacePose;
            public CelestialBody bodyBefore;
            public CelestialBody bodyAfter;
            public double latBefore, lonBefore, altBefore;
            public double latAfter, lonAfter, altAfter;
            public float t;
            public Quaternion surfaceRot;

            public static RelativeAnchorPoseSnapshot FromRecordedPose(RelativeAnchorPose pose)
            {
                if (!pose.fromRecordedTrajectory)
                    return null;

                return new RelativeAnchorPoseSnapshot
                {
                    worldPos = pose.worldPos,
                    worldRotation = pose.worldRotation,
                    hasSurfacePose = pose.hasSurfacePose,
                    bodyBefore = pose.bodyBefore,
                    bodyAfter = pose.bodyAfter,
                    latBefore = pose.latBefore,
                    lonBefore = pose.lonBefore,
                    altBefore = pose.altBefore,
                    latAfter = pose.latAfter,
                    lonAfter = pose.lonAfter,
                    altAfter = pose.altAfter,
                    t = pose.t,
                    surfaceRot = pose.surfaceRot
                };
            }
        }

        internal readonly Dictionary<string, ProximityVelocitySample> proximityVelocitySamples =
            new Dictionary<string, ProximityVelocitySample>();
        internal readonly HashSet<string> notifiedSpawnRecordingIds = new HashSet<string>();
        internal int proximityCheckGeneration;
        internal int ProximityCheckGeneration => proximityCheckGeneration;
        internal List<NearbySpawnCandidate> NearbySpawnCandidates => nearbySpawnCandidates;
        /// <summary>Rows of before a time jump have no speed again yet: Real Spawn Control stays open.</summary>
        internal bool nearbySpawnRowsSettling;

        // --- Floating-origin correction ---
        // Ghosts are plain GameObjects not registered with KSP's FloatingOrigin.
        // FloatingOrigin shifts all registered objects in LateUpdate(), but ghosts
        // positioned in Update() would be left behind, causing one-frame jumps.
        // We store each ghost's last positioning inputs and re-apply in LateUpdate()
        // so the position is correct in the post-shift frame that actually renders.

        internal enum GhostPosMode { PointInterp, SinglePoint, Orbit, Surface, Relative, CheckpointPoint }

        internal enum GhostPositionReapplyPhase { LateUpdate, CameraPreCull }

        internal struct GhostPosEntry
        {
            public GameObject ghost;
            public GhostPosMode mode;
            public string recordingId;
            public int recordingIndex;
            public bool hasRecordingIndex;

            // PointInterp fields
            public CelestialBody bodyBefore;
            public CelestialBody bodyAfter;
            public double latBefore, lonBefore, altBefore;
            public double latAfter, lonAfter, altAfter;
            public float t;
            public double pointUT;
            public double pointDeltaTimeSeconds;
            // The pair is drawn on its coast arc (CoastArc); LateUpdate rebuilds the arc from
            // the two positions it re-reads.
            public bool coastArc;
            public CoastArcKick coastArcKick;
            // A turn that tilts, when both ends take the same one: the ends then stay as recorded and
            // the point between them is turned whole, as every read of the place turns it.
            public BodyFixedTurn pairTurn;
            public Quaternion interpolatedRot;
            public Vector3 velocityBefore;
            public Vector3 velocityAfter;

            // SinglePoint fields (also used body/lat/lon/alt from "before")
            // (uses bodyBefore, latBefore, lonBefore, altBefore, pointUT, interpolatedRot)


            // Orbit fields
            public long orbitCacheKey;
            // The orbit the ghost was placed on. The re-apply reads this one, never the kept orbits: another
            // launch of the same row can stand on the same leg with an orbit of its own.
            public Orbit orbit;
            public double orbitUT;
            // The coast lead the orbit was read with (LoopTurnBack.CoastLeadSeconds): the re-apply
            // reads the orbit at OrbitDrawUT, and orbitUT stays the recorded UT.
            public double orbitLeadSeconds;
            internal double OrbitDrawUT => orbitUT + orbitLeadSeconds;
            // What the orbit was drawn moved by to meet its recorded points (OrbitPointJoin), a world vector.
            public Vector3d orbitJoinOffset;
            // An orbit placement that knows the ship's centre of mass (OrbitPointJoin.TryMassCentre): the centre in the
            // root part's axes, and the world vector to it from the place this entry gives. The final writer turns the
            // ship about it (GhostMassCentre). False: this entry's place is the root part's for its own attitude.
            public bool hasMassCentre;
            public Vector3 massCentre;
            public Vector3 massArm;
            // What the placement itself already moved the root by for it.
            public Vector3 placedMassShift;
            public Vector3d orbitContinuityOffset;
            public bool hasOrbitContinuityOffset;
            public double orbitContinuityAnchorUT;
            public double orbitContinuityBlendSeconds;

            // Orbital rotation fields (Phase: orbital-rotation)
            public Quaternion orbitFrameRot;       // Orbital-frame-relative rotation from segment
            public bool hasOrbitFrameRot;          // True if segment has rotation data
            public CelestialBody orbitBody;        // Body reference for radial-out computation in LateUpdate
            public Vector3 orbitAngularVelocity;   // Vessel-local angular velocity (rad/s)
            public bool isSpinning;                // True if above spin threshold
            public double orbitSegmentStartUT;     // Segment start UT for computing dt
            public Quaternion boundaryWorldRot;    // Pre-computed boundary world rotation (for spinning case)

            // Surface fields
            public Quaternion surfaceRot; // body-relative rotation

            // The placement's recorded ground clearance (origin height above the PQS
            // terrain when recorded) for a sample recorded on the ground; read by the
            // terrain floor (ResolveGroundedGhostClearance). false = no such sample.
            public bool hasRecordedGroundClearance;
            public double recordedGroundClearance;

            // Relative fields
            public uint anchorVesselId;           // anchor vessel PID for re-lookup in LateUpdate
            public double relDx, relDy, relDz;    // interpolated offset (meters)
            public Quaternion relativeRot;         // interpolated relative rotation
            public string relativeBodyName;        // body name for altitude computation
            public RelativeAnchorPoseSnapshot relativeRecordedAnchorPose;
            public string relativeAnchorRecordingId;
            public bool relativeLoopLiveAnchor;     // true only for loop playback's explicit live-PID contract
            // A station-locked loop's docking ship drawn against the live station (looped station
            // dock step 5): the LateUpdate reapply re-reads the station by pid plus this guid.
            public bool relativeStationApproach;
            public string relativeStationApproachGuid;
            // The loop turn-back the recorded anchor pose was resolved with (todo
            // LOOP-BODY-FIXED-PHASE-MISMATCH), so the LateUpdate re-resolve turns it the same way.
            public LoopTurnBack relativeLoopTurnBack;

            // Phase 1-3 lookup key for LateUpdate re-evaluation (design doc
            // §6.1 / §6.2 / §6.3 / §6.4 / §7.1 / §8 / §18 Phase 1-3 + Phase 4).
            // The LateUpdate FloatingOrigin re-positioning recomputes the
            // ghost's world position from lat/lon/alt. Without re-evaluation
            // here, two regressions return:
            //   1. Phase 2+3 anchor ε would snap back to the un-corrected
            //      lerp position (LateUpdate must re-add ε every late frame).
            //      Phase 3 makes ε time-varying along a both-end lerp interval
            //      (§6.4), so caching a single Vector3d at registration time
            //      would freeze the lerp progression for every late-frame
            //      within the segment.
            //   2. Phase 1+4 spline positioning would be discarded — the raw
            //      latBefore/After lerp would overwrite the spline-positioned
            //      transform every LateUpdate. The same lookup key drives the
            //      spline re-eval and the anchor re-add, so both are stored
            //      together. An empty recordingId or negative sectionIndex
            //      means the registration-time guards (no recording context
            //      passed in, or both gates closed) skipped both paths.
            public string anchorRecordingId;
            public int anchorSectionIndex;

            // True when the placement showed a controllable ghost's ALIGNED attitude (nose along
            // the orbital velocity); false for the recorded attitude. Set by each placement site,
            // read only by the final writer's seam ease (GhostAttitudeSeams).
            public bool attitudeAligned;
            // The aligned placement's coast run, segment and pre-turn target
            // (design-ghost-attitude-seams.md 5), read by the same seam ease.
            public GhostCoastPlacement coast;
            // How far the ending ghost was moved on past its last sample at a seam (SeamCarry);
            // zero for every other placement.
            public Vector3d seamCarryOffset;
        }

        internal readonly List<GhostPosEntry> ghostPosEntries = new List<GhostPosEntry>();

        // Every ghost in ghostPosEntries, perhaps more (an entry taken off the list stays here until the list
        // is empty), so placing a ghost for the first time in a frame searches no list of large structs.
        private readonly HashSet<GameObject> ghostsWithPosEntry = new HashSet<GameObject>();
        private int ghostPreCullReapplyFrame = -1;
        private int ghostLateUpdateReapplyFrame = -1;

        internal void AddOrReplaceGhostPosEntry(GhostPosEntry entry)
        {
            if (entry.ghost == null)
                return;

            if (ghostPosEntries.Count == 0)
                ghostsWithPosEntry.Clear();
            bool mayBeListed = !ghostsWithPosEntry.Add(entry.ghost);

            int removed = 0;
            for (int i = mayBeListed ? ghostPosEntries.Count - 1 : -1; i >= 0; i--)
            {
                if (ghostPosEntries[i].ghost != entry.ghost)
                    continue;

                ghostPosEntries.RemoveAt(i);
                removed++;
            }

            if (removed > 0)
            {
                ParsekLog.VerboseRateLimited(
                    "Playback",
                    "ghost-pos-entry-replaced|" + (entry.recordingId ?? "<no-rec>"),
                    "Ghost position reapply entry replaced: recording="
                    + ParsekFlightGhostPositioner.ShortRecordingId(entry.recordingId)
                    + " mode=" + entry.mode
                    + " removed=" + removed.ToString(CultureInfo.InvariantCulture)
                    + " reason=same-frame-latest-position-wins",
                    5.0);
            }

            ghostPosEntries.Add(entry);
        }

        // Auto-record: EVA from pad triggers recording after vessel switch completes
        internal bool pendingAutoRecord = false;
        internal PostSwitchAutoRecordState postSwitchAutoRecord;

        // The ship the last vessel change (or this scene's flight-ready) named, to tell a change that
        // names it again from a switch (IsRepeatedVesselChangeOnThePad).
        internal uint lastVesselChangePid;

        // The kerbal who stepped out last, until the player flies something else: the EVA path starts
        // their recording, so the first-change watch leaves them alone.
        internal uint freshEvaPid;

        // Boarding confirmation via onCrewBoardVessel
        internal uint pendingBoardingTargetPid; // vessel PID from onCrewBoardVessel, 0 = none
        internal int boardingConfirmFrames;     // frames since boarding event (auto-clear after 10)

        // Pending dock transition (set by OnPartCouple, consumed by HandleTreeDockMerge)
        internal uint pendingDockMergedPid;          // merged vessel pid, 0 = no pending dock
        internal int dockConfirmFrames;              // frame counter for confirmation window (auto-clear after 5)

        // Recording tree mode (null when not in tree mode)
        internal RecordingTree activeTree;

        /// <summary>
        /// Read-only access to the currently-active recording tree, for ParsekScenario.OnSave
        /// to serialize as a PARSEK_ACTIVE_TREE-flagged node (quickload-resume support).
        /// Null when not in tree mode.
        /// </summary>
        internal RecordingTree ActiveTreeForSerialization => activeTree;

        /// <summary>
        /// Read-only access to the current active recorder, for ParsekScenario.OnSave
        /// to check whether serialization of the active tree is appropriate and to flush
        /// buffered recorder data into the tree before writing.
        /// </summary>
        internal FlightRecorder ActiveRecorderForSerialization => recorder;

        /// <summary>
        /// The recorder a deferred split parked (EVA / undock / decouple, until the split finishes
        /// next frame), for <c>ParsekScenario.SaveActiveTreeIfAny</c>; null otherwise.
        /// </summary>
        internal FlightRecorder ParkedSplitRecorderForSerialization => pendingSplitRecorder;

        /// <summary>
        /// For <c>ParsekScenario.SaveActiveTreeIfAny</c>: branches every separation Parsek has
        /// seen but not yet written into the tree (the crash coalescer's open window, decouple
        /// captures no split check will process) before the save serializes the tree, so an F5
        /// right after staging keeps the separated vessels (owner ruling 2026-11-18).
        /// </summary>
        internal void FlushPendingSplitsForSave()
        {
            if (restoringActiveTree)
            {
                ParsekLog.Verbose("Coalescer", "FlushPendingSplitsForSave: skipped, restore coroutine in progress");
                return;
            }
            SplitBrancher.FlushPendingSplits("OnSave");
        }

        /// <summary>
        /// Moves the sections the background recorder still holds for its loaded members into
        /// their recordings before the active tree is written (todo BG-SECTIONS-NOT-SAVED-AT-ONSAVE,
        /// <see cref="BackgroundRecorder.CheckpointLoadedTrackSectionsForSerialization"/>). Runs
        /// after <see cref="FlushPendingSplitsForSave"/> (which emits the background separation
        /// windows) and, like it, not while the restore coroutine owns the recorders.
        /// </summary>
        internal void CheckpointBackgroundSectionsForSave()
        {
            if (restoringActiveTree)
            {
                ParsekLog.Verbose("BgRecorder",
                    "CheckpointBackgroundSectionsForSave: skipped, restore coroutine in progress");
                return;
            }
            if (backgroundRecorder == null || activeTree == null)
                return;
            backgroundRecorder.CheckpointLoadedTrackSectionsForSerialization(
                Planetarium.GetUniversalTime(), activeTree);
        }

        /// <summary>
        /// Lays the parked split recorder's unflushed buffers over the active tree's current
        /// recording for one save (audit R6, <see cref="ParkedSplitSaveOverlay"/>), or returns null
        /// when no overlay applies (logged with the reason). The caller restores it after the write.
        /// </summary>
        internal ParkedSplitSaveOverlay BeginParkedSplitSaveOverlay()
        {
            FlightRecorder parked = pendingSplitRecorder;
            string skip = ParkedSplitSaveOverlay.ResolveSkipReason(
                liveRecorderPresent: recorder != null,
                parkedRecorderPresent: parked != null,
                activeTree: activeTree,
                parkedRecorderTree: parked?.ActiveTree,
                parkedRecorderVesselPid: parked != null ? parked.RecordingVesselId : 0u,
                out Recording target);
            if (skip != null)
            {
                if (parked != null)
                    ParsekLog.Warn("Flight",
                        $"BeginParkedSplitSaveOverlay: save during a deferred split not overlaid ({skip}); " +
                        "the parked recorder's unflushed data is not in this save");
                return null;
            }

            ParkedSplitSaveOverlay overlay = ParkedSplitSaveOverlay.Apply(
                target,
                parked.Recording,
                parked.OrbitSegments,
                parked.PartEvents,
                parked.FlagEvents,
                parked.SegmentEvents,
                parked.TrackSections,
                parked.lastEmittedTerminalEvents);
            ParsekLog.Info("Flight",
                $"BeginParkedSplitSaveOverlay: save during a deferred split; parked recorder data laid over " +
                $"the active recording for this write ({overlay.Describe()})");
            return overlay;
        }

        /// <summary>
        /// The live tree's leg recording the live vessel <paramref name="vesselPid"/> right now
        /// (the active recorder's leg, else its background leg), or null. The vessel names live
        /// write rule reads it as the vessel's current leg (design 7.4 step 3).
        /// </summary>
        internal string ResolveRecordingLegIdForLiveVessel(uint vesselPid)
            => VesselNameLiveSync.ResolveRecordingLegId(
                activeTree,
                recorder != null && recorder.IsRecording,
                recorder != null ? recorder.RecordingVesselId : 0u,
                vesselPid);

        /// <summary>
        /// Captures a structured snapshot of every recorder-relevant field at the
        /// current instant. Used by <see cref="RecorderStateLog.RecState"/> emit sites for
        /// the structured <c>[RecState]</c> diagnostic dump. Pure data gather — no
        /// side effects, safe to call from any lifecycle event handler.
        /// </summary>
        internal RecorderStateSnapshot CaptureRecorderState() =>
            RecorderStateSnapshot.CaptureFromParts(
                activeTree,
                recorder,
                PendingTreeSlot.PendingTree,
                PendingTreeSlot.PendingTreeStateValue,
                null, // standalone pending removed (T56)
                pendingSplitRecorder,
                pendingSplitInProgress,
                Planetarium.GetUniversalTime(),
                HighLogic.LoadedScene);

        internal bool HasArmedPostSwitchAutoRecordWatch => postSwitchAutoRecord != null;

        // The post-switch auto-record watch's behaviour (ParsekFlightPostSwitchAutoRecord); the
        // watch state above stays here. Created on first use; holds only this host.
        private ParsekFlightPostSwitchAutoRecord postSwitchAutoRecorder;
        internal ParsekFlightPostSwitchAutoRecord PostSwitchAutoRecorder =>
            postSwitchAutoRecorder ?? (postSwitchAutoRecorder = new ParsekFlightPostSwitchAutoRecord(this));

        // PhysicsFramePatch and the in-game tests call this on the flight; the watch lives on
        // PostSwitchAutoRecorder.
        internal void OnPostSwitchAutoRecordPhysicsFrame(Vessel v) =>
            PostSwitchAutoRecorder.OnPostSwitchAutoRecordPhysicsFrame(v);

        internal bool IsPostSwitchAutoRecordArmedForPid(uint vesselPid)
        {
            return postSwitchAutoRecord != null
                && vesselPid != 0
                && postSwitchAutoRecord.VesselPid == vesselPid;
        }

        /// <summary>
        /// Flushes the active recorder's buffered points/events into the active tree's
        /// current recording, WITHOUT stopping the recorder or clearing its state. Called
        /// by <see cref="ParsekScenario.OnSave"/> via <c>SaveActiveTreeIfAny</c> so the
        /// serialized active tree reflects the latest in-flight data.
        ///
        /// Unlike <see cref="FlushRecorderToTreeRecording"/> which also sets
        /// <c>IsRecording = false</c>, this variant leaves the recorder running so the
        /// user's current flight continues uninterrupted after the save completes.
        /// The recorder's buffers are cleared so subsequent frames don't re-flush the
        /// same data on the next save.
        /// </summary>
        internal void FlushRecorderIntoActiveTreeForSerialization()
        {
            if (recorder == null || activeTree == null) return;

            RecorderStateLog.RecState("FlushRecorderIntoActiveTree:entry", CaptureRecorderState());
            string recId = activeTree.ActiveRecordingId;
            if (recId == null)
            {
                ParsekLog.Verbose("Flight",
                    "FlushRecorderIntoActiveTreeForSerialization: no active recording id in tree — skipping");
                return;
            }

            if (!activeTree.Recordings.TryGetValue(recId, out var treeRec))
            {
                ParsekLog.Warn("Flight",
                    $"FlushRecorderIntoActiveTreeForSerialization: active recording id '{recId}' not found in tree");
                return;
            }

            // Persist the currently-open TrackSection as a closed segment before we append
            // recorder.TrackSections into the tree. Without this, mid-flight saves drop the
            // active sparse trajectory chunk, and quickload playback can freeze or drift
            // across the missing interval (#327).
            // A held part state goes first: it can date back into the section this closes.
            recorder.SettlePartStateFlickerForSave();
            recorder.CheckpointOpenTrackSectionForSerialization(Planetarium.GetUniversalTime());

            int prevPointCount = treeRec.Points.Count;
            int prevEventCount = treeRec.PartEvents.Count;

            RecordedDataAppend.Append(treeRec, recorder);
            RecordedDataAppend.FillStart(treeRec, recorder);
            // What the ship mined so far: the recorder that made these windows does not
            // survive a load of this save.
            MergeHarvestWindowsInto(
                treeRec,
                recorder.BuildHarvestWindowsForSave(Planetarium.GetUniversalTime()),
                "recorder",
                "FlushRecorderIntoActiveTreeForSerialization");

            LiftStampedExplicitEndToTrajectoryEnd(treeRec, "FlushRecorderIntoActiveTreeForSerialization");

            // Clear the recorder's buffers so subsequent saves don't re-flush the same data.
            // The recorder stays IsRecording=true and will append new frames as they come in.
            int flushedPoints = recorder.Recording.Count;
            int flushedEvents = recorder.PartEvents.Count;
            int flushedSegmentEvents = recorder.SegmentEvents.Count;
            recorder.Recording.Clear();
            recorder.OrbitSegments.Clear();
            recorder.PartEvents.Clear();
            recorder.FlagEvents.Clear();
            recorder.SegmentEvents.Clear();
            recorder.TrackSections.Clear();

            ParsekLog.Verbose("Flight",
                $"Flushed recorder→active-tree '{recId}' for serialization: " +
                $"{flushedPoints} points, {flushedEvents} part events, {flushedSegmentEvents} segment events " +
                $"(tree recording now has {treeRec.Points.Count} points " +
                $"(+{treeRec.Points.Count - prevPointCount}), " +
                $"{treeRec.PartEvents.Count} part events " +
                $"(+{treeRec.PartEvents.Count - prevEventCount}))");
            RecorderStateLog.RecState("FlushRecorderIntoActiveTree:post", CaptureRecorderState());
        }

        // Background recorder for tree mode (null when not in tree mode)
        internal BackgroundRecorder backgroundRecorder;

        // Where the loaded tree vessels keep their science data; writes each change of what a
        // vessel or kerbal holds onto its tree recording for the vessel Log (ScienceHoldingsTracker).
        internal ScienceHoldingsTracker scienceHoldings;

        // Who sits in which seat of the loaded tree vessels, for the cabin view alone.
        internal CrewSeatingTracker crewSeating;

        // Which kerbals a crew mod took out of a loaded tree vessel alive, for the crew end states.
        internal CrewTakenOutTracker crewTakenOut;

        // #267: reentrancy guard for RestoreActiveTreeFromPending / ForVesselSwitch.
        // Set at coroutine entry, cleared in finally. Guards OnVesselSwitchComplete,
        // OnVesselWillDestroy, and FinalizeTreeOnSceneChange from mutating activeTree /
        // recorder / backgroundRecorder while the restore coroutine is mid-yield.
        internal static bool restoringActiveTree;

        // Split event detection: deduplication and race-condition guard
        internal double lastBranchUT = -1;
        internal HashSet<uint> lastBranchVesselPids = new HashSet<uint>();
        internal bool pendingSplitInProgress;
        internal FlightRecorder pendingSplitRecorder;
        internal DeferredSplitCheckTrigger pendingDeferredSplitCheckTrigger;
        // True from HandleJointBreakDeferredCheck's coroutine start until its finally: that
        // coroutine owns the decouple captures, so no flush feeds them a second time. A scene exit
        // finishes it first (CompleteDeferredSplitBeforeSceneExit): it would never run otherwise.
        internal bool deferredJointBreakCheckInFlight;
        internal double pendingSplitTriggerUT = double.NaN;
        // Vessel PIDs that existed before a joint break (for filtering pre-existing vessels)
        internal HashSet<uint> preBreakVesselPids;
        // Vessels created by decouple during recording (caught via onPartDeCoupleNewVesselComplete
        // synchronously during Part.decouple(), before KSP's debris cleanup can destroy them).
        // Subscribed for the entire recording session, consumed by the next deferred split check.
        internal List<Vessel> decoupleCreatedVessels;
        // Controller status captured at creation time (vessel parts may be cleared before deferred check)
        internal Dictionary<uint, bool> decoupleControllerStatus;
        // Exact split-time seed points captured from onPartDeCoupleNewVesselComplete.
        // Used to avoid seeding breakup children from the later deferred-check frame.
        internal Dictionary<uint, TrajectoryPoint> decoupleCreatedTrajectoryPoints;
        // Every onPartDeCoupleNewVesselComplete seen while the listener is subscribed, new
        // vessel pid -> the vessel it came off (foreign origins included). The deferred
        // joint-break scan drops a candidate whose origin chain never reaches the recorded
        // vessel (SegmentBoundaryLogic.IsForeignDecoupleOrigin). Cleared by the deferred
        // check and whenever the listener is torn down.
        internal readonly Dictionary<uint, uint> decoupleOriginByNewPid = new Dictionary<uint, uint>();

        // Crash coalescer: groups rapid structural splits into single BREAKUP events
        internal CrashCoalescer crashCoalescer = new CrashCoalescer();

        // Merge event detection (tree mode)
        internal bool pendingTreeDockMerge;           // true when a tree dock merge is pending
        internal uint pendingDockAbsorbedPid;         // PID of absorbed vessel in dock merge
        // Route partner PID resolved from the couple event (independent of BackgroundMap).
        // 0 means partner was foreign or unresolved; non-zero means the merge child should
        // carry a route window. Cleared when the pending dock state is cleared.
        internal uint pendingDockRouteTargetPid;
        // Branch-point partner stamp: the couple-event partner identity, decoupled from
        // route eligibility (design-dock-event-graph.md 6.1). Set WITHOUT the
        // snapshot/known-recording disjunct (EVA grabs still suppress), so a
        // route-ineligible dock records who it docked with. Feeds
        // BranchPoint.TargetVesselPersistentId, and THROUGH that stamp the
        // absorbed-vessel spawn suppression (PHANTOM-SUPERSEDE-RIDES-GATED-PID: the
        // suppression asks who the dock absorbed, which is a partner-identity
        // question, not a route one - see ResolveDockMergeSpawnSuppressionPid; do NOT
        // "restore" it to the gated pid). The ROUTE surfaces - route windows,
        // TransferKind, TransferTargetVesselPid - keep the gated
        // pendingDockRouteTargetPid.
        internal uint pendingDockPartnerPid;
        // Launch guid (Vessel.id) of the vessel pendingDockPartnerPid names, read from the
        // live couple event. Feeds BranchPoint.TargetVesselGuid only; set and cleared with
        // pendingDockPartnerPid. Null when the partner stamp is 0 or its vessel had no id.
        internal string pendingDockPartnerGuid;
        // Connection producer that made the pending couple, classified from the live
        // onPartCouple parts (DockingPort / Grapple / Unknown). Stamped on the merge
        // branch data and the route connection window so admission can gate by
        // producer. None when no couple is pending.
        internal RouteConnectionKind pendingDockTransferKind;
        // Pre-couple partner vessel snapshot, captured in OnPartCouple while data.from
        // and data.to still reference DISTINCT vessels. Used by CreateMergeBranch to
        // build the route window's endpoint baseline from the partner's pre-dock state,
        // instead of inflating it with the post-couple merged vessel (which includes
        // transport parts and gives DOCK_ENDPOINT_RESOURCES = transport + endpoint).
        internal ConfigNode pendingDockPartnerSnapshot;
        internal uint pendingDockPartnerSnapshotPid;
        // Pre-couple SELF (transport / recorded vessel) snapshot, captured in OnPartCouple
        // while data.from and data.to still reference DISTINCT vessels. Mirror of
        // pendingDockPartnerSnapshot for the transport side: CreateMergeBranch uses it to
        // build the route window's DOCK_TRANSPORT_RESOURCES baseline from the transport's
        // pre-dock state, so a same-frame stock crossfeed equalisation that drained the
        // transport tank into the depot does not deflate the baseline and trip the strict
        // MixedPickupDelivery pickup gate on a clean delivery run. Cleared with the partner
        // snapshot.
        internal ConfigNode pendingDockSelfSnapshot;
        internal uint pendingDockSelfSnapshotPid;
        internal RouteEndpoint? pendingDockRouteEndpointAtDock;
        internal int pendingDockRouteEndpointSituation = -1;
        internal bool pendingBoardingTargetInTree;    // true if boarding target is in the tree

        // Docking race condition guard (Task 5 sets, Task 6 checks)
        internal HashSet<uint> dockingInProgress = new HashSet<uint>();

        // The vessels a dock absorbed, noted at every onPartCouple whatever the recorder
        // state (dockingInProgress is set only while a tree records): their destroy that
        // follows is no departure of an unrecorded vessel (todo REWIND-RESTORED-WORLD-PHASE-3
        // part B); the departure of whatever vessel then holds their root part notes them
        // instead (UnrecordedDepartures.Absorption). Consumed by that destroy. Made at the
        // first couple (a test host built without initializers reaches the clears with none).
        private HashSet<uint> coupleAbsorbedPids;

        internal void NoteCoupleAbsorbedVessel(GameEvents.FromToAction<Part, Part> data)
        {
            Vessel from = data.from != null ? data.from.vessel : null;
            Vessel to = data.to != null ? data.to.vessel : null;
            if (from == null || to == null || from == to || from.persistentId == 0u)
                return;
            if (coupleAbsorbedPids == null)
                coupleAbsorbedPids = new HashSet<uint>();
            coupleAbsorbedPids.Add(from.persistentId);
            ParsekLog.Verbose("Flight", "Dock couple: vessel pid=" + from.persistentId
                + " absorbed; its destroy is no unrecorded departure");
            // It now leaves the world with whatever vessel holds its root part.
            ParsekScenario.NoteUnrecordedDockAbsorption(from, to);
            ParsekScenario.NoteStockFateVesselMerged(from, to, "couple");
        }

        private bool IsDockAbsorption(uint pid)
            => dockingInProgress.Contains(pid) | (coupleAbsorbedPids != null && coupleAbsorbedPids.Remove(pid));

        // Phantom terrain crash detection: tracks pre-pack vessel state.
        // Key: vessel PID, Value: (packUT, pre-pack situation).
        const double PhantomCrashWindowSeconds = 5.0;
        readonly Dictionary<uint, (double packUT, Vessel.Situations situation)> packStates
            = new Dictionary<uint, (double, Vessel.Situations)>();

        // Live-tree background vessels StageRecovery recovered this scene, read by the
        // deferred destruction check that follows the recovery (StageRecoveryCompat).
        readonly Dictionary<uint, StageRecoveryCompat.Note> stageRecoveryNotes
            = new Dictionary<uint, StageRecoveryCompat.Note>();

        // Tree destruction merge dialog guard (prevents duplicate coroutines)
        private bool treeDestructionDialogPending;

        /// <summary>
        /// Holds captured vessel state between Phase 1 (synchronous, inside OnVesselWillDestroy)
        /// and Phase 3 (deferred, after yield return null). Captured by the coroutine state machine
        /// (heap-allocated, one per deferred check).
        /// </summary>
        internal struct PendingDestruction
        {
            public uint vesselPid;
            public string recordingId;
            public double capturedUT;
            public Vessel.Situations situation;

            // Orbit (captured from vessel.orbit before destruction)
            public bool hasOrbit;
            public double inclination;
            public double eccentricity;
            public double semiMajorAxis;
            public double lan;
            public double argumentOfPeriapsis;
            public double meanAnomalyAtEpoch;
            public double epoch;
            public string bodyName;

            // Surface position
            public bool hasSurface;
            public SurfacePosition surfacePosition;

            // True when the death was already classified (and stamped) as an
            // EVA-construction disassembly at the synchronous destroy seam. The
            // deferred pass then only attaches the captured terminal data.
            public bool disassembled;
        }

        internal enum DeferredDestructionOutcome
        {
            ConfirmedDestroyed = 0,
            DockingInProgress = 1,
            FalseDestroyReattach = 2
        }

        // Diagnostic logging guards (log once per state transition, not per frame)
        internal HashSet<long> loggedOrbitSegments = new HashSet<long>();
        internal HashSet<long> loggedOrbitRotationSegments = new HashSet<long>();

        // Anchor vessel tracking moved to engine (T25).
        private HashSet<uint> loadedAnchorVessels => engine.loadedAnchorVessels;

        // Phase 6b: Ghost chain evaluation + vessel ghosting
        internal VesselGhoster vesselGhoster;
        internal Dictionary<uint, GhostChain> activeGhostChains;

        // Deferred spawn queue moved to ParsekPlaybackPolicy (#132)
        // Phase F: timelineResourceReplayPausedLogged removed alongside ApplyResourceDeltas.
        private bool wasWarpActive = false; // tracks previous warp state for exit detection
        private double warpStartUT = 0.0;  // UT when warp began — used for facility visual updates
        private bool hasLastWarpCheckpointEvent;
        private RecordingTree lastWarpCheckpointTree;
        private float lastWarpCheckpointRate;
        private double lastWarpCheckpointUT;
        // Camera follow (watch mode) — extracted to WatchModeController
        internal WatchModeController watchMode;
        internal FarWatchController farWatch;
        // The ghost sampler of an automation run (GhostSampleLog.EnvVarName), null in every other game.
        private readonly GhostSampler ghostSampler = GhostSampler.Create();
        private readonly GhostCables ghostCables = new GhostCables(GhostVisualBuilder.FindGhostPartTransform);
        internal WatchModeController WatchModeForSampler => watchMode;
        // The watch warp cap (design-far-watch.md 8.6): near and far watch alike.
        private WatchWarpCapController watchWarpCap;
        internal WatchModeController WatchMode => watchMode;

        // UI
        private Rect windowRect = new Rect(20, 100, 250, 250);
        private bool showUI = false;

        /// <summary>
        /// The toolbar's "is the Parsek UI shown" flag, exposed for in-game tests.
        /// <para>Every window draw in <c>OnGUI</c> sits inside <c>if (showUI)</c>, and nothing
        /// clicks the toolbar in an unattended harness run - so a test that needs a window to
        /// actually DRAW (rather than just flipping its open flag) has to raise this first, and
        /// restore it afterwards. `MissionRevealInGameTests` is the first such test: its subject
        /// is a scroll offset measured from real IMGUI layout rects, which only exist inside a
        /// live draw pass.</para>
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
        /// The main window's live rect. Read by the automation-only <c>UiAction</c> seam verb
        /// (<c>op=describe</c> reports it, <c>op=rect</c> moves it).
        /// <para>Its SIZE is host-controlled: <c>OnGUI</c> passes a fixed
        /// <c>GUILayout.Width(250)</c>, so a written width is replaced on the next draw. A
        /// written POSITION holds, which is what a census needs - the sub-windows seed their
        /// own default position from this rect.</para>
        /// </summary>
        internal Rect MainWindowRectForTesting
        {
            get { return windowRect; }
            set { windowRect = value; }
        }
        private static ToolbarControl toolbarControl;
        private ParsekUI ui;
        private ParsekFlightMapMarkers mapMarkers;
        /// <summary>The flight map markers (null before Start); the seam's ghost marker menu
        /// ops (<c>FarWatch op=markermenu|markerwatch</c>) reach the menu through it.</summary>
        internal ParsekFlightMapMarkers MapMarkers => mapMarkers;

        // Ghost playback engine + policy (T25 extraction)
        internal GhostPlaybackEngine engine;
        internal GhostPlaybackEngine Engine => engine;
        internal ParsekPlaybackPolicy policy;

        // The IGhostPositioner the engine is built with: ghost placement and the positioning caches
        // only it reads (ParsekFlightGhostPositioner). Created on first use; holds only this host.
        private ParsekFlightGhostPositioner positioner;
        internal ParsekFlightGhostPositioner Positioner =>
            positioner ?? (positioner = new ParsekFlightGhostPositioner(this));
        private ParsekFlightPlaybackHost playbackHost;
        private readonly FrameGapWatchdog frameGapWatchdog = new FrameGapWatchdog();
        internal ParsekFlightPlaybackHost PlaybackHost =>
            playbackHost ?? (playbackHost = new ParsekFlightPlaybackHost(this));

        /// <summary>Forwarder for <see cref="ParsekScenario"/>'s rescue pod release
        /// (<see cref="ParsekFlightPlaybackHost.ReleaseRescuePodHold"/>).</summary>
        internal void ReleaseRescuePodHold(uint pid, double currentUT)
        {
            PlaybackHost.ReleaseRescuePodHold(pid, currentUT);
        }
        internal void KeepRescuePodHold(ChainClaimedVessel claim, HashSet<string> takenOut)
        {
            PlaybackHost.KeepRescuePodHold(claim, takenOut);
        }
        private ParsekFlightSpawnHost spawnHost;
        internal ParsekFlightSpawnHost SpawnHost =>
            spawnHost ?? (spawnHost = new ParsekFlightSpawnHost(this));
        private ParsekFlightSurfaceCapture surfaceCapture;
        internal ParsekFlightSurfaceCapture SurfaceCapture =>
            surfaceCapture ?? (surfaceCapture = new ParsekFlightSurfaceCapture(this));

        // GameEvents handlers subscribed in Start / removed in OnDestroy; the bodies live on SurfaceCapture.
        void OnGroundSciencePartDeployed(ModuleGroundSciencePart deployedPart) =>
            SurfaceCapture.OnGroundSciencePartDeployed(deployedPart);
        void OnGroundSciencePartRemoved(ModuleGroundSciencePart removedPart) =>
            SurfaceCapture.OnGroundSciencePartRemoved(removedPart);
        void OnNewVesselCreatedForGroundPart(Vessel v)
        {
            if (v != null && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) return;
            SurfaceCapture.OnNewVesselCreatedForGroundPart(v);
        }
        void OnDeployGroundPart(string partName) => SurfaceCapture.OnDeployGroundPart(partName);
        void OnEditorPartEventForConstructionDrop(ConstructionEventType evt, Part part) =>
            SurfaceCapture.OnEditorPartEventForConstructionDrop(evt, part);
        void OnModuleInventorySlotChanged(ModuleInventoryPart module, int slot) =>
            SurfaceCapture.OnModuleInventorySlotChanged(module, slot);
        void OnEvaConstructionPartAttached(Vessel vessel, Part part) =>
            SurfaceCapture.OnEvaConstructionPartAttached(vessel, part);
        void OnEvaConstructionPartDetached(Vessel vessel, Part part) =>
            SurfaceCapture.OnEvaConstructionPartDetached(vessel, part);
        void OnAfterFlagPlanted(FlagSite flagSite) => SurfaceCapture.OnAfterFlagPlanted(flagSite);

        private ParsekFlightSplitBrancher splitBrancher;
        internal ParsekFlightSplitBrancher SplitBrancher =>
            splitBrancher ?? (splitBrancher = new ParsekFlightSplitBrancher(this));

        // GameEvents handlers subscribed in Start (OnDecoupleNewVesselDuringSplitCheck by the
        // recorder session) and removed in OnDestroy / StopRecording; the bodies live on SplitBrancher.
        void OnCrewBoardVessel(GameEvents.FromToAction<Part, Part> data) => SplitBrancher.OnCrewBoardVessel(data);
        void OnCrewOnEva(GameEvents.FromToAction<Part, Part> data) => SplitBrancher.OnCrewOnEva(data);
        void OnPartCouple(GameEvents.FromToAction<Part, Part> data) => SplitBrancher.OnPartCouple(data);
        void OnPartUndock(Part undockedPart) => SplitBrancher.OnPartUndock(undockedPart);
        void OnVesselsUndocking(Vessel oldVessel, Vessel newVessel) =>
            SplitBrancher.OnVesselsUndocking(oldVessel, newVessel);
        private void OnVesselCreateForGunShot(Vessel created) => SplitBrancher.OnVesselCreate(created);
        // Always subscribed: a decouple of the post-switch watched vessel while nothing records.
        // And a piece off any ship: a recorded ship is not lost while a piece of it stands.
        private void OnDecoupleNewVesselForPostSwitchWatch(Vessel originalVessel, Vessel newVessel)
        {
            policy?.ShipLosses.NotePieceSplit(originalVessel, newVessel);
            PostSwitchAutoRecorder.OnDecoupleNewVesselForPostSwitchWatch(originalVessel, newVessel);
        }
        private void OnPartWillDieForPostSwitchWatch(Part part) => PostSwitchAutoRecorder.NotePartDying(part);
        private void OnPartJointBreakForPostSwitchWatch(PartJoint joint, float breakForce)
        {
            if (breakForce > 0f)
                PostSwitchAutoRecorder.NotePartTornOff(joint?.Child);
        }
        // Always subscribed too: what a recorded ship nobody records loses to this flight.
        private void OnPartWillDieForShipDamage(Part part) =>
            policy?.ShipLosses.NotePartDying(part, sceneChangeInProgress);
        private void OnPartJointBreakForShipDamage(PartJoint joint, float breakForce)
        {
            policy?.ShipLosses.NoteJointBroke(joint, breakForce, sceneChangeInProgress);
            SplitBrancher.OnPartJointBreak(joint, breakForce);
        }
        private void OnPartDeCouple(Part part) => SplitBrancher.OnPartDeCouple(part);
        private void OnDecoupleNewVesselDuringSplitCheck(Vessel originalVessel, Vessel newVessel) =>
            SplitBrancher.OnDecoupleNewVesselDuringSplitCheck(originalVessel, newVessel);

        private ParsekFlightMergeFlow mergeFlow;
        internal ParsekFlightMergeFlow MergeFlow =>
            mergeFlow ?? (mergeFlow = new ParsekFlightMergeFlow(this));
        private ParsekFlightSwitchContinuation switchContinuation;
        internal ParsekFlightSwitchContinuation SwitchContinuation =>
            switchContinuation ?? (switchContinuation = new ParsekFlightSwitchContinuation(this));

        // Switch-segment entry points MapFocusObjectOnSelectPatch, SceneExitInterceptor and the
        // merge flow call; the bodies live on SwitchContinuation.
        internal bool TryEvaluateActiveSwitchSegmentNoOp(
            out string reason, out SwitchSegmentDisposition disposition) =>
            SwitchContinuation.TryEvaluateActiveSwitchSegmentNoOp(out reason, out disposition);
        internal void AutoDiscardNoOpStandaloneSwitchSegment(string reason) =>
            SwitchContinuation.AutoDiscardNoOpStandaloneSwitchSegment(reason);
        internal RecordingStore.SwitchSegmentDiscardDisposition
            DiscardActiveSwitchSegmentAttemptRevertingLiveClone(
                string reason, string screenMessage, string ledgerRecalcReason,
                out string discardReason) =>
            SwitchContinuation.DiscardActiveSwitchSegmentAttemptRevertingLiveClone(
                reason, screenMessage, ledgerRecalcReason, out discardReason);
        internal bool TryEvaluateNoSessionCommittedResumeNoOp(out string reason) =>
            SwitchContinuation.TryEvaluateNoSessionCommittedResumeNoOp(out reason);
        internal void AutoDiscardNoOpNoSessionCommittedResume(string reason) =>
            SwitchContinuation.AutoDiscardNoOpNoSessionCommittedResume(reason);

        // The MergeDialog.OnTreeCommitted handler (subscribed in Start, removed in OnDestroy) and
        // the entry points other types call (by name too: the in-game tests reflect on the private
        // scene-exit discard and finalize); the bodies live on MergeFlow.
        private void OnTreeCommittedFromMergeDialog(RecordingTree tree) => MergeFlow.OnTreeCommittedFromMergeDialog(tree);

        private void OnRouteMovedResource(uint vesselPid, string resourceName, double amount) =>
            ParsekFlightPostSwitchAutoRecord.TakeRouteResource(postSwitchAutoRecord, vesselPid, resourceName, amount);

        private void OnRouteMovedStoredParts(uint vesselPid, string partName, int units, int slots) =>
            ParsekFlightPostSwitchAutoRecord.TakeRouteStoredParts(postSwitchAutoRecord, vesselPid, partName, units, slots);
        public void CommitTreeFlight() => MergeFlow.CommitTreeFlight();
        // The pre-switch dialog's Merge: the player switches away from the active vessel, and
        // leaves the flight scene when the target is unloaded (the far Switch-To reloads FLIGHT).
        internal void CommitTreeFlightAbandoningActiveVessel(bool leavesFlightScene) =>
            MergeFlow.CommitTreeFlight(abandonActiveVessel: true, leavesFlightScene: leavesFlightScene);
        internal bool IsActiveTreeIdleOnPad() => MergeFlow.IsActiveTreeIdleOnPad();
        internal void AutoDiscardIdleActiveTree(string reason) => MergeFlow.AutoDiscardIdleActiveTree(reason);
        internal void AutoDiscardActiveTreeWithMessage(
            string reason,
            string screenMessage,
            string ledgerRecalcReason,
            bool reapSidecars = true) =>
            MergeFlow.AutoDiscardActiveTreeWithMessage(reason, screenMessage, ledgerRecalcReason, reapSidecars);
        internal string LiveRecordingIdForVessel(uint vesselPid) => MergeFlow.LiveRecordingIdForVessel(vesselPid);
        internal void FinalizeTreeOnSceneChangeForCallback(GameScenes scene) =>
            MergeFlow.FinalizeTreeOnSceneChangeForCallback(scene);
        internal void FinalizeTreeOnSceneChangeForTesting(GameScenes scene, double commitUT) =>
            MergeFlow.FinalizeTreeOnSceneChangeForTesting(scene, commitUT);
        private void DiscardActiveTreeForSuppressedSceneExit(
            GameScenes scene,
            double commitUT,
            string suppressReason,
            bool logRecorderState) =>
            MergeFlow.DiscardActiveTreeForSuppressedSceneExit(scene, commitUT, suppressReason, logRecorderState);
        void FinalizeTreeRecordings(RecordingTree tree, double commitUT, bool isSceneExit) =>
            MergeFlow.FinalizeTreeRecordings(tree, commitUT, isSceneExit);

        // UI and test-command entry points; the bodies live on SpawnHost.
        internal void WarpToRecordingEnd(int recordingIndex, string drawnKey = null) =>
            SpawnHost.WarpToRecordingEnd(recordingIndex, drawnKey);
        internal void WarpToDeparture(int recordingIndex, double departureUT, string drawnKey = null) =>
            SpawnHost.WarpToDeparture(recordingIndex, departureUT, drawnKey);
        internal void FastForwardToRecording(Recording rec) => SpawnHost.FastForwardToRecording(rec);
        internal void FastForwardToEventUT(double eventUT, string label) => SpawnHost.FastForwardToEventUT(eventUT, label);
        internal void WarpToNextCraftSpawn() => SpawnHost.WarpToNextCraftSpawn();
        internal void ReadSpawnWarpLosses(JumpLossHover hover, NearbySpawnCandidate cand, double currentUT) =>
            ParsekFlightSpawnHost.ReadSpawnWarpLosses(hover, cand, currentUT);
        internal bool TimeJumpTo(double targetUT) => SpawnHost.TimeJumpTo(targetUT);

        // Entry points other types call on the flight instance; the bodies live on PlaybackHost.
        public void DestroyAllTimelineGhosts(string reason) => PlaybackHost.DestroyAllTimelineGhosts(reason);

        /// <summary>The ghost cleanup reason of a flight scene exit (a quickload included, whose
        /// destination is FLIGHT): <c>scene-change-&lt;destination&gt;</c>. Pure.</summary>
        internal static string SceneChangeGhostCleanupReason(GameScenes destination)
            => "scene-change-" + destination.ToString();
        internal List<ReFlyHoldEntry> HoldReFlyInvokeVessels(
            IList<ReFlyHoldEntry> entries, out int notLive, out int alreadyHeld, double nowUT) =>
            PlaybackHost.HoldReFlyInvokeVessels(entries, out notLive, out alreadyHeld, nowUT);
        internal IEnumerable<RecordingAnchorCandidate> BuildGhostRecordingAnchorCandidatesForRecorder(
            RecordingTree focusTree, string focusedRecordingId, uint focusedVesselPid, double ut) =>
            PlaybackHost.BuildGhostRecordingAnchorCandidatesForRecorder(focusTree, focusedRecordingId, focusedVesselPid, ut);
        internal bool TryResolveGhostCommNetRecordingPosition(
            string recordingId, int indexHint, double ut, out Vector3d worldPos) =>
            PlaybackHost.TryResolveGhostCommNetRecordingPosition(recordingId, indexHint, ut, out worldPos);
        internal void PositionBlockedChainTipGhostForInGameTest(
            GameObject ghost, CelestialBody body, Orbit orbit, Quaternion surfaceRelativeRotation,
            double holdLat, double holdLon, double holdAlt, double ut) =>
            PlaybackHost.PositionBlockedChainTipGhostForInGameTest(
                ghost, body, orbit, surfaceRelativeRotation, holdLat, holdLon, holdAlt, ut);
        internal void ClearGhostSkipReasonLogStateForTesting() => PlaybackHost.ClearGhostSkipReasonLogStateForTesting();

        // Accessors for WatchModeController (delegates need host services)
        internal bool ShouldLoopPlaybackForWatch(Recording rec) => GhostPlaybackEngine.ShouldLoopPlayback(rec);
        internal double GetLoopIntervalSecondsForWatch(Recording rec, int recIdx = -1)
        {
            return PlaybackHost.GetLoopIntervalSeconds(rec, recIdx);
        }
        internal bool TryGetLoopScheduleForWatch(
            Recording rec,
            int recIdx,
            out double playbackStartUT,
            out double scheduleStartUT,
            out double duration,
            out double intervalSeconds)
            => PlaybackHost.TryGetLoopSchedule(rec, recIdx,
                out playbackStartUT, out scheduleStartUT, out duration, out intervalSeconds);
        internal bool TryComputeLoopPlaybackUTForWatch(
            Recording rec, double currentUT,
            out double loopUT, out long cycleIndex, out bool inPauseWindow,
            int recIdx = -1)
        {
            return PlaybackHost.TryComputeLoopPlaybackUT(rec, currentUT,
                out loopUT, out cycleIndex, out inPauseWindow, recIdx);
        }
        // Mission loop-unit watch sync (Phase D2): resolve a watched member's span loopUT so
        // watch entry syncs ghost visuals at the same clock the engine renders the member at.
        // Returns false (loopUT = currentUT) for non-unit-member / non-looping watch.
        internal bool TryResolveUnitMemberPlaybackUTForWatch(
            int recordingIndex, double currentUT, double memberStartUT, double memberEndUT, out double loopUT,
            long copyCycle = -1)
            => engine.TryResolveUnitMemberPlaybackUT(
                recordingIndex, currentUT, memberStartUT, memberEndUT, copyCycle, out loopUT, out _);
        // Debris that rides its looping parent: the clock the engine draws it at. Only start / end
        // UTs and loop flags are read, which the committed rows and the engine's own list share.
        internal bool TryResolveLoopRiderPlaybackUTForWatch(
            int recordingIndex, double currentUT, long copyCycle, out double loopUT)
            => engine.TryResolveLoopRiderPlaybackUT(
                recordingIndex, PlaybackRows.All, currentUT,
                ParsekSettings.Current?.autoLoopIntervalSeconds ?? LoopTiming.DefaultLoopIntervalSeconds,
                copyCycle, out loopUT, out _);
        internal GhostPlaybackLogic.LoopUnitSet cachedLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;

        /// <summary>
        /// Read-only accessor on the current frame's cached loop unit set.
        /// Exposed for <see cref="Parsek.Display.GhostTrajectoryPolylineRenderer"/>'s
        /// DDOL Driver (mirrors <c>ParsekTrackingStation.CurrentCachedLoopUnits</c>).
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

        // Phase 4 decision-only shadow (design §6.7): the flight-map scene adapter the
        // ShadowRenderDriver runs the new pipeline against. The shadow is always enabled
        // (ShadowRenderDriver.Enabled is always true now that 8e S4 dropped the director-drive gate;
        // the Director pipeline is unconditional).
        internal readonly MapRender.MapViewScene mapViewScene = new MapRender.MapViewScene();
        internal GhostCommNetManager ghostCommNet;
        internal readonly Dictionary<string, int> reFlyAnchorHoldStartFrameByAnchor =
            new Dictionary<string, int>(StringComparer.Ordinal);
        internal readonly Dictionary<string, int> reFlyAnchorHoldCountsThisFrame =
            new Dictionary<string, int>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> reFlyAnchorHoldReasonsThisFrame =
            new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly List<string> reFlyAnchorHoldReleaseScratch = new List<string>();
        internal int reFlySettlePoseLogActiveFrame = -1;
        // Scene-scoped; cleared alongside TerrainCacheBuckets.Clear() in OnSceneChangeRequested.
        internal static readonly Dictionary<string, TerrainCorrector.TailLiftPlan> s_tailLiftPlanCache =
            new Dictionary<string, TerrainCorrector.TailLiftPlan>();
        internal static readonly Dictionary<string, string> s_tailLiftPlanTerminalBodyCache =
            new Dictionary<string, string>();
        // P2 review (PR #706): the manual-preview Recording (recorder.CaptureAtStop)
        // is never added to RecordingStore.CommittedRecordings, so the tail-lift
        // resolver would log recording-missing every frame and skip the lift.
        // RegisterPreviewRecordingForTailLift registers the preview source and
        // StopPlayback clears it, so ResolveTailLiftPlan can find it.
        internal static Recording s_previewRecordingForTailLift;

        void OnEnable()
        {
            // ParsekFlight is a single FLIGHT-scene addon; clear scene-scoped Re-Fly stability state on entry.
            ReFlySettleStabilityTracker.Reset();
            reFlyAnchorHoldStartFrameByAnchor.Clear();
            reFlyAnchorHoldCountsThisFrame.Clear();
            reFlyAnchorHoldReasonsThisFrame.Clear();
            reFlyAnchorHoldReleaseScratch.Clear();
            reFlySettlePoseLogActiveFrame = -1;
        }

        // S9: true when this instance started in an inert game mode (ParsekGameModeGate)
        // and removed itself before subscribing to anything.
        private bool inertForGameMode;

        void Start()
        {
            GhostAudioCensus.ResetForScene();
            // S9 game-mode gate: in a mission / scenario game the flight controller never
            // becomes Instance, subscribes nothing, builds no UI or toolbar button, and
            // removes itself, so no recorder, auto-record trigger, ghost or map presence runs.
            if (ParsekGameModeGate.CheckInert("ParsekFlight.Start"))
            {
                inertForGameMode = true;
                enabled = false;
                Destroy(this);
                return;
            }

            Instance = this;
            PlaybackRows.Clear();
            Log("Parsek Flight loaded.");

            GameEvents.onGameSceneLoadRequested.Add(OnSceneChangeRequested);
            GameEvents.onHideUI.Add(OnHideUIForRewatchOverlay);
            GameEvents.onShowUI.Add(OnShowUIForRewatchOverlay);
            GameEvents.onFlightReady.Add(OnFlightReady);
            GameEvents.onVesselWillDestroy.Add(OnVesselWillDestroy);
            GameEvents.onVesselSituationChange.Add(OnVesselSituationChange);
            GameEvents.onStageActivate.Add(OnStageActivate);
            GameEvents.onCrewOnEva.Add(OnCrewOnEva);
            GameEvents.onCrewBoardVessel.Add(OnCrewBoardVessel);
            GameEvents.onVesselGoOnRails.Add(OnVesselGoOnRails);
            GameEvents.onVesselGoOffRails.Add(OnVesselGoOffRails);
            GameEvents.onVesselLoaded.Add(OnVesselLoaded);
            GameEvents.onVesselUnloaded.Add(OnVesselUnloaded);
            GameEvents.onVesselSOIChanged.Add(OnVesselSOIChanged);
            GameEvents.onPartCouple.Add(OnPartCouple);
            GameEvents.onPartUndock.Add(OnPartUndock);
            GameEvents.onVesselsUndocking.Add(OnVesselsUndocking);
            GameEvents.onPartWillDie.Add(OnPartWillDieForPostSwitchWatch);
            GameEvents.onPartJointBreak.Add(OnPartJointBreakForPostSwitchWatch);
            GameEvents.onPartDeCoupleNewVesselComplete.Add(OnDecoupleNewVesselForPostSwitchWatch);
            GameEvents.onPartWillDie.Add(OnPartWillDieForShipDamage);
            GameEvents.onPartJointBreak.Add(OnPartJointBreakForShipDamage);
            GameEvents.onPartDeCouple.Add(OnPartDeCouple);
            GameEvents.onGroundSciencePartDeployed.Add(OnGroundSciencePartDeployed);
            GameEvents.onGroundSciencePartRemoved.Add(OnGroundSciencePartRemoved);
            GameEvents.onNewVesselCreated.Add(OnNewVesselCreatedForGroundPart);
            GameEvents.onDeployGroundPart.Add(OnDeployGroundPart);
            GameEvents.onEditorPartEvent.Add(OnEditorPartEventForConstructionDrop);
            GameEvents.onModuleInventorySlotChanged.Add(OnModuleInventorySlotChanged);
            GameEvents.OnEVAConstructionModePartAttached.Add(OnEvaConstructionPartAttached);
            GameEvents.OnEVAConstructionModePartDetached.Add(OnEvaConstructionPartDetached);
            GameEvents.onVesselChange.Add(OnVesselSwitchComplete);
            GameEvents.onVesselSwitchingToUnloaded.Add(OnVesselSwitchingToUnloaded);
            GameEvents.onVesselWasModified.Add(OnVesselWasModified);
            GameEvents.onVesselCreate.Add(OnVesselCreateForGunShot);
            GameEvents.onTimeWarpRateChanged.Add(OnTimeWarpRateChanged);
            MergeDialog.OnTreeCommitted += OnTreeCommittedFromMergeDialog;
            Logistics.RouteCargoMoves.ResourceMoved += OnRouteMovedResource;
            Logistics.RouteCargoMoves.StoredPartsMoved += OnRouteMovedStoredParts;
            GameEvents.afterFlagPlanted.Add(OnAfterFlagPlanted);
            GameEvents.onGamePause.Add(OnGamePause);
            GameEvents.onGameUnpause.Add(OnGameUnpause);
            Camera.onPreCull += OnCameraPreCull;
            StartCoroutine(PostPhysicsPoseCaptureLoop());
            scienceHoldings = new ScienceHoldingsTracker();
            scienceHoldings.Subscribe();
            crewSeating = new CrewSeatingTracker();
            crewSeating.Subscribe();
            crewTakenOut = new CrewTakenOutTracker();
            crewTakenOut.Subscribe();

            CaptureFreshRolloutVesselPidIfApplicable();

            ui = ParsekWindowSet.BuildUI(this);
            mapMarkers = new ParsekFlightMapMarkers(this);

            // Camera follow (watch mode)
            watchMode = new WatchModeController(this);
            // Far watch (camera drone, design-far-watch.md); reachable only through the seam in step 2.
            farWatch = new FarWatchController(this);
            GameEvents.onVesselSwitching.Add(OnVesselSwitchingForFarWatch);
            watchWarpCap = new WatchWarpCapController(this);

            // Ghost playback engine + policy (T25 extraction)
            engine = new GhostPlaybackEngine(Positioner);
            // Tracing-only attitude residual source (GhostRenderTrace AfterUpdate dRotDeg=).
            GhostRenderTrace.ExpectedAttitudeSource = Positioner.TryResolveRecordedAttitudeForTrace;
            engine.OnLoopCameraAction += watchMode.HandleLoopCameraAction;
            engine.OnOverlapCameraAction += watchMode.HandleOverlapCameraAction;
            engine.OnGhostObjectDestroying += watchMode.HandleGhostObjectDestroying;
            engine.ResolveWatchedBranchContinuation = watchMode.FindWatchedBranchContinuation;
            engine.WatchesVessel = watchMode.WatchesVessel;
            engine.IsWatchedGhostStateResolver = (recordingIndex, state) =>
                watchMode != null && watchMode.IsWatchedGhostState(recordingIndex, state);
            engine.ResolvePlaybackDistanceOverride = Positioner.ResolvePlaybackDistanceForEngine;
            engine.ResolvePlaybackActiveVesselDistanceOverride = Positioner.ResolvePlaybackActiveVesselDistanceForEngine;
            engine.ResolvePlaybackPlace =
                (int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, out Vector3d place)
                    => Positioner.TryResolvePlaybackWorldPosition(index, traj, state, playbackUT, out place);
            engine.ResolveHeldGhostPlace = PlaybackHost.TryResolveHeldGhostPlace;
            engine.CoastLineEndGhost = PlaybackHost.TryCoastLineEndGhost;
            // Copies of one re-aimed loop member fly different windows.
            engine.ResolveCopyTrajectory = PlaybackHost.ResolveCopyTrajectory;
            // Mission Rewatch countdown (owner ruling 2026-12-01): the rewatched root's ghost is
            // drawn standing at its first point before its start.
            engine.IsPreStartHeld = idx => farWatch != null && farWatch.IsRewatchRootIndex(idx);
            // A part a kerbal placed whose recording starts before its first sample stands at
            // that sample from its placement on (todo PLACED-PART-GHOST-LATE-START).
            engine.IsPlacedGroundPart = GroundPartPlacement.IsCommittedPlacedPartMember;
            // A chain seam hands the ended piece's ghost to the next piece (todo SEAM-GHOST-HANDOVER).
            engine.ResolveSeamHandoverPair = idx => PlaybackHost.ResolveSeamHandoverPair(idx);
            // A breakup's ending explodes only the parts no piece carries on.
            engine.ResolvePartsCarriedOn = BreakupCarriedParts.OfEnding;
            engine.ResolvePartsOfNextShips = BreakupCarriedParts.OfNextShips;
            policy = new ParsekPlaybackPolicy(engine, this);
            // Phase 8d.0: route the per-frame map-presence tick through the scene adapter. The seam
            // delegates verbatim to policy.CheckPendingMapVessels; relocating the body is Phase 8d.1.
            mapViewScene.SetPresenceDriver(policy);

            // The committed list is restructured mid-session (optimizer merges / splits on a
            // tree commit, the Re-Fly origin splitter, deletes); every index-keyed slot here
            // must shift with it.
            RecordingStore.CommittedRecordingRemoving += OnCommittedRecordingRemoving;
            RecordingStore.CommittedRecordingRemoved += OnCommittedRecordingRemoved;
            RecordingStore.CommittedRecordingInserted += OnCommittedRecordingInserted;

            // Clean up any orphaned toolbar from rapid scene transitions (e.g. rewind)
            if (toolbarControl != null)
            {
                toolbarControl.OnDestroy();
                Destroy(toolbarControl);
                toolbarControl = null;
            }

            toolbarControl = gameObject.AddComponent<ToolbarControl>();
            toolbarControl.AddToAllToolbars(
                // A show reopens the layout the last hide remembered (ParsekWindowLayout).
                () => ShowParsekWindowsFromToolbar(),
                // The toolbar button closes the main window like its Close button, so every
                // Parsek window closes with it, remembering the layout for the next show.
                // Skipped when the main window was already closed: CloseMainWindow's SetFalse
                // fires this callback too.
                () =>
                {
                    bool wasShown = showUI;
                    if (wasShown) ui?.RememberLayout("toolbar", windowRect);
                    showUI = false;
                    if (wasShown) ui?.CloseAllSubWindows("toolbar");
                },
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW,
                MODID, "parsekButton",
                "Parsek/Textures/parsek_64",
                "Parsek/Textures/parsek_32",
                MODNAME
            );

            ui.CloseMainWindow = () =>
            {
                showUI = false;
                if (toolbarControl != null) toolbarControl.SetFalse();
            };
            ui.MainWindowId = GetInstanceID;
            ParsekWindowsHost.Register(this, HideParsekWindows, ShowParsekWindows);
        }

        void Update()
        {
            // Frame-latched Basic / Advanced UI mode apply (design 7.2). Unity runs Update
            // before OnGUI, so latching here gives every UiSurfaceVisibility gate one
            // stable mode across this frame's Layout and Repaint passes. Ahead of the
            // teardown early-out on purpose: the main window can still draw on a frame
            // where the rest of Update stands down.
            ParsekUI.ApplyPendingUiComplexityModeIfAny();

            // After OnSceneChangeRequested, the scene is tearing down — skip all processing
            // to prevent ghost spawns and other work into the dying scene.
            if (sceneChangeInProgress) return;

            // A long frame is logged with the GC, frame work and playback flags pass numbers of
            // the gap (todos PLAYBACK-FLAGS-STALL-UNTIMED, REWATCH-UNEXPLAINED-SHORT-STALLS). The
            // timed scopes here, in LateUpdate and in OnGUI are the frame work it names.
            frameGapWatchdog.Tick(FlightRecorder.GetFrameCount(), PlaybackHost.LastPlaybackFlagsPass);
            using var updateWork = frameGapWatchdog.Time(FrameWorkPart.Update);

            // Far watch per-frame waits and the camera net (design-far-watch.md 7.5).
            farWatch?.Update();
            // The watch warp cap: a rate above it goes down while a ghost is watched.
            watchWarpCap?.Tick();
            // The audio census's due sample after a near ghost build (todo REWATCH-EVA-BLEEP).
            GhostAudioCensus.Tick();

            // Frame F+1 of a Real Spawn Control placement jump: FixedUpdate has run since the
            // clock set, so body rotation and Zup are the new clock's.
            TimeJumpManager.TickPendingPlacement(recorder, backgroundRecorder);

            // A rewind's pending UT adjustment means Planetarium still reads the pre-rewind
            // future: never pass a committed row on that clock.
            if (!RecordingStore.RewindUTAdjustmentPending)
            {
                double flightClockUT = Planetarium.GetUniversalTime();
                committedMilestoneClock.Advance(flightClockUT);
                // An unready clock reads 0: seeding there would make the first crossing window
                // fold all history (and repair a building the live tree knocked down).
                if (flightClockUT > 0.0)
                {
                    flightLedgerClock.Advance(flightClockUT);
                    // After the cursor, so every row up to this clock is already applied.
                    if (ReleaseKerbalHoldsAtFlightClock(flightClockUT))
                        flightLedgerClock.NoteRecalculated(flightClockUT);
                }
            }

            // Vessel name decisions re-applied when the committed set moved or (1 Hz) the
            // live tree gained a leg (vessel names design 7.4). Inert with no decision.
            VesselNameStore.SelfHealTick(inFlight: true, realtime: Time.realtimeSinceStartup);
            // Alarms kept across a rewind follow their ships (flight recorder design 14.1).
            AlarmShipLinks.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);
            KerbalAlarmClockAlarms.Tick(Time.realtimeSinceStartup, GhostMapPresence.IsGhostOrDroneVessel);
            // The post-load live write pass (design 7.6 step 2), once the flight is ready and
            // no Re-Fly strip is still pending (RewindInvoker runs it itself after its strip).
            VesselNameLiveSync.FlightHostTick(Time.realtimeSinceStartup);

            // Defensive clear for any prior-frame entries that did not reach
            // the camera pre-cull hook (for example, scene/camera teardown).
            if (ghostPosEntries.Count > 0)
                ghostPosEntries.Clear();

            ClearStaleConfirmations();
            SwitchContinuation.HandleMissedVesselSwitchRecovery();

            SplitBrancher.HandleTreeDockMerge();
            SplitBrancher.HandleTreeBoardMerge();
            SplitBrancher.HandleUnconfirmedBoardingStop();

            HandleAtmosphereBoundarySplit();
            HandleAltitudeBoundarySplit();
            HandleSoiChangeSplit();
            HandleTreeBackgroundFlush();
            SplitBrancher.RecordFiredShots("update");

            // Background recorder: update on-rails background vessels, split checks, TTL
            if (backgroundRecorder != null)
            {
                double bgUT = Planetarium.GetUniversalTime();
                backgroundRecorder.UpdateOnRails(bgUT);
                backgroundRecorder.ProcessPendingSplitChecks();
                List<uint> endedDebrisPids = backgroundRecorder.CheckDebrisTTL(bgUT);
                DisarmPostSwitchWatchForEndedDebris(endedDebrisPids);
            }
            CheckActiveDebrisLifetime(Planetarium.GetUniversalTime());

            SplitBrancher.HandleJointBreakDeferredCheck();
            SplitBrancher.TickCrashCoalescer();
            SpawnedHarvesterRestore.Tick();

            // Skip auto-record and chain handlers while a split is being processed
            if (pendingSplitInProgress)
            {
                if (ParsekLog.IsVerboseEnabled)
                    ParsekLog.VerboseRateLimited("Flight", "update_split_suppressed", "Update suppressed: pendingSplitInProgress");
                // Still run playback and input
                HandleInput();
                if (isPlaying) PlaybackHost.UpdatePlayback();
                using (frameGapWatchdog.Time(FrameWorkPart.Playback))
                    PlaybackHost.UpdateTimelinePlaybackViaEngine();
                TimeJumpManager.TickPlacementWatch();
                SpawnHost.TickSpawnWarpWatch();
                return;
            }

            PostSwitchAutoRecorder.HandleDeferredAutoRecordEva();

            // Science data changes of the loaded tree vessels (about 1 Hz; skipped above while
            // a split is being processed, so the vessel -> recording map is settled).
            scienceHoldings?.Tick(activeTree, recorder, Time.realtimeSinceStartup, Time.frameCount);
            crewSeating?.Tick(activeTree, recorder, Time.realtimeSinceStartup, Time.frameCount);
            crewTakenOut?.Tick(activeTree, recorder, Time.realtimeSinceStartup, Time.frameCount);

            HandleInput();

            if (isPlaying)
            {
                PlaybackHost.UpdatePlayback();
            }

            using (frameGapWatchdog.Time(FrameWorkPart.Playback))
                PlaybackHost.UpdateTimelinePlaybackViaEngine();
            TimeJumpManager.TickPlacementWatch();
            SpawnHost.TickSpawnWarpWatch();
            SpawnHost.UpdateProximityCheck();
        }

        /// <summary>
        /// Re-applies ghost positions after FloatingOrigin has shifted all registered
        /// objects. Without this, ghosts would be displaced by one frame each time
        /// the floating origin shifts, causing erratic visual behavior during flight.
        /// </summary>
        void LateUpdate()
        {
            if (sceneChangeInProgress) return;
            using var lateUpdateWork = frameGapWatchdog.Time(FrameWorkPart.LateUpdate);

            // Ghost icon popup: check for outside clicks (runs after UI event processing)
            Patches.GhostIconClickPatch.CheckOutsideClick();
            // Flight map ghost marker menu: map closed, Escape, pause, ghost gone, outside press.
            mapMarkers?.TickGhostMarkerMenu();

            PlaybackHost.ApplyGhostPosEntries(GhostPositionReapplyPhase.LateUpdate);

            PlaybackHost.ClampGhostsToTerrain(GhostPositionReapplyPhase.LateUpdate);
            ghostLateUpdateReapplyFrame = Time.frameCount;
            GhostHullMarkerPass.Run(engine, activeGhostChains, vesselGhoster,
                PlaybackHost.claimedVesselHoldGhosts, PlaybackHost.siblingHoldGhosts);
            // After the ghosts are placed for this frame: the far watch's drone-to-ghost check.
            farWatch?.SampleGhostDeviation();
            PlaybackHost.SampleGhostsNearVessels();

            PlaybackHost.LogReFlySettleActiveVesselPoseIfArmed("late-update", Time.frameCount);

            watchMode.UpdateWatchCamera();
            watchMode.TickCameraTools();
            // After the watch camera is driven: the far watch's camera carry check (7.7).
            farWatch?.SampleCameraCarry();
            // Last: a mode ease or an SOI turn may have written the angles above.
            watchMode.SampleMapOpenView();
            watchMode.SampleScreenMarkers();
            ghostSampler?.Sample(this);
        }

        private void OnCameraPreCull(Camera camera)
        {
            if (sceneChangeInProgress)
                return;

            int frame = Time.frameCount;
            GhostCameraPreCullAction action = ResolveGhostCameraPreCullAction(
                frame, ghostLateUpdateReapplyFrame, ghostPreCullReapplyFrame, ghostPosEntries.Count);
            if (action == GhostCameraPreCullAction.KeepForLateUpdate)
            {
                // A camera rendered between Update and LateUpdate (stock crew portraits
                // call Camera.Render() from a coroutine every 0.10-0.15 s). The entries
                // still carry this frame's FloatingOrigin reapply and terrain clamp, so
                // they must survive until LateUpdate consumes them.
                if (ParsekLog.IsVerboseEnabled)
                {
                    ParsekLog.VerboseRateLimited(
                        "Playback",
                        "ghost-camera-pre-cull-before-late-update",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Ghost camera pre-cull before LateUpdate: kept {0} reapply entries for LateUpdate (camera={1})",
                            ghostPosEntries.Count,
                            camera != null ? camera.name : "<null>"),
                        5.0);
                }
                return;
            }
            if (action != GhostCameraPreCullAction.RunAndConsume)
            {
                DrawGhostCables(frame);
                watchMode.PlaceMountedCameraForPicture(camera);
                return;
            }

            ghostPreCullReapplyFrame = frame;
            PlaybackHost.ApplyGhostPosEntries(GhostPositionReapplyPhase.CameraPreCull);
            PlaybackHost.ClampGhostsToTerrain(GhostPositionReapplyPhase.CameraPreCull);
            ghostPosEntries.Clear();
            DrawGhostCables(frame);
            watchMode.PlaceMountedCameraForPicture(camera);
        }

        /// <summary>Once a frame, with the ghosts where this frame's picture shows them.</summary>
        private void DrawGhostCables(int frame)
        {
            // Not the camera being culled: the first one is a sky camera, which stands near the scene's origin.
            Camera camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            if (engine != null && frame == ghostLateUpdateReapplyFrame)
                ghostCables.Draw(engine.ghostStates, engine.overlapGhosts, PlaybackRows.All, camera, frame);
        }

        /// <summary>
        /// In-game test seam: positions <paramref name="ghost"/> at a surface pose through
        /// the production surface path, registering its LateUpdate reapply entry exactly as
        /// playback does. Not called by any player path.
        /// </summary>
        internal void PositionGhostAtSurfaceForInGameTest(
            GameObject ghost, SurfacePosition surfPos, string recordingId)
        {
            Positioner.PositionGhostAtSurface(ghost, surfPos, allowActivation: false, recordingId: recordingId);
        }

        internal int PendingGhostPosEntryCountForInGameTest => ghostPosEntries.Count;

        void OnGUI()
        {
            using var guiWork = frameGapWatchdog.Time(FrameWorkPart.Gui);
            // The Esc / pause overlay lives on KSP's Canvas and sorts above
            // our IMGUI layer, so without this gate the custom map markers,
            // watch-mode HUD, ghost labels, and Parsek windows render on top
            // of the pause menu. Stock vessel labels hide automatically
            // because they live on the same Canvas as the overlay; ours do
            // not. Skip both Layout and Repaint passes so layout-driven sizes
            // don't flicker between events while paused.
            // A press on a Parsek window may read or move the watch camera, and the picture's
            // mounted camera view is still on it (WatchModeController.MountedCamera).
            Event inputEvent = Event.current;
            if (inputEvent != null && (inputEvent.isMouse || inputEvent.isKey))
                watchMode.RestoreOrbitCameraForLogic();
            // The UI-scale lock sweep runs before the pause gate so a window hidden by
            // the pause menu never leaves the game input locked.
            ParsekUiScale.SweepStaleLocks();
            // The Mission Rewatch entry curtain (black until the pad framing is on screen) is drawn
            // first, before the pause gate returns, so an open pause menu never uncovers the drone's
            // parking orbit.
            farWatch?.DrawRewatchCurtain();
            if (PauseMenuGate.IsPauseMenuOpen())
            {
                // The Watching box is hidden under the pause menu: free its click block.
                watchMode.ReleaseWatchOverlayInput("pause-menu");
                return;
            }

            // Map markers and ghost labels are projected from world positions in
            // physical pixels and stay unscaled (UI-scale ruling 2026-11-04).
            // The pass runs before the Parsek windows draw, so it sees a press before their
            // window functions do: it is handed the window under a MouseDown to leave it alone.
            if (MapView.MapIsEnabled)
            {
                Event guiEvent = Event.current;
                int parsekWindowUnderPress = guiEvent != null && guiEvent.type == EventType.MouseDown
                    ? ParsekUiScale.DrawnWindowIdAt(guiEvent.mousePosition)
                    : -1;
                mapMarkers.DrawMapMarkers(parsekWindowUnderPress);
            }

            // A Parsek dialog is uGUI and every Parsek window is IMGUI, which always paints
            // over it: the windows and the Watching box step aside while one stands
            // (ParsekDialogGate). Markers and ghost labels stay, as world-anchored marks.
            bool parsekDialogOpen = ParsekDialogGate.IsParsekDialogOpen();

            // Mission Rewatch (design-mission-rewatch.md 2, step 3): the Watching box reads
            // "Rewatching: ..." while Watching; it stays hidden under the entry curtain, during the
            // end countdown and the leave, and while F2 hides the game's UI.
            RewatchOverlayMode rewatchOverlay = RewatchHooks.CallOverlayFacts().Mode;
            bool rewatchBoxHidden = RewatchOverlayHidden(rewatchOverlay,
                farWatch != null && farWatch.IsRewatchCurtainDrawn, uiHiddenByF2);
            NoteRewatchOverlay(rewatchOverlay, rewatchBoxHidden);
            if (watchMode.IsWatchingGhost && !parsekDialogOpen)
            {
                if (rewatchBoxHidden)
                {
                    watchMode.ReleaseWatchOverlayInput("rewatch-overlay-hidden");
                }
                else
                {
                    using (ParsekUiScale.BeginHost("WatchOverlay"))
                        watchMode.DrawWatchModeOverlay();
                }
            }
            else if (parsekDialogOpen)
            {
                watchMode.ReleaseWatchOverlayInput("parsek-dialog");
            }
            else
            {
                watchMode.ReleaseWatchOverlayInput("not-drawn");
            }

            if (showUI && !parsekDialogOpen)
            {
                using (ParsekUiScale.BeginHost("Flight"))
                    DrawFlightWindows();
            }
            else if (!showUI && !parsekDialogOpen && !uiHiddenByF2 && RewatchHooks.CallIsInVisitFlight())
            {
                // A rewatch's F opens the Profile window with the main window closed: it draws alone.
                using (ParsekUiScale.BeginHost("Flight"))
                    ui.DrawMissionProfileWindowIfOpen(windowRect);
            }
        }

        // Every Parsek window in FLIGHT, inside the UI-scale host scope: the rects, the
        // after-draw hover checks and the screen clamps all read scaled-root units here.
        private void DrawFlightWindows()
        {
            windowRect = ParsekUiScale.ContentSizedRequest(windowRect, Event.current.type);
            var mainWindowStyle = ui.GetMainWindowStyle();
            if (mainWindowStyle == null)
                return;

            ParsekUI.ResetWindowGuiColors(out Color prevColor, out Color prevBackgroundColor, out Color prevContentColor);
            try
            {
                windowRect = ParsekUiScale.Window(
                    GetInstanceID(),
                    windowRect,
                    ui.DrawWindow,
                    "Parsek",
                    mainWindowStyle,
                    GUILayout.Width(250)
                );
            }
            finally
            {
                ParsekUI.RestoreWindowGuiColors(prevColor, prevBackgroundColor, prevContentColor);
            }
            ui.LogMainWindowPosition(windowRect);
            ui.DrawRecordingsWindowIfOpen(windowRect);
            ui.DrawTimelineWindowIfOpen(windowRect);
            ui.DrawKerbalsWindowIfOpen(windowRect);
            ui.DrawLogisticsWindowIfOpen(windowRect);
            ui.DrawStructureWindowIfOpen(windowRect);
            ui.DrawSettingsWindowIfOpen(windowRect);
            ui.DrawSpawnControlWindowIfOpen(windowRect);
            ui.DrawTestRunnerWindowIfOpen(windowRect, this);
        }

        void OnDestroy()
        {
            ParsekUiScale.ReleaseAllScaledLocks("flight-destroy");
            SpawnedHarvesterRestore.Clear("flight-destroy");
            if (inertForGameMode)
                return; // never subscribed, never became Instance (S9 game-mode gate)
            Instance = null;
            BorrowedFocus.Reset("flight-destroy");
            PostPhysicsPoseCache.Clear();
            TimeJumpManager.DropPendingPlacement("scene-change");
            // #267: clear the static restore-reentrancy guard. The restore coroutines
            // set it true and clear it in a finally, but Unity abandons a running
            // coroutine when the MonoBehaviour is destroyed (scene change) WITHOUT
            // running the finally — so a mid-restore scene exit would leave the static
            // flag stuck true, and the next scene's fresh ParsekFlight would inherit it
            // (suppressing the OnFlightReady merge dialog and tripping
            // ReentrancyGuard_ClearedAfterRestore). The next scene re-schedules its own
            // restore from scratch, so clearing here is always safe.
            if (restoringActiveTree)
                ParsekLog.Info("Flight", "OnDestroy: clearing stale restoringActiveTree guard (coroutine aborted by destroy)");
            restoringActiveTree = false;
            ParsekLog.Info("Flight", "OnDestroy: cleaning up ParsekFlight");
            Camera.onPreCull -= OnCameraPreCull;
            ghostCables.Clear();
            GhostRenderTrace.ExpectedAttitudeSource = null;
            scienceHoldings?.Unsubscribe();
            crewSeating?.Unsubscribe();
            crewTakenOut?.Unsubscribe();
            // First, before anything below can throw: a dead instance left on these static
            // events would run ahead of the next scene's ParsekFlight and abort its reindex.
            RecordingStore.CommittedRecordingRemoving -= OnCommittedRecordingRemoving;
            RecordingStore.CommittedRecordingRemoved -= OnCommittedRecordingRemoved;
            RecordingStore.CommittedRecordingInserted -= OnCommittedRecordingInserted;
            PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("ParsekFlight destroyed");

            ParsekWindowsHost.Unregister(this);
            if (toolbarControl != null)
            {
                ParsekLog.Info("Flight", "OnDestroy: destroying toolbar control");
                toolbarControl.OnDestroy();
                Destroy(toolbarControl);
                toolbarControl = null;
            }

            UnregisterGameEvents();
            packStates.Clear();

            if (ghostCommNet != null)
            {
                ghostCommNet.Shutdown("ParsekFlight destroyed");
                ghostCommNet = null;
            }

            // Clean up decouple listener if still active
            if (decoupleCreatedVessels != null)
            {
                GameEvents.onPartDeCoupleNewVesselComplete.Remove(OnDecoupleNewVesselDuringSplitCheck);
                decoupleCreatedVessels = null;
                decoupleControllerStatus = null;
                decoupleCreatedTrajectoryPoints = null;
            }
            decoupleOriginByNewPid.Clear();
            pendingDeferredSplitCheckTrigger = DeferredSplitCheckTrigger.None;
            pendingSplitTriggerUT = double.NaN;

            // Clean up background recorder if active
            if (backgroundRecorder != null)
            {
                ParsekLog.Info("Flight", "OnDestroy: cleaning up background recorder");
                Patches.PhysicsFramePatch.BackgroundRecorderInstance = null;
                backgroundRecorder = null;
            }

            // Clear tree destruction dialog guard
            treeDestructionDialogPending = false;

            // Clean up recording if active
            if (IsRecording)
            {
                ParsekLog.Info("Flight", "OnDestroy: force-stopping active recording");
                // Scene teardown: the vessel may already be half destroyed, so no final sample.
                recorder.ForceStop(sampleFinalPoint: false);
            }
            PlaybackHost.StopPlayback();
            watchMode.ExitWatchMode(endReason: WatchEndWarp.KeepSceneExit);
            InputLockManager.RemoveControlLock(WatchModeController.WatchModeLockId); // safety net
            InputLockManager.RemoveControlLock(WatchModeController.MountedCameraLockId); // safety net
            WatchOverlayBox.RemoveLockSafe(); // safety net: the Watching box's click block

            // Phase 6b: Clean up ghost chain state
            PlaybackHost.ClearClaimedVesselHoldGhosts("scene-teardown");
            vesselGhoster?.CleanupAll();
            vesselGhoster = null;
            reFlyInvokeHolds.Clear();
            activeGhostChains = null;

            // Remove ghost map ProtoVessels on scene teardown
            GhostMapPresence.RemoveAllGhostVessels("scene-cleanup", sceneTeardown: true);

            // Unsubscribe camera events before policy/engine disposal
            if (engine != null)
            {
                engine.OnLoopCameraAction -= watchMode.HandleLoopCameraAction;
                engine.OnOverlapCameraAction -= watchMode.HandleOverlapCameraAction;
                engine.OnGhostObjectDestroying -= watchMode.HandleGhostObjectDestroying;
            }

            // Clean up engine + policy (engine.Dispose calls DestroyAllGhosts internally)
            policy?.Dispose();
            engine?.Dispose();

            // Clear ParsekFlight-local state after engine disposal
            Positioner.ClearOrbitPlaybackCaches();
            loggedOrbitSegments.Clear();
            loggedOrbitRotationSegments.Clear();
            nearbySpawnCandidates.Clear();
            proximityVelocitySamples.Clear();
            notifiedSpawnRecordingIds.Clear();
            loggedRelativeStart.Clear();
            loggedRecordedRelativeStart.Clear();
            loggedRelativeBodyFixedPrimaryStart?.Clear();
            loggedAnchorNotFound.Clear();
            unknownFrameTagWarned.Clear();
            PlaybackHost.ClearGhostSkipReasonLogState();
            ui?.Cleanup();
        }

        /// <summary>
        /// Unregisters all GameEvents and delegate subscriptions to prevent handler leaks.
        /// </summary>
        private void UnregisterGameEvents()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneChangeRequested);
            GameEvents.onHideUI.Remove(OnHideUIForRewatchOverlay);
            GameEvents.onShowUI.Remove(OnShowUIForRewatchOverlay);
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onVesselWillDestroy.Remove(OnVesselWillDestroy);
            GameEvents.onVesselSwitching.Remove(OnVesselSwitchingForFarWatch);
            farWatch?.Dispose();
            GameEvents.onVesselSituationChange.Remove(OnVesselSituationChange);
            GameEvents.onStageActivate.Remove(OnStageActivate);
            GameEvents.onCrewOnEva.Remove(OnCrewOnEva);
            GameEvents.onCrewBoardVessel.Remove(OnCrewBoardVessel);
            GameEvents.onVesselGoOnRails.Remove(OnVesselGoOnRails);
            GameEvents.onVesselGoOffRails.Remove(OnVesselGoOffRails);
            GameEvents.onVesselLoaded.Remove(OnVesselLoaded);
            GameEvents.onVesselUnloaded.Remove(OnVesselUnloaded);
            GameEvents.onVesselSOIChanged.Remove(OnVesselSOIChanged);
            GameEvents.onPartCouple.Remove(OnPartCouple);
            GameEvents.onPartUndock.Remove(OnPartUndock);
            GameEvents.onVesselsUndocking.Remove(OnVesselsUndocking);
            GameEvents.onPartWillDie.Remove(OnPartWillDieForPostSwitchWatch);
            GameEvents.onPartJointBreak.Remove(OnPartJointBreakForPostSwitchWatch);
            GameEvents.onPartDeCoupleNewVesselComplete.Remove(OnDecoupleNewVesselForPostSwitchWatch);
            GameEvents.onPartWillDie.Remove(OnPartWillDieForShipDamage);
            GameEvents.onPartJointBreak.Remove(OnPartJointBreakForShipDamage);
            GameEvents.onPartDeCouple.Remove(OnPartDeCouple);
            GameEvents.onGroundSciencePartDeployed.Remove(OnGroundSciencePartDeployed);
            GameEvents.onGroundSciencePartRemoved.Remove(OnGroundSciencePartRemoved);
            GameEvents.onNewVesselCreated.Remove(OnNewVesselCreatedForGroundPart);
            GameEvents.onDeployGroundPart.Remove(OnDeployGroundPart);
            GameEvents.onEditorPartEvent.Remove(OnEditorPartEventForConstructionDrop);
            GameEvents.onModuleInventorySlotChanged.Remove(OnModuleInventorySlotChanged);
            GameEvents.OnEVAConstructionModePartAttached.Remove(OnEvaConstructionPartAttached);
            GameEvents.OnEVAConstructionModePartDetached.Remove(OnEvaConstructionPartDetached);
            GameEvents.onVesselChange.Remove(OnVesselSwitchComplete);
            GameEvents.onVesselSwitchingToUnloaded.Remove(OnVesselSwitchingToUnloaded);
            GameEvents.onVesselWasModified.Remove(OnVesselWasModified);
            GameEvents.onVesselCreate.Remove(OnVesselCreateForGunShot);
            GameEvents.onTimeWarpRateChanged.Remove(OnTimeWarpRateChanged);
            MergeDialog.OnTreeCommitted -= OnTreeCommittedFromMergeDialog;
            Logistics.RouteCargoMoves.ResourceMoved -= OnRouteMovedResource;
            Logistics.RouteCargoMoves.StoredPartsMoved -= OnRouteMovedStoredParts;
            GameEvents.afterFlagPlanted.Remove(OnAfterFlagPlanted);
            GameEvents.onGamePause.Remove(OnGamePause);
            GameEvents.onGameUnpause.Remove(OnGameUnpause);
        }

        void OnSceneChangeRequested(GameScenes scene)
        {
            sceneChangeInProgress = true;
            // While the flight still records and its ships still stand.
            ParsekScenario.FlushRecordedShipDamage("scene change");
            mapMarkers?.DismissGhostMarkerMenu("scene-change");

            // Phase 7 (design doc §13.2, §18 Phase 7): clear the per-scene
            // terrain-height bucket cache. Terrain is regenerated each session
            // and on body switches; stale bucket values would yield wrong
            // ground clearances at the destination scene's lat/lon.
            Parsek.Rendering.TerrainCacheBuckets.Clear();
            InvalidateTailLiftPlanCache();

            // Stamp the pre-transition UT so ParsekScenario.OnLoad can detect
            // F5/F9 quickloads (UT regresses across the transition) and
            // discard any pending stashed this transition. Bug A (2026-04-09).
            double preChangeUT = Planetarium.fetch != null
                ? Planetarium.GetUniversalTime()
                : 0.0;
            ParsekScenario.StampSceneChangeRequestedUT(preChangeUT);

            ParsekLog.Info("Flight",
                "Scene change requested: " + scene + " at UT=" +
                preChangeUT.ToString("F2", CultureInfo.InvariantCulture));
            RecorderStateLog.RecState("OnSceneChangeRequested", CaptureRecorderState());

            // Far watch: scene-exit teardown (no hand-back, ids kept for the strip, design 7.5)
            // BEFORE the watch exit below, so that exit sees an idle far watch.
            farWatch?.RequestEnd(FarWatchEndReason.SceneExit);

            // Exit watch mode on scene change
            if (watchMode.IsWatchingGhost)
                ParsekLog.Info("CameraFollow", "Watch mode cleared on scene change");
            watchMode.ExitWatchMode(endReason: WatchEndWarp.KeepSceneExit);
            InputLockManager.RemoveControlLock(WatchModeController.WatchModeLockId); // safety net
            InputLockManager.RemoveControlLock(WatchModeController.MountedCameraLockId); // safety net
            WatchOverlayBox.RemoveLockSafe(); // safety net: the Watching box's click block

            // Clear ghost-icon sticky state and force atlas re-init so the next
            // scene loads its own sprite atlas (the tracking station and flight
            // scenes may resolve different Texture2D instances for the same
            // logical atlas). See MapMarkerRenderer.ResetForSceneChange.
            MapMarkerRenderer.ResetForSceneChange();

            // Never drop one (owner ruling 2026-11-18): a separation still in the coalescing
            // window, or a decouple captured this frame, branches into the tree before the
            // transient reset clears a parked split recorder and the tree is finalized.
            if (activeTree != null && !restoringActiveTree)
            {
                SplitBrancher.CompleteDeferredSplitBeforeSceneExit("OnSceneChangeRequested:" + scene);
                SplitBrancher.FlushPendingSplits("OnSceneChangeRequested:" + scene);

                // A rewind point authored in the last frame (by the flush above, or by the flush
                // inside the scene-exit save's OnSave) still has its quicksave deferred to the
                // next frame, which never comes: stock destroys the scenario that runs the
                // coroutine right after this handler (newest listener first). Write it now,
                // while the flight is loaded and the tree is still the active one the quicksave
                // must hold (so before the finalize below). Todo
                // RP-QUICKSAVE-LOST-ON-IMMEDIATE-SCENE-EXIT.
                SplitBrancher.CompletePendingRewindPointWrites("OnSceneChangeRequested:" + scene);
            }

            ClearSceneChangeTransientState();

            // Tree mode: finalize and commit tree on scene exit.
            // Background recorder must be finalized BEFORE the tree commit so
            // its data is flushed to the tree recordings.
            if (activeTree != null)
            {
                MergeFlow.FinalizeTreeOnSceneChange(scene);
            }
            else if (PendingTreeSlot.TryConsumeNextTreeSceneExitCommitSuppression(
                scene,
                out string suppressReason))
            {
                ParsekLog.Warn("Flight",
                    $"OnSceneChangeRequested: consumed tree scene-exit commit suppression " +
                    $"with no active tree dest={scene} reason='{suppressReason ?? "<unspecified>"}'");
            }

            // No recovery request survives the scene change that should have consumed it
            // (no active tree, a suppressed exit, or a FLIGHT destination).
            InFlightRecoveryRequest.Clear("scene change requested dest=" + scene);

            // Stop manual playback
            PlaybackHost.StopPlayback();
            DestroyAllTimelineGhosts(SceneChangeGhostCleanupReason(scene));
            GhostVisualBuilder.ClearCanopyCache();
            GhostVisualBuilder.ClearAnimationSampleCache();
            GhostVisualBuilder.ClearFxPrefabCache();
            GhostVisualBuilder.ClearAnimateHeatCache();
        }

        // HasActiveTree is the existing public property at line 900.

        /// <summary>
        /// Read-only accessor for the dialog's display data. Caller must
        /// not mutate the returned reference; mutation happens inside
        /// <see cref="MergeDialog.MergeCommit"/> /
        /// <see cref="MergeDialog.MergeDiscard"/> after
        /// <see cref="FinalizeTreeOnSceneChangeForCallback"/> stashes the
        /// pending tree.
        /// </summary>
        internal RecordingTree ActiveTreeForDisplay => activeTree;

        /// <summary>
        /// Physics tick for the far watch (design-far-watch.md 6.3): the unpack hold is renewed
        /// and the drone moved every tick while the drone exists.
        /// </summary>
        void FixedUpdate()
        {
            if (sceneChangeInProgress) return;
            farWatch?.Tick();
        }

        /// <summary>A mod lifted this ship and set it down again: its recording goes on from here.</summary>
        internal void OnShipReleasedByMod(uint pid) => backgroundRecorder?.ResumeAfterModHold(pid);

        void OnVesselSwitchingForFarWatch(Vessel from, Vessel to)
        {
            // First: the hand-over reads stock's own camera.
            if (CameraDrone.Is(from) || CameraDrone.Is(to))
                watchMode?.ReleaseCameraTools("vessel-switch");
            farWatch?.OnVesselSwitching(from, to);
        }

        /// <summary>The far-watch entry inputs (design 8.3 pending windows, scene and vessel).</summary>
        internal FarWatchEntryInputs BuildFarWatchEntryInputs(int recordingIndex, bool alreadyActive, bool follow)
        {
            Vessel active = BorrowedFocus.FlownVessel();
            IReadOnlyList<Recording> committed = PlaybackRows.All;
            bool ghostResolvable = recordingIndex >= 0 && recordingIndex < committed.Count
                && committed[recordingIndex] != null
                && engine != null && engine.ghostStates.ContainsKey(recordingIndex);
            return new FarWatchEntryInputs
            {
                InFlightScene = HighLogic.LoadedScene == GameScenes.FLIGHT,
                AlreadyActive = alreadyActive || CameraDroneIdentity.Exists,
                HasActiveVessel = active != null,
                ActiveVesselIsEva = active != null && active.isEVA,
                ActiveVesselIsGhostOrDrone = active != null
                    && (GhostMapPresence.IsGhostOrDroneVessel(active.persistentId) || CameraDrone.Is(active)),
                PendingSplitInProgress = pendingSplitInProgress,
                PendingSplitRecorder = pendingSplitRecorder != null,
                DeferredJointBreakCheckInFlight = deferredJointBreakCheckInFlight
                    || (recorder != null && recorder.HasPendingJointBreakCheck),
                CrashCoalescerPendingBreakup = crashCoalescer != null && crashCoalescer.HasPendingBreakup,
                PendingTreeDockMerge = pendingTreeDockMerge,
                PendingAutoRecord = pendingAutoRecord,
                ChainToVesselPending = recorder != null && recorder.ChainToVesselPending,
                TransitionToBackgroundPending = recorder != null && recorder.TransitionToBackgroundPending,
                TimeJumpPlacementArmed = TimeJumpManager.HasPendingPlacement,
                TimeJumpPlacementWatched = TimeJumpManager.HasWatchedPlacement,
                RestoringActiveTree = restoringActiveTree,
                FocusBorrowed = BorrowedFocus.IsLent || BorrowedFocus.HoldsShips,
                ShipPhysicsHold = active != null && active.HoldPhysics,
                ReFlyActive = ParsekScenario.Instance != null && ParsekScenario.Instance.ActiveReFlySessionMarker != null,
                GhostResolvable = ghostResolvable,
                FollowGhost = follow,
            };
        }

        // What a far watch took along of a recorded supply run (a mined one's proof), held from a far watch's hand-over until the ship's recording
        // goes on (FarWatchRunCarry). It lives with the scene: a load drops it, and the run stays unproven.
        private FarWatchRunCarry farWatchRunCarry;

        /// <summary>Keeps what the recorder took at the hand-over; a recorder that took nothing changes nothing.</summary>
        private void HoldFarWatchRunCarry()
        {
            FarWatchRunCarry taken = recorder?.RunCarryForFarWatch;
            if (taken == null)
                return;
            farWatchRunCarry = taken;
            ParsekLog.Info("Recorder", "RouteRunManifest held for the far watch: recording=" + taken.RecordingId);
        }

        private void DropFarWatchRunCarry(string reason)
        {
            if (farWatchRunCarry == null)
                return;
            ParsekLog.Info("Recorder", "RouteRunManifest no longer held for the far watch: recording="
                + farWatchRunCarry.RecordingId + " reason=" + reason);
            farWatchRunCarry = null;
        }

        /// <summary>The far watch's tick: a cheat that makes drills work for nothing counts here too.</summary>
        internal void NoteFreeInputsCheatForFarWatch()
        {
            farWatchRunCarry?.NoteFreeInputsCheat(FlightRecorder.IsFreeInputsCheatOn());
        }

        /// <summary>
        /// The ship's structure changed while the drone held focus (design-far-watch.md 7.4):
        /// the run manifest its background recording kept across the hand-over is voided.
        /// </summary>
        internal void VoidShipRunManifestForFarWatch(uint shipPid, int partsAtHandover, int partsNow)
        {
            DropFarWatchRunCarry("ship-changed");
            string recId = null;
            if (activeTree != null)
                activeTree.BackgroundMap.TryGetValue(shipPid, out recId);
            ParsekLog.Info("FarWatch", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ship structure changed during the far watch shipPid={0} parts={1}->{2} rec={3}; voiding its run manifest",
                shipPid, partsAtHandover, partsNow, recId ?? "(none)"));
            RouteProofCapture.VoidRunManifestForFarWatchShipChange(activeTree, recId);
        }

        /// <summary>
        /// Item 17: the far watch switched from the drone to the end spawn's vessel, so the ship's
        /// background leg is an ordinary one from here; the run manifest it kept across the
        /// hand-over is voided as any background transition voids it (7.4).
        /// </summary>
        internal void VoidShipRunManifestForEndSpawnSwitch(uint shipPid)
        {
            DropFarWatchRunCarry("end-spawn-switch");
            string recId = null;
            if (activeTree != null)
                activeTree.BackgroundMap.TryGetValue(shipPid, out recId);
            ParsekLog.Info("FarWatch", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "end spawn switch: the ship's leg is an ordinary background leg shipPid={0} rec={1}; voiding its kept run manifest",
                shipPid, recId ?? "(none)"));
            if (recId != null)
                RouteProofCapture.VoidRunManifestForBackgroundTransition(activeTree, recId);
        }

        /// <summary>
        /// Item 17: why the switch from the far-watch drone to the end spawn's vessel is refused,
        /// or null (<see cref="FarWatchGapDecisions.DescribeEndSpawnSwitchBlock"/>).
        /// </summary>
        internal string DescribeEndSpawnSwitchBlockForFarWatch(uint targetPid)
        {
            string reFlyReason;
            bool reFlyRefused = ReFlySwitchGate.IsRefused(targetPid, ReFlySwitchGate.PathMapSwitchTo, true, out reFlyReason);
            return FarWatchGapDecisions.DescribeEndSpawnSwitchBlock(reFlyRefused, reFlyReason,
                ParsekScenario.MergeDialogPending, PendingTreeSlot.HasPendingTree, pendingTreeDockMerge,
                restoringActiveTree);
        }

        /// <summary>HandoverOut: a post-switch watch armed for the ship is disarmed (the hand-back re-arms it).</summary>
        internal void DisarmPostSwitchAutoRecordForFarWatch()
        {
            if (!HasArmedPostSwitchAutoRecordWatch)
                return;
            ParsekLog.Info("FarWatch", "disarming the post-switch auto-record watch armed for the ship");
            PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("far-watch hand-over");
        }

        /// <summary>
        /// The ship's recording id for the far watch's hand-over lines (7.4): background when the
        /// tree holds it in <c>BackgroundMap</c>, active when the live recorder records the ship.
        /// </summary>
        internal string DescribeShipRecordingForFarWatch(uint shipPid, out string tracked)
        {
            tracked = "none";
            if (activeTree == null)
                return null;
            string bg;
            if (activeTree.BackgroundMap != null && activeTree.BackgroundMap.TryGetValue(shipPid, out bg))
            {
                tracked = "background";
                return bg;
            }
            if (recorder != null && recorder.IsRecording && !recorder.IsBackgrounded
                && recorder.RecordingVesselId == shipPid)
            {
                tracked = "active";
                return activeTree.ActiveRecordingId;
            }
            return null;
        }

        /// <summary>The watched ghost as the engine drew it this frame (the far watch's ghostDevM).</summary>
        internal bool TryGetWatchedGhostAnchorForFarWatch(out Vector3d worldPosition, out bool rendered)
        {
            return watchMode.TryGetWatchedGhostAnchorWorldPosition(out worldPosition, out rendered);
        }

        /// <summary>The rewatch's map Tab body (the seam's probe; the key runs it from the watch camera).</summary>
        internal RewatchTabRecenterTarget RecenterRewatchMapCameraLikeTheTabKey()
        {
            return watchMode.RecenterRewatchMapCamera("seam");
        }

        /// <summary>
        /// The W key's body (<see cref="HandleInput"/>) for the seam's <c>FarWatch op=cycle</c>:
        /// the watch-mode cycle, run only while a ghost is watched, as the key is.
        /// </summary>
        internal bool CycleWatchLikeTheWKey()
        {
            if (!watchMode.IsWatchingGhost)
                return false;
            watchMode.CycleToNextWatchable();
            return true;
        }

        /// <summary>
        /// [ or ] in a Mission Rewatch (<see cref="FarWatchController.OnCycleKey"/>): ] the next,
        /// [ the previous vessel of the rewatched mission. True when the watch stepped.
        /// </summary>
        internal bool StepRewatchMemberByKey(bool previous)
        {
            return watchMode.StepRewatchMember(previous);
        }

        /// <summary>
        /// The camera hand-over of a Mission Rewatch to one of its recordings: the next-ship jump
        /// (design-mission-rewatch.md 14) and a Profile jump's follow (13.9), named by <paramref name="via"/>.
        /// </summary>
        internal bool StepRewatchMemberToRecording(string recordingId, string via = "next-ship")
        {
            return watchMode.TransferRewatchToRecording(recordingId, via);
        }

        /// <summary>The rewatched mission's ghost rows for the next-ship pick (design-mission-rewatch.md 14).</summary>
        internal List<RewatchNextShipCandidate> CollectRewatchShipRowsForSession(string rewatchTreeId, string watchedBody)
        {
            return watchMode.CollectRewatchShipRows(rewatchTreeId, watchedBody);
        }

        /// <summary>HandoverOut -> Following: the ship's recorder is backgrounded (or there is none).</summary>
        internal bool IsRecorderBackgroundedOrIdleForFarWatch()
        {
            return recorder == null || recorder.IsBackgrounded || !recorder.IsRecording;
        }

        internal void RequestWatchMapFocusForFarWatch() => watchMode.RequestMapFocusRestoreForFarWatch();
        // The far watch reads the ghost at the same playback UT the watch camera and the engine
        // use: a mission loop-unit member runs on the unit's span clock, an overlap loop on its
        // cycle, a plain loop on its own schedule, debris that rides its looping parent on the
        // parent's clock, anything else on the game UT.
        internal double ResolveGhostPlaybackUTForFarWatch(int index, Recording rec, double currentUT)
        {
            // The copy the camera watches, on that copy's own cycle clock (read from the state's
            // cycle, for a loop of one recording and a mission's member alike); the slot's copy
            // otherwise.
            GhostPlaybackState state = FindWatchedOverlapCopyForFarWatch(index);
            if (state == null && engine != null && engine.ghostStates != null)
                engine.ghostStates.TryGetValue(index, out state);
            return watchMode.ResolveWatchPlaybackUT(rec, state, currentUT, index);
        }

        /// <summary>
        /// The mission loop unit of member <paramref name="index"/> waits for its next launch
        /// (the span clock's inter-cycle tail, every member hidden): the far watch's mission copy
        /// step must not read the span-end clock as a flying copy (item 31).
        /// </summary>
        internal bool IsMissionBetweenLaunchesForFarWatch(int index, Recording rec, double currentUT)
        {
            if (engine == null || rec == null)
                return false;
            return engine.TryResolveUnitMemberPlaybackUT(
                    index, currentUT, rec.StartUT, rec.EndUT, out _, out bool betweenLaunches)
                && betweenLaunches;
        }

        /// <summary>
        /// The engine state whose clock <see cref="ResolveGhostPlaybackUTForFarWatch"/> reads (the
        /// watched overlap copy, else the slot's primary), or null: the far watch resolves the ghost
        /// through it so the positioner applies the same loop turn-back the engine draws with.
        /// </summary>
        /// <summary>
        /// The trajectory the engine plays for <paramref name="index"/> (a re-aim loop member's
        /// window transfer; the watched copy's own window when the watch is on an older copy), so the
        /// far watch resolves the ghost where it is drawn.
        /// </summary>
        internal IPlaybackTrajectory PlaybackTrajectoryForFarWatch(int index, Recording rec)
        {
            IPlaybackTrajectory slotTraj = PlaybackHost.PlaybackTrajectoryFor(index, rec);
            GhostPlaybackState copy = FindWatchedOverlapCopyForFarWatch(index);
            return copy != null ? PlaybackHost.ResolveCopyTrajectory(index, slotTraj, copy.loopCycleIndex) : slotTraj;
        }

        /// <summary>The launch cut the engine draws <paramref name="index"/> with, for a far-watch read
        /// with no ghost state (the copy is not drawn), which would else miss its shift.</summary>
        internal LaunchCutClock LaunchCutForFarWatch(int index, Recording rec)
            => GhostPlaybackLogic.ResolveLaunchCutOf(index, rec != null ? rec.LoopSyncParentIdx : -1, cachedLoopUnits,
                () => Planetarium.GetUniversalTime());

        internal GhostPlaybackState WatchedGhostStateForFarWatch(int index)
        {
            GhostPlaybackState state = FindWatchedOverlapCopyForFarWatch(index);
            if (state == null && engine != null && engine.ghostStates != null)
                engine.ghostStates.TryGetValue(index, out state);
            return state;
        }

        /// <summary>The follow reads the ghost between two frames: its stamps are brought to this tick, and one that has
        /// left its wait since is no longer stamped with it.</summary>
        internal void StampTickForFarWatch(int index, Recording rec, double playbackUT)
        {
            GhostPlaybackState state = WatchedGhostStateForFarWatch(index);
            IPlaybackTrajectory traj = PlaybackTrajectoryForFarWatch(index, rec);
            double liveUT = Planetarium.GetUniversalTime();
            bool left = GhostPlaybackLogic.LeaveWaitBetweenFrames(state, index, traj, liveUT, playbackUT, cachedLoopUnits);
            GhostPlaybackLogic.StampForTick(state, index, traj, liveUT, playbackUT, cachedLoopUnits);
            if (left)
                ParsekLog.Verbose("FarWatch", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "follow leaves the wait before the frame does rec=#{0} replayUT={1:F2} shiftS={2:F1}",
                    index, playbackUT, state.bodyFixedShiftSeconds));
        }

        /// <summary>The newest launch of the loop that draws <paramref name="index"/> on this physics tick, -1 for none
        /// (<see cref="GhostPlaybackEngine.NewestLaunchOf"/>).</summary>
        internal long NewestLaunchForFarWatch(int index)
            => engine == null ? -1 : engine.NewestLaunchOf(index, PlaybackRows.All, Planetarium.GetUniversalTime(),
                ParsekSettings.Current?.autoLoopIntervalSeconds ?? LoopTiming.DefaultLoopIntervalSeconds);

        private GhostPlaybackState FindWatchedOverlapCopyForFarWatch(int index)
        {
            if (engine == null || engine.overlapGhosts == null || watchMode == null || !watchMode.IsWatchingGhost
                || watchMode.WatchedRecordingIndex != index || watchMode.WatchedLoopCycleIndex < 0)
                return null;
            List<GhostPlaybackState> overlaps;
            if (!engine.overlapGhosts.TryGetValue(index, out overlaps) || overlaps == null)
                return null;
            for (int i = 0; i < overlaps.Count; i++)
                if (overlaps[i] != null && !overlaps[i].isBoundaryOverlapSecondary
                    && overlaps[i].loopCycleIndex == watchMode.WatchedLoopCycleIndex)
                    return overlaps[i];
            return null;
        }

        /// <summary>The engine keeps the ended watched ghost drawn at its end spot (a mission line's end; at a
        /// dock with the live station it draws none).</summary>
        internal bool IsWatchedLineEndHeldForFarWatch(int index) =>
            engine != null && engine.IsUnitLineEndHeld(index) && !engine.TryGetStationDockLineEnd(index, out _, out _);
        internal bool TryResolveStationHoldForFarWatch(int index, out Vector3d position)
        {
            position = Vector3d.zero;
            return watchMode != null && watchMode.WatchedRecordingIndex == index
                && watchMode.TryResolveStationHoldPosition(out position);
        }
        internal bool IsWatchedLineEndCoastingForFarWatch(int index) => engine != null && engine.IsUnitLineEndCoasting(index);

        internal bool IsLoopUnitMemberForFarWatch(int index) => engine != null && engine.IsLoopUnitMember(index);

        // Watch mode reads the far watch through the host only (it names no far-watch type).
        internal bool IsFarWatchRunningForWatch => farWatch != null && farWatch.IsRunning;

        /// <summary>A far watch runs, or the hand-back after it still has work on the player's ship.</summary>
        internal bool FarWatchHoldsPlayerShip => farWatch != null && (farWatch.IsRunning || farWatch.HandbackIsUnfinished);
        /// <summary>A near or far watch drives the flight camera: no other mod may take it.</summary>
        internal bool HoldsFlightCameraForWatch => (watchMode != null && watchMode.IsWatchingGhost) || IsFarWatchRunningForWatch;
        internal void ReleaseShipHullCameraForFarWatch() => watchMode.ReleaseShipHullCamera("far-watch-start");
        internal void ReleaseCameraToolsForFarWatch() => watchMode.ReleaseCameraTools("far-watch-start");
        internal bool PressCameraToolsForSeam(string what, out string answer) => watchMode.PressCameraToolsForSeam(what, out answer);
        /// <summary>Camera Tools' camera starts or ends during a watch (its two patched entry points).</summary>
        internal void OnCameraToolsStarting() => watchMode.OnCameraToolsStarting();
        internal void OnCameraToolsFirstKey() => watchMode.OnCameraToolsFirstKey();
        internal void OnCameraToolsReverting() => watchMode.OnCameraToolsReverting();
        internal void OnCameraToolsChaseStep() => watchMode.OnCameraToolsChaseStep();
        internal void OnCameraToolsReverted() { if (!sceneChangeInProgress) watchMode.OnCameraToolsReverted(); }
        /// <summary>The watched ship's chosen mounted camera, for the seam's vkey probe.</summary>
        internal void ReadMountedCameraForSeam(out string name, out int index, out int count) => watchMode.ReadMountedCameraForSeam(out name, out index, out count);
        internal bool TryTurnHeadForSeam(string direction, out float pitch, out float yaw) => watchMode.TryTurnHeadForSeam(direction, out pitch, out yaw);
        internal bool IsFarWatchSoiTurnActive => farWatch != null && farWatch.IsRunning && farWatch.IsSoiTurnActive;
        internal bool IsRewatchCurtainDrawnForWatch => farWatch != null && farWatch.IsRewatchCurtainDrawn;

        /// <summary>The watch wrote the view after the map closed (7.7): the far watch owes no carry of its own.</summary>
        internal void NoteViewPlacedAfterMapForWatch() => farWatch?.NoteViewPlacedAfterMap();

        /// <summary>The angles the far watch's mode ease under way is going to, for mode
        /// <paramref name="mode"/> (7.7); false with no such ease.</summary>
        internal bool TryGetFarWatchModeEaseTarget(WatchCameraMode mode, out float pitchRad, out float hdgRad)
        {
            pitchRad = hdgRad = 0f;
            return farWatch != null && farWatch.IsRunning && farWatch.TryGetModeEaseTarget(mode, out pitchRad, out hdgRad);
        }
        /// <summary>The far watch is a Mission Rewatch's (design-mission-rewatch.md 5.4).</summary>
        internal bool IsRewatchForWatch => farWatch != null && farWatch.IsRewatch;
        internal bool IsFarWatchFollowingSettledForWatch =>
            farWatch != null && farWatch.State == FarWatchState.Following && farWatch.IsFollowingGhost;
        internal string FarWatchStateNameForWatch => farWatch != null ? farWatch.State.ToString() : "none";

        /// <summary>Watch mode's end hold found the mission's next copy not drawn (item 31).</summary>
        internal void NotifyFarWatchMissionCopyNotDrawn(int rootIndex)
        {
            if (farWatch != null)
                farWatch.NotifyMissionCopyNotDrawn(rootIndex);
        }

        /// <summary>The watch camera mode (Free / HorizonLocked), for the far watch's camera carry (7.7).</summary>
        internal WatchCameraMode WatchCameraModeForFarWatch => watchMode.CurrentWatchCameraModeForFarWatch;
        internal CelestialBody WatchedGhostBodyForFarWatch => watchMode.WatchedGhostBodyForFarWatch;
        /// <summary>The V key's body while a ghost is watched (the seam's Rewatch probe check=vkey).</summary>
        internal void PressWatchCameraModeKeyForSeam() { if (watchMode.IsWatchingGhost) watchMode.ToggleCameraMode(); }
        internal string WatchCameraModeNameForFarWatch => watchMode.IsWatchingGhost ? watchMode.CurrentWatchCameraModeForFarWatch.ToString() : "none";
        internal bool WatchCameraUserOverrideForFarWatch => watchMode.UserModeOverrideForFarWatch;
        /// <summary>Whether the watch camera's mode change under way is the player's V press (else stock's rule on the ghost).</summary>
        internal bool WatchCameraModeChangeByPlayerForFarWatch => watchMode.LastModeChangeByPlayerForFarWatch;
        internal bool IsMapViewOnForFarWatch => WatchModeController.IsMapViewOnForFarWatch;
        internal bool WatchCameraAutoModeHeldForFarWatch => watchMode.SuppressAutoModeForFarWatch;
        internal void ApplyCarriedWatchCameraModeForFarWatch(WatchCameraMode mode, bool userOverride, bool suppressAutoMode)
            => watchMode.ApplyCarriedWatchCameraModeForFarWatch(mode, userOverride, suppressAutoMode);
        internal WatchMountedCamera ReadMountedCameraForFarWatch(out float fov) => watchMode.ReadMountedCameraForFarWatch(out fov);
        internal void ResumeMountedCameraForFarWatch(WatchMountedCamera camera, float fov) => watchMode.ResumeMountedCameraForFarWatch(camera, fov);

        internal float ReadShipZoomForFarWatch(FlightCamera cam, Vessel ship)
            => watchMode.ReadShipZoom(cam, ship, "far-watch");

        internal bool TryGetWatchSavedCameraForFarWatch(
            out Vessel vessel, out float distance, out float pitchDegrees, out float headingDegrees)
            => watchMode.TryGetSavedCameraForFarWatch(out vessel, out distance, out pitchDegrees, out headingDegrees);

        void OnVesselWillDestroy(Vessel v)
        {
            // Drone lost (H8b, design 7.6): no tree-destruction dialog, the far watch owns it.
            // Ahead of the ghost-or-drone skip below, which would swallow it.
            if (v != null && CameraDrone.Is(v))
            {
                farWatch?.OnDroneWillDestroy(v);
                return;
            }
            if (v != null && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) return;
            farWatch?.OnVesselWillDestroy(v);

            // A flag picked up by a kerbal, recovered or destroyed here is never planted again
            // by a replay (todo LOOP-REPLAY-REPLANTS-REMOVED-FLAG). Before the restore guard:
            // the removal is world state, not tree bookkeeping.
            if (v != null && v.vesselType == VesselType.Flag)
            {
                bool pickUp = FlagPickUp.IsPendingPickUp(v.persistentId);
                if (pickUp)
                    SurfaceCapture.TryCaptureFlagPickUp(v, FlagPickUp.PendingPickerPid);
                ParsekScenario.NoteFlagVesselRemoved(v, pickUp ? "picked-up" : "destroyed-in-flight");
            }

            // #267: skip tree-related processing if restore coroutine is mid-yield
            if (restoringActiveTree)
            {
                ParsekLog.Warn("Flight",
                    $"OnVesselWillDestroy: skipped — restore coroutine in progress " +
                    $"(vessel '{v?.vesselName}')");
                return;
            }

            RecorderStateLog.RecState("OnVesselWillDestroy:entry", CaptureRecorderState());

            // A vessel no recording covers that is lost here leaves a departure, so a later
            // rewind removes or holds it (todo REWIND-RESTORED-WORLD-PHASE-3 part B). A docking
            // absorption is no departure.
            if (v != null && !IsDockAbsorption(v.persistentId))
            {
                policy?.ShipLosses.NoteVesselEnding(v);
                ParsekScenario.NoteUnrecordedVesselDestroyed(v, "destroyed-in-flight");
            }

            // EVA-construction pocket: a DroppedPart/Debris vessel removed because its
            // part was picked up into an inventory is a deliberate disassembly, not a loss.
            // Stamped HERE, before the background recorder's "background_destroy"
            // finalization refresh, because for a loaded vessel that refresh eagerly
            // stamps TerminalState.Destroyed onto a still-unstamped recording
            // (RecordingFinalizationCacheProducer.PopulateDestroyEventTerminalCache);
            // stamping first turns that eager write into a no-op instead of a
            // one-frame Destroyed flicker that later has to be re-stamped.
            bool disassembledDeath = TryStampDisassembledTerminal(v);

            // Watch mode: handle vessel destruction (null saved camera, exit if active vessel destroyed)
            watchMode.OnVesselWillDestroy(v);

            recorder?.OnVesselWillDestroy(v);

            // Also propagate to pending split recorder — joint break may have already
            // moved recorder to pendingSplitRecorder (making recorder null)
            if (pendingSplitRecorder != null && v == BorrowedFocus.FlownVessel()
                && !pendingSplitRecorder.VesselDestroyedDuringRecording)
            {
                pendingSplitRecorder.VesselDestroyedDuringRecording = true;
                ParsekLog.Info("Flight", "Vessel destroyed during pending split — flagged for commit");
            }

            // Skip background recorder cleanup for vessels being absorbed by docking.
            // The merge handler (CreateMergeBranch) will clean up via OnVesselRemovedFromBackground.
            if (!dockingInProgress.Contains(v.persistentId))
                backgroundRecorder?.OnBackgroundVesselWillDestroy(v);

            // Classify vessel destruction mode using extracted decision method.
            bool shouldDefer = activeTree != null && ShouldDeferDestructionCheck(
                v.persistentId, true, dockingInProgress, activeTree.BackgroundMap);
            var destructionMode = ClassifyVesselDestruction(
                hasActiveTree: activeTree != null,
                isRecording: recorder != null && recorder.IsRecording,
                vesselDestroyedDuringRecording: recorder != null && recorder.VesselDestroyedDuringRecording,
                isActiveVessel: v == BorrowedFocus.FlownVessel(),
                shouldDeferForTree: shouldDefer,
                treeDestructionDialogPending: treeDestructionDialogPending);

            switch (destructionMode)
            {
                case DestructionMode.TreeDeferred:
                {
                    string recordingId = activeTree.BackgroundMap[v.persistentId];
                    var pending = CaptureVesselStateForTerminal(v, recordingId);
                    // The terminal verdict for a pocketed part was already stamped
                    // synchronously above; the deferred pass must not overwrite it
                    // with the finalization cache's Destroyed.
                    pending.disassembled = disassembledDeath;
                    StartCoroutine(DeferredDestructionCheck(pending));
                    break;
                }
                case DestructionMode.TreeAllLeavesCheck:
                    // #434: do NOT arm FlightResultsPatch here. The stock KSP flight-results dialog
                    // (which offers Revert / Space Center) must surface first so the player can
                    // revert without Parsek pre-committing their mission. The tree gets finalized
                    // + stashed below and either auto-discards on revert (ParsekScenario isRevert
                    // branch) or auto-commits in the destination scene's OnLoad.
                    treeDestructionDialogPending = true;
                    ParsekLog.Info("Flight", "Active vessel destroyed in tree mode — scheduling tree destruction check");
                    StartCoroutine(ShowPostDestructionTreeMergeDialog());
                    break;
            }
        }

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal static bool ShouldIgnoreFlightReadyReset(
            bool hasActiveRecorder,
            bool hasActiveTree,
            bool hasPendingTree,
            ParsekScenario.ActiveTreeRestoreMode restoreMode)
        {
            return hasActiveRecorder
                && hasActiveTree
                && !hasPendingTree
                && restoreMode == ParsekScenario.ActiveTreeRestoreMode.None;
        }

        /// <summary>
        /// True when the active tree is THIS flight scene's own recording that was started
        /// and then stopped before stock onFlightReady (a fresh ParsekFlight instance per
        /// flight scene means a recorder bound to the active tree can only have been
        /// started here): the reset would drop a tree nothing else holds, so it is kept, as
        /// <see cref="ShouldIgnoreFlightReadyReset"/> keeps a live one. A pending tree, a
        /// scheduled restore, or a committed-tree restore clone (whose recorder failed to
        /// start when it was attached) still takes the reset path.
        /// </summary>
        internal static bool ShouldKeepStoppedTreeAcrossFlightReadyReset(
            bool hasStoppedRecorderBoundToActiveTree,
            bool activeTreeIsCommittedRestoreClone,
            bool hasPendingTree,
            ParsekScenario.ActiveTreeRestoreMode restoreMode)
        {
            return hasStoppedRecorderBoundToActiveTree
                && !activeTreeIsCommittedRestoreClone
                && !hasPendingTree
                && restoreMode == ParsekScenario.ActiveTreeRestoreMode.None;
        }

        /// <summary>
        /// Pauses all ghost audio when the KSP pause menu (ESC) opens. Stock KSP audio
        /// mutes on pause but ghost AudioSources don't respond to any global mute.
        /// Uses AudioSource.Pause() (not Stop()) to preserve playback position.
        /// </summary>
        void OnGamePause()
        {
            ParsekLog.Verbose("Flight", "OnGamePause: pausing ghost audio");
            engine?.PauseAllGhostAudio();
        }

        /// <summary>
        /// Resumes all ghost audio when the KSP pause menu closes.
        /// </summary>
        void OnGameUnpause()
        {
            ParsekLog.Verbose("Flight", "OnGameUnpause: resuming ghost audio");
            engine?.UnpauseAllGhostAudio();
        }

        /// <summary>
        /// True once <c>GameEvents.onFlightReady</c> has fired for THIS ParsekFlight
        /// instance. Read by the in-game test runner's reload-readiness wait: KSP sets
        /// <c>FlightGlobals.ready</c> some hundreds of milliseconds BEFORE
        /// <c>FlightDriver</c> fires the event, and the handler below resets the
        /// post-switch auto-record watch ("flight ready reset"), so a batch cell that
        /// starts in that window and arms the watch has it wiped from under it (H68 /
        /// H69, 2026-09-07: the orbital and landed hosts lost every post-switch cell to
        /// a 128 ms race the pad host happened to win). Set before every early return.
        /// </summary>
        internal bool FlightReadyObserved { get; private set; }

        /// <summary>
        /// One Info line naming the vessel the scene start focused. Stock focuses a load (F9,
        /// the Load menu, a far Switch-To reload) by an index into the saved vessel list, so this
        /// is the record of which vessel that index named (todo
        /// SAVE-ACTIVE-INDEX-AFTER-GHOST-STRIP).
        /// </summary>
        private static void LogFlightReadyFocus()
        {
            try
            {
                LogFlightReadyFocusCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Flight",
                    $"Flight ready focus: read failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void LogFlightReadyFocusCore()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            int count = FlightGlobals.Vessels != null ? FlightGlobals.Vessels.Count : 0;
            if (active == null)
            {
                ParsekLog.Info("Flight",
                    $"Flight ready focus: no active vessel vessels={count.ToString(CultureInfo.InvariantCulture)}");
                return;
            }
            ParsekLog.Info("Flight",
                $"Flight ready focus: pid={active.persistentId.ToString(CultureInfo.InvariantCulture)} " +
                $"name='{active.vesselName}' type={active.vesselType} " +
                $"index={FlightGlobals.Vessels.IndexOf(active).ToString(CultureInfo.InvariantCulture)} " +
                $"vessels={count.ToString(CultureInfo.InvariantCulture)} " +
                $"sit={active.situation} body={(active.mainBody != null ? active.mainBody.bodyName : "(none)")} " +
                $"lat={active.latitude.ToString("F4", CultureInfo.InvariantCulture)} " +
                $"lon={active.longitude.ToString("F4", CultureInfo.InvariantCulture)} " +
                $"alt={active.altitude.ToString("F1", CultureInfo.InvariantCulture)}");
        }

        void OnFlightReady()
        {
            FlightReadyObserved = true;
            // The vessels already loaded at scene start fired onVesselLoaded before this
            // scene subscribed; seed them so a loop anchored to one plays. First, before any
            // early return below.
            SeedLoadedAnchorVesselsFromScene("flight-ready");
            // Vessel names (design 7.6): a new stock revert target starts a new flight epoch,
            // and the first host tick re-applies the name decisions to every live vessel.
            // First, before any early return below.
            VesselNameLiveSync.OnFlightReady(FlightDriver.PostInitState, Time.realtimeSinceStartup);
            // Keep silent copies of stock's explosion effects so a ghost crash at the Space Center
            // or under the pause menu draws stock's look (once per process).
            StockExplosionPrefabCache.CaptureFrom(GhostVisualBuilder.ResolveLiveFxMonger());
            // From here on an onVesselSwitching in this scene is a real focus change;
            // the scene-entry initial focus fired before this point and was ignored.
            ParsekScenario.NoteFlightSceneReadyForVesselSwitchFlag();
            // The load a Fly click asked for is over: its intent has its limit from now on.
            // Before every early return below.
            StockActionIntentLoadTie.NoteFlightReady(Time.realtimeSinceStartup);
            LogFlightReadyFocus();
            // A loaded game never holds a camera drone: every save strips it (design 9). The one
            // drone a load brings on purpose is a Mission Rewatch flight start's own
            // (design-mission-rewatch.md 5.3), which the check skips.
            CameraDrone.LogDronesLeft(FarWatchReturnChecks.DroneCheckLoadedGame, 0u,
                RewatchSession.State == RewatchState.Entering ? RewatchSession.DronePid : 0u);
            // Mission Rewatch: the far watch adopts that drone with no ship (design 5.4).
            RewatchSession.OnFlightReady(this);
            Log("Flight ready. Checking for pending recordings...");
            RecorderStateLog.RecState("OnFlightReady", CaptureRecorderState());

            // #267: if a restore coroutine is already running (double OnFlightReady fire),
            // skip ResetFlightReadyState and the dispatch — the running coroutine owns
            // activeTree/recorder and ResetFlightReadyState would null them.
            if (restoringActiveTree)
            {
                ParsekLog.Warn("Flight",
                    "OnFlightReady: restore coroutine already in progress — skipping reset and dispatch");
                ConsumeFreshRecordingAfterDiscardedRestore(restoreScheduled: true);
                return;
            }

            // Bug 1 (post-#876 playtest 2026-05-17): the TS Fly / KSC marker Fly
            // consume must run on EVERY OnFlightReady path, not only the full-reset
            // path. When TryRestoreCommittedTreeForSpawnedActiveVessel attached the
            // recorder pre-OnFlightReady, ShouldIgnoreFlightReadyReset returns true
            // and the function used to bail before reaching the consume block at the
            // bottom — so the marker armed in TS / SPACECENTER survived OnLoad but
            // never got consumed, and the segment-scoped Merge dialog never fired.
            // Dispatch the consume helper here at the top (after the in-progress
            // restore coroutine skip, BEFORE ShouldIgnoreFlightReadyReset and the
            // full-reset path). The helper's own gates (CurrentStockActionIntent
            // != null, freshness, target-PID match) keep it a no-op when no intent
            // is armed.
            DispatchConsumeIntentIfArmed();

            var restoreMode = ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady;
            if (ShouldIgnoreFlightReadyReset(
                hasActiveRecorder: recorder != null && recorder.IsRecording,
                hasActiveTree: activeTree != null,
                hasPendingTree: PendingTreeSlot.HasPendingTree,
                restoreMode: restoreMode))
            {
                ParsekLog.Info("Flight",
                    "OnFlightReady: live recorder/tree already own the current flight — skipping reset");
                RunSceneEntryTimelineStepsIfNotYetRun("live-recorder");
                ConsumeFreshRecordingAfterDiscardedRestore(restoreScheduled: false);
                return;
            }

            if (ShouldKeepStoppedTreeAcrossFlightReadyReset(
                hasStoppedRecorderBoundToActiveTree: recorder != null && !recorder.IsRecording
                    && activeTree != null && object.ReferenceEquals(recorder.ActiveTree, activeTree),
                activeTreeIsCommittedRestoreClone: activeTree != null
                    && CommittedTreeRestoreAttempt.IsCommittedTreeRestoreAttemptTree(activeTree.Id),
                hasPendingTree: PendingTreeSlot.HasPendingTree,
                restoreMode: restoreMode))
            {
                ParsekLog.Info("Flight",
                    $"OnFlightReady: keeping tree '{activeTree.TreeName}' id={activeTree.Id} " +
                    $"recordings={activeTree.Recordings.Count.ToString(CultureInfo.InvariantCulture)} " +
                    "stopped before flight ready in this scene - skipping reset");
                RunSceneEntryTimelineStepsIfNotYetRun("stopped-tree");
                ConsumeFreshRecordingAfterDiscardedRestore(restoreScheduled: false);
                return;
            }

            // Reset scene-scoped state from the previous flight BEFORE the restore
            // coroutine runs. ResetFlightReadyState clears activeTree, backgroundRecorder,
            // pendingSplitRecorder, etc. — all scene-scoped state that must
            // be zeroed before the restore can rebuild its own.
            //
            // Ordering is load-bearing: RestoreActiveTreeFromPending runs SYNCHRONOUSLY
            // when FlightGlobals.ActiveVessel is already loaded and matches the target
            // on the first iteration of its wait loop (the `break` exits without hitting
            // `yield return null`, so Unity runs the entire coroutine body inline inside
            // StartCoroutine). If ResetFlightReadyState runs AFTER the restore, it nulls
            // activeTree and destroys everything the coroutine just set up — turning a
            // successful quickload-resume into a standalone-mode fragment and losing
            // the entire launch tree (bug observed 2026-04-09 playtest; see CHANGELOG).
            ResetFlightReadyState();

            // Active-tree restore: ParsekScenario.OnLoad detected a pending tree on the
            // !isRevert branch and deferred restore to this point. Two modes:
            //   - Quickload (existing path): name-match against active vessel and resume.
            //   - VesselSwitch (#266 / #546): tree was pre-transitioned at stash time, just
            //     reinstall it and arm the post-switch watcher for the new active vessel.
            //
            // Re-Fly retry carve-out: when the previous Re-Fly attempt was
            // post-destruction finalized before the player clicked Retry from
            // Rewind Point, OnLoad's TryRestoreActiveTreeNode keeps the pending
            // tree in Finalized state (#290d) so no Quickload restore was
            // scheduled — but AtomicMarkerWrite still attached a fresh in-place
            // fork to that tree and the live vessel needs a recorder bound to
            // it. Schedule the same Quickload path here; RestoreActiveTreeFromPending's
            // own carve-out (accept Finalized when Re-Fly session is active)
            // does the pop / recorder setup the same way it would for a Limbo
            // tree.
            if (ShouldUpgradeRestoreModeForReFlyRetry(
                    restoreMode,
                    hasPendingTree: PendingTreeSlot.HasPendingTree,
                    pendingTreeIsFinalized:
                        PendingTreeSlot.PendingTreeStateValue == PendingTreeState.Finalized,
                    reFlyInPlaceContinuationActive:
                        ParsekScenario.IsReFlyInPlaceContinuationActive()))
            {
                ParsekLog.Info("Flight",
                    "OnFlightReady: scheduling Quickload restore for Re-Fly retry " +
                    $"(pending tree '{PendingTreeSlot.PendingTree?.TreeName}' is Finalized; " +
                    "AtomicMarkerWrite attached a fresh fork that needs a live recorder)");
                restoreMode = ParsekScenario.ActiveTreeRestoreMode.Quickload;
            }
            if (restoreMode != ParsekScenario.ActiveTreeRestoreMode.None)
            {
                ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady =
                    ParsekScenario.ActiveTreeRestoreMode.None;
                if (restoreMode == ParsekScenario.ActiveTreeRestoreMode.VesselSwitch)
                {
                    StartCoroutine(RestoreActiveTreeFromPendingForVesselSwitch());
                }
                else
                {
                    StartCoroutine(RestoreActiveTreeFromPending());
                }
                ConsumeFreshRecordingAfterDiscardedRestore(restoreScheduled: true);
            }
            else
            {
                TryRestoreCommittedTreeForSpawnedActiveVessel();
                // Runs after the committed-tree restore so a vessel that path binds is not
                // double-started; the consume refuses when a recorder or tree is live.
                ConsumeFreshRecordingAfterDiscardedRestore(restoreScheduled: false);
            }

            // Note: consume dispatch lives at the top of OnFlightReady — see DispatchConsumeIntentIfArmed.

            // Belt-and-suspenders: recover orphaned spawned vessels that survived
            // the protoVessel stripping in OnLoad (e.g., FLIGHT→FLIGHT revert where
            // SpaceCenter was never visited, or name change edge cases).
            // Here FlightGlobals.Vessels is populated and vessel.persistentId is reliable.
            if (RewindLauncher.ShouldRunPendingCleanupOnFlightReady())
            {
                // BUG-H: the live-vessel cleanup is launch-identity-aware (pid + Vessel.id Guid) and
                // scoped to the reverted flight (skips vessels in the revert-target launch quicksave).
                // The PendingCleanupPids/Names sets are only the "cleanup armed" trigger now — the
                // actual recover decision derives from the committed recordings + the pre-existing
                // whitelist so a real, separately-launched craft is never recovered by name.
                SpawnHost.CleanupOrphanedSpawnedVessels(
                    RecordingStore.CollectAllCommittedRecordings(),
                    RewindLauncher.PendingRevertPreExistingPids);
                RewindLauncher.PendingCleanupPids = null;
                RewindLauncher.PendingCleanupNames = null;
                RewindLauncher.PendingRevertPreExistingPids = null;
            }
            else
            {
                ParsekLog.Verbose("Flight",
                    "OnFlightReady: no pending cleanup data — skipping CleanupOrphanedSpawnedVessels");
            }

            RunSceneEntryTimelineSteps("flight-ready");

            MaybeShowPendingTreeMergeDialogOnFlightReady();

            // Swap reserved crew out of the active vessel so the player
            // can't record with them again (they belong to deferred-spawn vessels).
            // A brand-new VAB/SPH launch suppresses Pass-2 orphan placement inside
            // SwapReservedCrewInFlight (via SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid),
            // otherwise KSP's craft-stable part persistentId reuse lets the pid
            // matcher mis-seat stand-ins into the fresh vessel the player just crewed.
            int swapResult = CrewReservationManager.SwapReservedCrewInFlight();
            if (swapResult > 0)
                Log($"Crew swap on flight ready: {swapResult} crew swapped out of active vessel");
            else if (CrewReservationManager.CrewReplacements.Count > 0)
                Log($"Crew swap on flight ready: 0 swapped ({CrewReservationManager.CrewReplacements.Count} reservations exist but no matches on active vessel)");

            // After every step that can restore, start or change something on the active vessel.
            PostSwitchAutoRecorder.ArmPostSwitchAutoRecordAtFlightReady();

            var committed = RecordingStore.CommittedRecordings;
            Log($"Timeline has {committed.Count} committed recording(s)");
            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                string hasVessel = rec.VesselSnapshot != null ? "vessel" :
                    rec.GhostVisualSnapshot != null ? "ghost" : "ghost-only";
                string orbitInfo = rec.OrbitSegments.Count > 0
                    ? $", {rec.OrbitSegments.Count} orbit seg(s)"
                    : "";
                string chainInfo = !string.IsNullOrEmpty(rec.ChainId)
                    ? $", chain idx={rec.ChainIndex}"
                    : "";
                Log($"  Recording #{i}: \"{rec.VesselName}\" UT {rec.StartUT:F0}-{rec.EndUT:F0}, " +
                    $"{rec.Points.Count} pts{orbitInfo}, {hasVessel}{chainInfo}");
            }
        }

        /// <summary>
        /// Clears all transient dock/undock, merge detection, and split event state
        /// on scene change. Called from OnSceneChangeRequested after continuation finalization.
        /// </summary>
        internal void ClearSceneChangeTransientState()
        {
            PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("scene change transient reset");

            // Clear dock/undock pending state
            SplitBrancher.ClearDockUndockState();

            // Clear merge event detection state
            pendingTreeDockMerge = false;
            pendingBoardingTargetInTree = false;
            dockingInProgress.Clear();
            coupleAbsorbedPids?.Clear();
            treeDestructionDialogPending = false;

            // Clear split event detection state
            lastBranchUT = -1;
            lastBranchVesselPids.Clear();
            pendingSplitInProgress = false;
            deferredJointBreakCheckInFlight = false;
            pendingSplitRecorder = null;
            preBreakVesselPids = null;
        }

        /// <summary>
        /// Resets all transient state on flight ready: background recorder, tree, chain,
        /// split detection, dock/undock, merge detection. Called at the start of OnFlightReady.
        /// </summary>
        private void ResetFlightReadyState()
        {
            ParsekLog.Info("Flight", "Resetting flight-ready state");
            RecorderStateLog.RecState("ResetFlightReady:entry", CaptureRecorderState());
            PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("flight ready reset");

            // Phase 6b: Clean up ghost chain state from previous flight scene
            PlaybackHost.ClearClaimedVesselHoldGhosts("flight-ready-reset");
            vesselGhoster?.CleanupAll();
            vesselGhoster = null;
            reFlyInvokeHolds.Clear();
            activeGhostChains = null;


            // Shutdown background recorder before clearing tree
            if (backgroundRecorder != null)
            {
                backgroundRecorder.Shutdown();
                Patches.PhysicsFramePatch.BackgroundRecorderInstance = null;
                backgroundRecorder = null;
            }

            // Clear tree state on flight ready (revert resets everything). When this tree
            // is the armed committed-restore attempt's clone (same tree id), the attempt is
            // cleared with it, so no stale attempt outlives the tree it guarded.
            if (activeTree != null)
            {
                ParsekLog.Info("Flight",
                    $"ResetFlightReadyState: dropping active tree '{activeTree.TreeName}' id={activeTree.Id} " +
                    $"recordings={(activeTree.Recordings?.Count ?? 0).ToString(CultureInfo.InvariantCulture)} " +
                    $"recorderLive={(recorder != null && recorder.IsRecording)}");
            }

            // The flight scene was just loaded from a save, which KSP's career came from too.
            CommittedTreeRestoreAttempt.ClearCommittedTreeRestoreAttemptForDroppedTree(
                activeTree?.Id, "flight-ready reset dropped the restore clone",
                preserveIrreversibleTails: null);
            activeTree = null;

            // Clear split event detection state
            lastBranchUT = -1;
            lastBranchVesselPids.Clear();
            pendingSplitInProgress = false;
            pendingSplitRecorder = null;
            preBreakVesselPids = null;

            pendingBoardingTargetPid = 0;

            // Clear dock/undock state
            SplitBrancher.ClearDockUndockState();

            // Clear merge event detection state
            pendingTreeDockMerge = false;
            pendingBoardingTargetInTree = false;
            dockingInProgress.Clear();
            coupleAbsorbedPids?.Clear();
            treeDestructionDialogPending = false;
        }

        /// <summary>
        /// Expires stale boarding/dock/undock confirmation windows.
        /// Called at the start of Update() each frame.
        /// </summary>
        private void ClearStaleConfirmations()
        {
            // Auto-clear stale boarding confirmation after 10 frames (#57)
            // Was 3 frames (~60ms at 50fps) — too short for vessel switches
            if (pendingBoardingTargetPid != 0)
            {
                boardingConfirmFrames++;
                if (boardingConfirmFrames > 10)
                {
                    ParsekLog.Info("Flight", $"Boarding confirmation expired (targetPid={pendingBoardingTargetPid})");
                    pendingBoardingTargetPid = 0;
                    boardingConfirmFrames = 0;
                }
            }

            // Auto-clear stale dock/undock confirmation after 5 frames
            if (pendingDockMergedPid != 0)
            {
                dockConfirmFrames++;
                if (dockConfirmFrames > 5)
                {
                    ParsekLog.Info("Flight", $"Dock confirmation expired (mergedPid={pendingDockMergedPid}, treeDock={pendingTreeDockMerge}, absorbedPid={pendingDockAbsorbedPid})");
                    if (pendingDockAbsorbedPid != 0)
                        dockingInProgress.Remove(pendingDockAbsorbedPid);
                    pendingDockMergedPid = 0;
                    pendingTreeDockMerge = false;
                    pendingDockAbsorbedPid = 0;
                    pendingDockRouteTargetPid = 0;
                    pendingDockPartnerPid = 0;
                    pendingDockPartnerGuid = null;
                    pendingDockTransferKind = RouteConnectionKind.None;
                    pendingDockPartnerSnapshot = null;
                    pendingDockPartnerSnapshotPid = 0u;
                    pendingDockSelfSnapshot = null;
                    pendingDockSelfSnapshotPid = 0u;
                    pendingDockRouteEndpointAtDock = null;
                    pendingDockRouteEndpointSituation = -1;
                    dockConfirmFrames = 0;
                }
            }
        }

        internal delegate bool TryResolveTrajectoryPoint(uint persistentId, out TrajectoryPoint point);

        void HandleInput()
        {
            HandleParsekMenusKey();

            bool leftBracket = Input.GetKeyDown(KeyCode.LeftBracket);
            bool rightBracket = Input.GetKeyDown(KeyCode.RightBracket);
            bool vKey = Input.GetKeyDown(KeyCode.V);
            bool wKey = Input.GetKeyDown(KeyCode.W);
            // F in a rewatch toggles the rewatched mission's Profile window (design-mission-rewatch.md 13).
            bool fKey = Input.GetKeyDown(KeyCode.F);

            // Suppress watch-mode shortcuts while a text field (recording rename,
            // settings text fields, etc.) holds keyboard focus. W is the load-bearing
            // case - it's a common letter in vessel names, so without this guard
            // typing "Kerbal X Probe" into the rename field would cycle the watch
            // camera between every keystroke. Raw Input polling bypasses
            // InputLockManager, so the focus check has to happen here.
            if ((leftBracket || rightBracket || vKey || wKey)
                && InputFocusGuard.IsTextFieldFocused())
            {
                ParsekLog.Verbose("Input",
                    $"Watch-mode shortcut suppressed - text field focused " +
                    $"(L={leftBracket} R={rightBracket} V={vKey} W={wKey})");
                return;
            }

            // [ or ] during a far watch (design-far-watch.md 12.2): the watch ends and the camera
            // returns to the ship, in a follow watch and a hold watch alike (stock's own vessel
            // cycling is input-locked while the drone holds focus). In a Mission Rewatch they
            // step through the mission's vessels instead (FarWatchController.OnCycleKey).
            // [ or ] during the watch-end countdown ends the watch at once, an end spawn's
            // hand-off included (todo WATCH-END-COUNTDOWN).
            if ((leftBracket || rightBracket) && watchMode.TrySkipEndCountdownByKey())
            {
            }
            else if (farWatch != null && farWatch.IsRunning && (leftBracket || rightBracket))
            {
                farWatch.OnCycleKey(leftBracket);
            }
            // [ or ] — Exit watch mode (return to vessel)
            // Avoids Backspace which is KSP's Abort action group key
            else if (watchMode.IsWatchingGhost && (leftBracket || rightBracket))
            {
                watchMode.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
            }

            // V — Toggle watch camera mode (Free / Horizon-Locked)
            // Stock V (camera mode switch) is blocked by CAMERAMODES control lock during watch
            if (watchMode.IsWatchingGhost && vKey)
            {
                watchMode.ToggleCameraMode();
            }

            // W — Cycle through watchable ghosts (nothing in a Mission Rewatch, where [ and ]
            // step instead; CycleToNextWatchable logs it). Stock pitch-down (W) is blocked
            // by PITCH in WatchModeLockMask so the unattended active vessel does
            // not receive the keypress. The raw Unity Input poll here is
            // unaffected by the input lock.
            if (watchMode.IsWatchingGhost && wKey)
            {
                watchMode.CycleToNextWatchable();
            }

            // F - the rewatched mission's Profile window, only in a rewatch's Watching state
            // (owner ruling 2026-12-01 19:57Z: "F is good"; a normal watch keeps no F). Stock F
            // (SAS hold) is input-locked on the drone (FarWatchController.InputLockMaskFor); the
            // raw poll here is unaffected by the lock, as W and V are.
            if (fKey)
                ToggleRewatchProfileFromKey();
        }

        /// <summary>
        /// The rewatch's F key: opens the rewatched mission's Profile window (its rows ahead of the
        /// clock carry the jump's `&gt;`), or closes it. A press outside a rewatch's Watching state,
        /// or while a text field holds focus, does nothing.
        /// </summary>
        internal bool ToggleRewatchProfileFromKey()
        {
            if (!RewatchJumpDrive.FKeyTogglesProfile(RewatchSession.State, InputFocusGuard.IsTextFieldFocused()))
                return false;
            return ToggleRewatchProfile("F", out bool _, out string _, out string _);
        }

        /// <summary>
        /// The F key's body, shared by the key and the seam's <c>Rewatch op=profile</c> (which skips
        /// only the keyboard read and the text-field focus guard): toggles the rewatched mission's
        /// Profile through <c>ParsekUI.ToggleProfileWindowForRewatch</c>. False, with one Warn,
        /// when the visit names no tree or the flight has no UI. <paramref name="source"/> heads
        /// the log line ("F" for the key, "seam" for the op).
        /// </summary>
        internal bool ToggleRewatchProfile(string source, out bool open, out string treeId, out string title)
        {
            open = false;
            if (!ResolveRewatchProfileTarget(out treeId, out Mission mission, out title))
            {
                ParsekLog.Warn(RewatchDecisions.Tag, source + ": no Profile window to toggle (ui=" + (ui != null)
                    + " tree=" + (treeId ?? "(none)") + ")");
                return false;
            }
            open = ui.ToggleProfileWindowForRewatch(treeId, mission != null ? mission.Id : null, title);
            ParsekLog.Info(RewatchDecisions.Tag, source + ": Profile window " + (open ? "opened" : "closed")
                + " mission=\"" + (title ?? "") + "\" tree=" + treeId + " mainWindow=" + (showUI ? "open" : "closed"));
            return true;
        }

        /// <summary>Whether the Profile window is open on the rewatched mission (the seam's open / close variants).</summary>
        internal bool IsRewatchProfileOpen()
        {
            string treeId = RewatchSession.MissionTreeId;
            return ui != null && !string.IsNullOrEmpty(treeId) && ui.IsProfileWindowOpenForRewatch(treeId);
        }

        /// <summary>
        /// The window the F key toggles: the visit's tree, its original mission (or none) and the
        /// title (the mission's name, else the overlay's). False when there is no tree or no UI.
        /// </summary>
        internal bool ResolveRewatchProfileTarget(out string treeId, out Mission mission, out string title)
        {
            treeId = RewatchSession.MissionTreeId;
            mission = string.IsNullOrEmpty(treeId) ? null : MissionStore.FindOriginalMission(treeId);
            title = mission != null && !string.IsNullOrEmpty(mission.Name) ? mission.Name
                : RewatchHooks.CallOverlayFacts().MissionName;
            return ui != null && !string.IsNullOrEmpty(treeId);
        }

        /// <summary>
        /// Per-recording terminal lines emitted by <see cref="LogCommitTerminalVerdicts"/>
        /// before it collapses to a single summary. Matches the repo batch-counting
        /// convention: per-item lines only while the item count is bounded (~20).
        /// A tree with more leaves than this is a debris storm, not a mission.
        /// </summary>
        internal const int CommitTerminalLogLimit = 20;

        /// <summary>
        /// Slack for <see cref="IsCommittedRecordingAheadOfLiveClock"/>: a save written in the
        /// frame that ended the recording reads the same UT up to float noise.
        /// </summary>
        internal const double CommittedRestoreAheadOfClockToleranceSeconds = 0.01;

        internal static Func<string, double?> TerminalInferenceBodyRadiusResolverForTesting;

        /// <summary>
        /// Test seam for the periapsis floor (<see cref="OrbitClearance"/>) the inference reads.
        /// When only the radius seam is installed the floor defaults to sea level.
        /// </summary>
        internal static Func<string, double?> TerminalInferencePeriapsisFloorResolverForTesting;

        /// <summary>
        /// Test seam replacing the leaf spawn call in <see cref="SpawnVesselOrChainTip"/>
        /// (rec, index, preserveIdentity, allowExistingSourceDuplicate); the real call needs a
        /// live KSP scene.
        /// </summary>
        internal static Action<Recording, int, bool, bool> LeafSpawnOverrideForTesting;

        private static readonly Func<uint, string, double, (Vector3d pos, Quaternion rot)?> LiveAnchorTransformDelegate =
            TryResolveLiveAnchorTransformForResolver;

        /// <summary>
        /// A committed recording is about to leave the list (any internal remover: an
        /// optimizer merge, a Re-Fly rollback). The list is still unshifted, so the engine's OnGhostDestroyed
        /// subscribers (GhostMapPresence's index-keyed teardown) read the right recording,
        /// and a retained ghost-less map presence at the slot is torn down too.
        /// </summary>
        private void OnCommittedRecordingRemoving(int index, Recording removed)
        {
            // The rows of further ships come and go by the hundred, in one line of PlaybackRows.Publish.
            if (removed?.ShipRowOf == null)
                ParsekLog.Verbose("Flight",
                    $"Committed recording #{index} ('{removed?.VesselName}', id={removed?.RecordingId}) " +
                    "removing - destroying its ghost state");
            watchMode.OnShipRowLeaving(index, removed);
            PlaybackHost.DestroyAllOverlapGhosts(index);
            engine.DestroyGhost(index, reason: "committed-recording-removed");
            GhostMapPresence.HandleCommittedRecordingRemoving(index);
        }

        /// <summary>
        /// A committed recording left the list: every index above <paramref name="index"/>
        /// shifted down, so every index-keyed slot (engine dicts, held ghosts, map presence,
        /// watch-mode index, loop-seam traces, orbit and map-marker caches) shifts with
        /// it. <paramref name="absorbedInto"/> is the optimizer merge target that now carries
        /// the removed trajectory, null for a plain delete.
        /// </summary>
        private void OnCommittedRecordingRemoved(int index, Recording removed, Recording absorbedInto)
        {
            watchMode.OnRecordingDeleted(index);
            engine.ReindexAfterDelete(index);
            policy.ReindexHeldGhostsAfterDelete(index);
            GhostMapPresence.ReindexPresenceAfterDelete(index);
            // Orbit cache keys are index-derived (i * 10000 + segIdx); the map marker
            // waypoint cache and the diagnostic guards are index-keyed too.
            Positioner.ClearOrbitPlaybackCaches();
            Positioner.ShiftLoopSeamTracesAfterDelete(index);
            mapMarkers?.ClearMapMarkerCache();
            loggedOrbitSegments.Clear();
            loggedOrbitRotationSegments.Clear();
            if (removed != null)
                policy.RemovePendingSpawn(removed.RecordingId);
            if (removed?.ShipRowOf == null)
                ParsekLog.Verbose("Flight",
                    $"Committed recording #{index} removed" +
                    (absorbedInto != null ? $" (merged into id={absorbedInto.RecordingId})" : "") +
                    $" - reindexed engine, held, map and watch state " +
                    $"(ghostStates={engine.ghostStates.Count}, committed={RecordingStore.CommittedRecordings.Count})");
        }

        /// <summary>
        /// Insert mirror of <see cref="OnCommittedRecordingRemoved"/>: a recording was inserted
        /// at <paramref name="index"/> (the optimizer's split second half, the Re-Fly origin
        /// splitter's TIP), so every index-keyed slot at or above it shifts up by one. A split
        /// first half keeps its ghost state at <c>index - 1</c> and plays its (now shorter)
        /// trajectory; the inserted recording spawns through the normal path.
        /// </summary>
        private void OnCommittedRecordingInserted(int index)
        {
            engine.ReindexAfterInsert(index);
            policy.ReindexHeldGhostsAfterInsert(index);
            GhostMapPresence.ReindexPresenceAfterInsert(index);
            watchMode.OnRecordingInserted(index);
            Positioner.ClearOrbitPlaybackCaches();
            Positioner.ShiftLoopSeamTracesAfterInsert(index);
            mapMarkers?.ClearMapMarkerCache();
            loggedOrbitSegments.Clear();
            loggedOrbitRotationSegments.Clear();
            if (!PlaybackRows.IsShipRow(index))
                ParsekLog.Verbose("Flight",
                    $"Committed recording inserted at #{index} - reindexed engine, held, map and watch state " +
                    $"(ghostStates={engine.ghostStates.Count}, committed={RecordingStore.CommittedRecordings.Count})");
        }

        private const double PadFailureDurationThresholdSeconds = 10.0;
        private const double PadLocalizedDistanceThresholdMeters = 30.0;
        private const double PadLocalizedAltitudeDisplacementThresholdMeters = 30.0;

        // Stock KSP body radii for runtime-free distance estimates in unit tests.
        // Unknown/modded bodies conservatively fall back to Kerbin's radius.
        private static readonly Dictionary<string, double> PadHeuristicBodyRadii =
            new Dictionary<string, double>
            {
                { "Kerbol", 261600000 },
                { "Moho", 250000 },
                { "Eve", 700000 },
                { "Gilly", 13000 },
                { "Kerbin", 600000 },
                { "Mun", 200000 },
                { "Minmus", 60000 },
                { "Duna", 320000 },
                { "Ike", 130000 },
                { "Dres", 138000 },
                { "Jool", 6000000 },
                { "Laythe", 500000 },
                { "Vall", 300000 },
                { "Tylo", 600000 },
                { "Bop", 65000 },
                { "Pol", 44000 },
                { "Eeloo", 210000 }
            };

        /// <summary>A converter event within this many seconds of its recording's start is a
        /// start seed (<see cref="PartStateSeeder"/>), not something the player did.</summary>
        internal const double ConverterSeedEpsilonSeconds = 1.0;

        /// <summary>
        /// Test seam for <see cref="TreeMovesHeldKerbalForIdle"/>: replaces the "does the
        /// committed timeline hold this kerbal now" read (default
        /// <see cref="KerbalsModule.IsReservedNow"/> on <see cref="LedgerOrchestrator.Kerbals"/>).
        /// </summary>
        internal static Func<string, bool> HeldKerbalProbeForTesting;

        /// <summary>
        /// Reindexes an int-keyed dictionary after a deletion: keys above removedIndex shift down by 1.
        /// The entry at removedIndex (if any) is dropped.
        /// </summary>
        internal static void ReindexAfterDelete<T>(Dictionary<int, T> dict, int removedIndex)
        {
            IndexShift.DictAfterDelete(dict, removedIndex);
        }

        // Camera Follow (Watch Mode) region moved to WatchModeController

        // Forwarding methods for external callers (RecordingsTableUI, GhostVesselLoadPatch, etc.)
        internal bool HasActiveGhost(int index) => watchMode.HasActiveGhost(index);
        internal bool IsGhostWithinVisualRange(int index) => watchMode.IsGhostWithinVisualRange(index);

        /// <summary>
        /// A Watch button's range term (design-far-watch.md 12.2): inside today's 50 km watch
        /// range, or past it where a far watch can start. While a far watch runs it is the W
        /// decision alone (the active vessel is the drone, so today's range reads the wrong
        /// vessel). <paramref name="farRefusal"/> is the hover reason when the far watch refuses.
        /// </summary>
        internal bool IsGhostWatchableAtRange(int index, out string farRefusal)
        {
            farRefusal = null;
            if ((farWatch == null || !farWatch.IsRunning)
                && watchMode.IsGhostOnSameBody(index) && watchMode.IsGhostWithinVisualRange(index))
                return true;
            return CanFarWatch(index, out farRefusal);
        }
        internal bool IsGhostOnSameBody(int index) => watchMode.IsGhostOnSameBody(index);

        /// <summary>
        /// The far watch's ship-body term (design-far-watch.md 8.4): the ghost at the player ship's
        /// body. While a far watch runs the active vessel is the drone at the followed ghost's
        /// body, so the ship's own body is compared; otherwise the ship is active and this is the
        /// same-body term.
        /// </summary>
        internal bool IsGhostOnShipBody(int index)
        {
            Vessel ship = farWatch != null && farWatch.IsRunning ? farWatch.Ship : null;
            if (ship == null)
                return watchMode.IsGhostOnSameBody(index);
            return watchMode.IsGhostAtBody(index, ship.mainBody != null ? ship.mainBody.name : null);
        }

        /// <summary>
        /// The body half of every Watch affordance (design-far-watch.md 12.2, step 4): the ghost
        /// on the active vessel's body, or at any other known body when a far watch can run in
        /// this scene (FLIGHT). The range and safety half stays <see cref="IsGhostWatchableAtRange"/>.
        /// </summary>
        internal bool IsGhostOnWatchableBody(int index)
        {
            bool farWatchAvailable = farWatch != null && HighLogic.LoadedScene == GameScenes.FLIGHT;
            WatchModeController.WatchBodyAffordance a = watchMode.ResolveWatchBodyAffordanceForIndex(index, farWatchAvailable);
            return a == WatchModeController.WatchBodyAffordance.SameBody
                || a == WatchModeController.WatchBodyAffordance.OtherBodyFarWatch;
        }
        internal bool IsGhostBodyReadingCurrent(int index) => watchMode.IsGhostBodyReadingCurrent(index);
        /// <summary>
        /// The W / Watch entry every button calls (design-far-watch.md 12.2): the one W decision
        /// the button's enabled state reads (D1). A far ghost on the ship's body starts the far
        /// watch directly, a near ghost during a far watch hands back first, a far ghost during a
        /// settled follow moves the drone to it; a refusal during a far watch does nothing, and
        /// everything else is today's near watch.
        /// </summary>
        internal void EnterWatchMode(int index)
        {
            if (farWatch == null)
            {
                watchMode.EnterWatchMode(index);
                return;
            }
            string hover;
            string recordingId;
            FarWatchState stateBefore = farWatch.State;
            FarWatchWatchRequest d = DecideFarWatchRequest(index, forButton: false, out hover, out recordingId);
            ParsekLog.Info("FarWatch", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "watch request rec=#{0} decision={1} state={2}", index, d, stateBefore));
            if (farWatch.ActOnWatchRequest(d, index, recordingId))
            {
                farWatch.ForgetGroundRefusal();
                return;
            }
            if (d == FarWatchWatchRequest.FollowInFarWatch)
            {
                // A follow switch during a far watch: the drone moves to the new ghost, so the
                // distance from the drone is not the entry distance (12.2 FollowInFarWatch).
                EnterWatchModeForFarWatch(index);
                return;
            }
            if (FarWatchDecisions.RoutesToTodaysEntry(d, stateBefore))
            {
                farWatch.ForgetGroundRefusal();
                watchMode.EnterWatchMode(index);
                return;
            }
            if (d == FarWatchWatchRequest.RefusedNotRewatchMission)
            {
                // The mission-only rule (design-mission-rewatch.md 2): one line per refused press.
                IReadOnlyList<Recording> committedForLog = PlaybackRows.All;
                string name = index >= 0 && index < committedForLog.Count && committedForLog[index] != null
                    ? committedForLog[index].VesselName : "(none)";
                ParsekLog.Info(RewatchDecisions.Tag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Watch refused rec=#{0} vessel='{1}': not a vessel of the rewatched mission", index, name));
                return;
            }
            ParsekLog.Info("FarWatch", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "watch request refused rec=#{0} decision={1} state={2} reason={3}",
                index, d, stateBefore, hover ?? "(none)"));
        }

        /// <summary>
        /// The W decision for ghost <paramref name="index"/>, the same for the button
        /// (<paramref name="forButton"/>: the one-second cached safety verdict) and the click.
        /// </summary>
        private FarWatchWatchRequest DecideFarWatchRequest(int index, bool forButton, out string hover, out string recordingId)
        {
            hover = null;
            recordingId = null;
            IReadOnlyList<Recording> committed = PlaybackRows.All;
            bool inList = index >= 0 && index < committed.Count && committed[index] != null;
            if (inList)
                recordingId = committed[index].RecordingId;
            bool resolvable = inList && engine != null && engine.ghostStates.ContainsKey(index);
            bool watched = inList && watchMode.WatchedRecordingIndex == index;
            bool sameBody = resolvable && IsGhostOnShipBody(index);
            double dist = resolvable ? GhostDistanceToShipForFarWatch(index) : double.NaN;
            // The ground reading is left out for the button: with it a near ghost takes another way to
            // the same watch, and the button is on either way.
            return farWatch.DecideWatchRequest(index, resolvable, watched, sameBody, dist,
                forButton ? "watch-button" : "watch-request", forButton, out hover,
                needsGround: !forButton && resolvable && GhostNeedsGroundView(index, dist));
        }

        /// <summary>
        /// Whether ghost <paramref name="index"/> is low over the ground and so far from the player's
        /// ship that stock draws no ground round it (<see cref="FarWatchGroundView.Needs"/>). The
        /// altitude is the replay's own, which no floating-origin shift or warp tick moves.
        /// </summary>
        internal bool GhostNeedsGroundView(int index, double distanceToShip)
        {
            if (!(distanceToShip >= FarWatchGroundView.EnterDistanceMeters)
                || FarWatchDecisions.IsUnknownDistance(distanceToShip) || !IsGhostOnShipBody(index))
                return false;
            GhostPlaybackState gs = WatchedGhostStateForFarWatch(index);
            if (gs == null || gs.ghost == null || string.IsNullOrEmpty(gs.lastInterpolatedBodyName))
                return false;
            return FarWatchGroundView.Needs(true,
                ReadGhostHeightOverGroundCore(gs.ghost.transform, gs.lastInterpolatedBodyName, gs.lastInterpolatedAltitude),
                distanceToShip);
        }

        /// <summary>The ghost's replayed altitude over the ground under it; NaN for a body with no ground.
        /// Above any terrain by more than the rule's height the ground is not read.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadGhostHeightOverGroundCore(Transform ghost, string bodyName, double altitude)
        {
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            if (body == null || body.pqsController == null)
                return double.NaN;
            double maxTerrain = body.pqsController.radiusMax - body.pqsController.radius;
            if (!(altitude - maxTerrain < FarWatchGroundView.EnterHeightMeters))
                return altitude - maxTerrain;
            Vector3d pos = ghost.position;
            double terrain = body.TerrainAltitude(body.GetLatitude(pos), body.GetLongitude(pos), true);
            return FarWatchGroundView.HeightOverGround(altitude, terrain, body.ocean);
        }

        /// <summary>
        /// The ghost's distance from the player ship: the engine's distance from the active
        /// vessel while no far watch runs (the ship is active), the packed ship's position while
        /// one runs. NaN when the ghost has no position, and while a far watch runs with no ship
        /// (lost, removed by stock, or a Mission Rewatch): the engine's distance is then the
        /// drone's, never the ship's (todo FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS).
        /// </summary>
        internal double GhostDistanceToShipForFarWatch(int index)
        {
            GhostPlaybackState gs;
            if (engine == null || !engine.ghostStates.TryGetValue(index, out gs) || gs == null)
                return double.NaN;
            bool running = farWatch != null && farWatch.IsRunning;
            Vessel ship = running ? farWatch.Ship : null;
            switch (FarWatchShipLiveness.ChooseDistanceSource(running, ship != null))
            {
                case FarWatchShipDistanceSource.EngineDistance:
                    return gs.lastDistance > 0 && !FarWatchDecisions.IsUnknownDistance(gs.lastDistance)
                        ? gs.lastDistance : double.NaN;
                case FarWatchShipDistanceSource.NoShip:
                    ParsekLog.VerboseRateLimited("FarWatch", "ghost-ship-distance-no-ship",
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "ghost distance to the ship rec=#{0}: the far watch has no ship; no reading (NaN), not the drone's distance",
                            index), 5.0);
                    return double.NaN;
            }
            if (gs.ghost == null)
                return double.NaN;
            return ReadGhostShipDistanceCore(gs.ghost.transform, ship);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadGhostShipDistanceCore(Transform ghost, Vessel ship)
        {
            return ((Vector3d)ghost.position - ship.GetWorldPos3D()).magnitude;
        }

        /// <summary>Watch entry with the 50 km entry guard skipped (the drone is moved to the ghost).</summary>
        internal void EnterWatchModeForFarWatch(int index) => watchMode.EnterWatchModeForFarWatch(index);

        /// <summary>
        /// Today's near-watch entry with no far-watch routing: the hand-back's resume (8.4) and
        /// the seam's EnterWatchMode verb (which has the FarWatch verb beside it).
        /// </summary>
        internal void EnterNearWatch(int index) => watchMode.EnterWatchMode(index);

        /// <summary>
        /// Whether W on a ghost the near watch cannot take acts through the far watch, for the
        /// Watch buttons (12.2): a far start while no far watch runs, any acting decision while
        /// one runs. The same decision as the click (<see cref="EnterWatchMode"/>, D1);
        /// <paramref name="reason"/> is the refusal's hover reason, or null for today's.
        /// </summary>
        internal bool CanFarWatch(int index, out string reason)
        {
            reason = null;
            if (farWatch == null || HighLogic.LoadedScene != GameScenes.FLIGHT)
                return false;
            bool running = farWatch.IsRunning;
            FarWatchWatchRequest d = DecideFarWatchRequest(index, forButton: true, out reason, out _);
            return running ? FarWatchDecisions.IsActionable(d) : d == FarWatchWatchRequest.FarWatchDirect;
        }

        internal FarWatchController FarWatch => farWatch;
        internal WatchWarpCapController WatchWarpCap => watchWarpCap;

        /// <summary>
        /// Game seconds until the watched ghost's next watch warp cap stretch (0 inside one),
        /// NaN when none is ahead or nothing is watched. The rewatch jump reads it here so it
        /// does not name the controller.
        /// </summary>
        internal double WatchWarpCapSecondsAhead()
        {
            WatchWarpCapWindow window;
            Recording rec;
            return watchWarpCap != null && watchWarpCap.TryGetWindow(out window, out rec)
                ? window.SecondsToCap
                : double.NaN;
        }

        /// <summary>The watch camera's mode toggle reaches the far watch through here, so the
        /// watch controller does not name the far watch's type (the architecture knot).</summary>
        internal void ApplyFarWatchCameraModeToggle(WatchCameraMode previousMode, WatchCameraMode nextMode, bool carryView, bool cut)
        {
            if (farWatch == null || !farWatch.IsRunning)
                return;
            farWatch.ApplyWatchCameraModeToggle(previousMode, nextMode, carryView, cut);
        }

        /// <summary>The watch switches to another ship, a cut (7.7): the far watch finishes a mode ease under way.</summary>
        internal void SettleFarWatchModeEaseForGhostSwitch() => farWatch?.SettleModeEaseForGhostSwitch();

        /// <summary>The watch is on another ship now (7.7): the far watch's camera is placed for it at once.</summary>
        internal void PlaceFarWatchViewForGhostSwitch() => farWatch?.PlaceViewForGhostSwitch();

        /// <summary>Right after stock wrote the camera pivot (7.7): the far watch's horizon is the
        /// ghost's while the drone is still on its way to it.</summary>
        internal void TurnFarWatchPivotToGhostFrame(FlightCamera cam, Transform pivot) =>
            farWatch?.TurnPivotToGhostFrame(cam, pivot);

        /// <summary>The watch's entry framing was written again by its first reading: the far watch
        /// takes it as its first view (7.7).</summary>
        internal void PlaceFarWatchEntryView()
        {
            if (farWatch == null || !farWatch.IsRunning)
                return;
            farWatch.PlaceEntryView();
        }

        /// <summary>The rewatch's lost watch was found again with its view (7.7).</summary>
        internal void PlaceFarWatchLostWatchView()
        {
            if (farWatch == null || !farWatch.IsRunning)
                return;
            farWatch.PlaceLostWatchView();
        }

        /// <summary>
        /// Mission Rewatch (design-mission-rewatch.md 5.4): the far watch adopts the rewatch
        /// flight's drone with no ship. The session reaches the far watch only through here.
        /// </summary>
        internal bool AdoptRewatchDroneForSession(Vessel drone, int rootIndex, out string refusal)
        {
            refusal = null;
            if (farWatch == null)
            {
                refusal = "no-far-watch";
                return false;
            }
            return farWatch.AdoptRewatchDrone(drone, rootIndex, out refusal);
        }

        /// <summary>
        /// Loads the Space Center with the scene-exit interceptor's one-shot bypass token armed,
        /// so the Merge / Discard dialog and its persistent write do not run (Mission Rewatch's
        /// cold return, design-mission-rewatch.md 6.3).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static void LoadSpaceCenterPastTheSceneExitInterceptor(string reason)
        {
            ParsekLog.Info("Flight", "Space Center load past the scene-exit interceptor reason=" + (reason ?? "(none)"));
            SceneExitInterceptor.s_AllowNextLoadScene = true;
            SceneExitInterceptor.s_AllowNextLoadSceneDestination = GameScenes.SPACECENTER;
            HighLogic.LoadScene(GameScenes.SPACECENTER);
        }

        /// <summary>
        /// Leaves the flight for the Space Center the way a quit without saving does, for a caller
        /// that has just written the game to load to persistent.sfs
        /// (<see cref="RewindInvoker.ReturnToGameBeforeReFly"/>): the flight is dropped with its
        /// world, nothing is committed or saved, and the load is Cold. No merge dialog: this path
        /// passes the scene-exit interceptor with its own token.
        /// </summary>
        internal static void LoadSpaceCenterFollowingTheSave(string cause)
        {
            SceneExitInterceptor.ArmFollowTheSave(GameScenes.SPACECENTER, cause);
            LoadSpaceCenterPastTheSceneExitInterceptor(cause);
        }

        /// <summary>
        /// Loads <paramref name="destination"/> past the scene-exit interceptor the same way
        /// (Mission Rewatch's return to the main menu after a pause-menu Main Menu, design 6.1).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static void LoadScenePastTheSceneExitInterceptor(GameScenes destination, string reason)
        {
            ParsekLog.Info("Flight", "Scene load past the scene-exit interceptor dest=" + destination
                + " reason=" + (reason ?? "(none)"));
            SceneExitInterceptor.s_AllowNextLoadScene = true;
            SceneExitInterceptor.s_AllowNextLoadSceneDestination = destination;
            HighLogic.LoadScene(destination);
        }

        /// <summary>
        /// The Parsek menus key (stock Settings > Input, default Y): a press does what a click
        /// on the toolbar button does. Opening goes through the button so its icon follows;
        /// closing takes the main window's Close path, which closes every Parsek window and
        /// turns the button off.
        /// </summary>
        private void HandleParsekMenusKey()
        {
            if (ParsekToggleKeyInput.ProcessFrame("FLIGHT", toolbarControl != null, uiHiddenByF2, inFlight: true)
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
            ParsekToggleKeyInput.LogToggle("FLIGHT", wasShown, showUI);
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

        // F2 (stock's onHideUI / onShowUI): the rewatch overlay hides with the game's UI.
        private bool uiHiddenByF2;
        private RewatchOverlayMode lastRewatchOverlayMode = RewatchOverlayMode.None;
        private bool lastRewatchBoxHidden;

        private void OnHideUIForRewatchOverlay()
        {
            uiHiddenByF2 = true;
            if (RewatchHooks.CallIsRunning())
                ParsekLog.Verbose(RewatchDecisions.Tag, "overlay: F2 hid the game's UI; the Rewatching box hides with it");
        }

        private void OnShowUIForRewatchOverlay()
        {
            uiHiddenByF2 = false;
            if (RewatchHooks.CallIsRunning())
                ParsekLog.Verbose(RewatchDecisions.Tag, "overlay: F2 showed the game's UI again");
        }

        /// <summary>
        /// Pure: the Watching box is held back in a rewatch when the session hides it (the entry,
        /// the countdown, a leave), while the entry curtain is drawn, or while F2 hides the UI.
        /// Outside a rewatch it is never held back here.
        /// </summary>
        internal static bool RewatchOverlayHidden(RewatchOverlayMode mode, bool curtainDrawn, bool uiHidden)
        {
            if (mode == RewatchOverlayMode.None)
                return false;
            return mode == RewatchOverlayMode.Hidden || curtainDrawn || uiHidden;
        }

        // One line per change of what the rewatch overlay does (OnGUI runs several times a frame).
        private void NoteRewatchOverlay(RewatchOverlayMode mode, bool hidden)
        {
            if (mode == lastRewatchOverlayMode && hidden == lastRewatchBoxHidden)
                return;
            if (mode != RewatchOverlayMode.None || lastRewatchOverlayMode != RewatchOverlayMode.None)
                ParsekLog.Info(RewatchDecisions.Tag, "overlay mode=" + mode + " boxHidden=" + hidden
                    + " (curtain=" + (farWatch != null && farWatch.IsRewatchCurtainDrawn) + " f2=" + uiHiddenByF2 + ")");
            lastRewatchOverlayMode = mode;
            lastRewatchBoxHidden = hidden;
        }

        /// <summary>The far watch has adopted a rewatch drone (the seam's start completion reads it).</summary>
        internal bool IsRewatchAdopted => farWatch != null && farWatch.IsRewatch;

        /// <summary>A far watch was just started for <paramref name="index"/> and has not entered watch mode yet (12.2).</summary>
        internal bool IsFarWatchStartingFor(int index)
        {
            return farWatch != null && farWatch.IsRunning && farWatch.GhostIndex == index
                && watchMode.WatchedRecordingIndex != index;
        }

        /// <summary>
        /// The far-watch clause of the watch overlay (design-far-watch.md 8.4): the return time
        /// and why warp is held, or null when no far watch runs.
        /// </summary>
        internal string BuildFarWatchOverlayClause()
        {
            if (farWatch == null || !farWatch.IsRunning)
                return null;
            // The warp reason names the body under the watched ghost (any body, step 4).
            Vessel ship = farWatch.Ship;
            string body = farWatch.WatchedGhostBodyName
                ?? (ship != null && ship.mainBody != null ? ship.mainBody.bodyName : null);
            return FarWatchDecisions.BuildOverlayClause(Planetarium.GetUniversalTime(), farWatch.ReturnUT,
                farWatch.WarpLimitCause, body);
        }

        /// <summary>
        /// Watch mode exited while the camera drone exists: the far watch ends through its one
        /// teardown (pattern A5) and the camera re-targets the active drone the same frame (7.5).
        /// </summary>
        internal void EndFarWatchOnWatchExit()
        {
            // Item 17: the exit that comes with the watched ghost's end spawn holds the far watch
            // for the switch to the spawned vessel the policy names next, in this frame.
            if (farWatch != null && farWatch.IsRunning && farWatch.TryHoldForEndSpawn())
            {
                FarWatchController.RetargetCameraToDrone("end-spawn-pending");
                return;
            }
            // Item 31: the far watch left the watch itself to follow a mission copy not drawn yet.
            if (farWatch != null && farWatch.IsRunning && farWatch.ConsumeWatchExitKeep())
            {
                FarWatchController.RetargetCameraToDrone("mission-copy-follow");
                return;
            }
            if (farWatch != null && farWatch.IsRunning)
                farWatch.RequestEnd(FarWatchEndReason.WatchExit);
            FarWatchController.RetargetCameraToDrone("watch-exit");
        }

        /// <summary>
        /// A switch to another ghost failed after the old watch had ended, with the camera drone
        /// active: the camera goes to the drone, and the far watch ends itself on its next tick.
        /// False when the drone does not hold focus (the camera goes back to the ship).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal bool TryRetargetCameraToDroneAfterFailedSwitch()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !CameraDrone.Is(active))
                return false;
            FarWatchController.RetargetCameraToDrone("failed-switch");
            return true;
        }

        internal void ExitWatchMode(bool skipCameraRestore = false, string endReason = null) =>
            watchMode.ExitWatchMode(skipCameraRestore, endReason: endReason);

        /// <summary>
        /// A near watch ended with the camera back on the ship: time warp goes to 1x once the ship
        /// holds focus (<see cref="WatchEndWarp"/>, owner ruling 2026-12-01), through the far
        /// watch's pending warp step, which owns the waits.
        /// </summary>
        internal void ScheduleWatchEndWarpReset(string reason)
        {
            if (farWatch != null)
                farWatch.ScheduleNearWatchEndWarpReset(reason);
            else
                ParsekLog.Verbose(WatchEndWarp.Tag, "watch end: no far watch controller; time warp reset dropped reason=" + reason);
        }

        // Static methods forwarded to WatchModeController for test compatibility
        internal static bool IsVesselSituationSafe(Vessel.Situations situation, double periapsis, double atmosphereAltitude) =>
            WatchModeController.IsVesselSituationSafe(situation, periapsis, atmosphereAltitude);
        internal static (int newIndex, string newId) ComputeWatchIndexAfterDelete(
            int watchedIndex, string watchedId, int deletedIndex, List<Recording> recordings) =>
            WatchModeController.ComputeWatchIndexAfterDelete(watchedIndex, watchedId, deletedIndex, recordings);
        internal static bool ShouldUseSurfaceRelativeWatchHeading(
            bool hasAtmosphere, double atmosphereDepth, double altitude) =>
            WatchModeController.ShouldUseSurfaceRelativeWatchHeading(
                hasAtmosphere, atmosphereDepth, altitude);
        internal static (Vector3 forward, Vector3 horizonVelocity, Vector3 headingVelocity,
            string headingFrame, HorizonForwardSource source)
            ComputeWatchHorizonBasis(
                bool hasAtmosphere, double atmosphereDepth, double inverseRotThresholdAltitude,
                double altitude,
                Vector3 up, Vector3 surfaceVelocity, GhostSurfaceVelocitySource surfaceSource,
                Vector3 playbackVelocity, Vector3 rotatingFrameVelocity,
                Vector3 lastForward) =>
            WatchModeController.ComputeWatchHorizonBasis(
                hasAtmosphere, atmosphereDepth, inverseRotThresholdAltitude, altitude,
                up, surfaceVelocity, surfaceSource,
                playbackVelocity, rotatingFrameVelocity, lastForward);
        internal static Vector3 ComputeHorizonForward(Vector3 up, Vector3 velocity, Vector3 lastForward) =>
            WatchModeController.ComputeHorizonForward(up, velocity, lastForward);

        // Literal floor returned by the immediate-clearance resolver when it
        // cannot compute a distance-aware value. Matches the legacy pre-#262
        // hardcoded floor — callers that hit this branch silently regress to
        // the old behavior, so ResolveImmediateLandedGhostClearanceMeters
        // emits a rate-limited warning naming the offending ghost (#373).
        internal const double ImmediateLandedGhostClearanceFallbackMeters = 0.5;

        // -------------------------------------------------------------------
        //  L4 — per-frame spline-eval summary (design doc §19.2 Stage 1).
        //
        //  Counts every successful spline evaluation across Update + LateUpdate
        //  paths and emits a single Verbose Pipeline-Smoothing line per second
        //  with the accumulated count, then resets. Distinct from
        //  ParsekLog.VerboseRateLimited (which suppresses repeated lines and
        //  loses the count); here the count is the payload, so we own the gate.
        //  Wall-clock based (DateTime.UtcNow) so it works in tests without
        //  Unity's Time API and across scene loads where Planetarium UT can
        //  reset to zero.
        // -------------------------------------------------------------------
        private static int s_splineEvalCount;
        private static long s_splineEvalLogLastTicks;
        private const long SplineEvalLogIntervalTicks = TimeSpan.TicksPerSecond; // 1 s

        /// <summary>Test-only wall-clock override for the L4 summary gate.</summary>
        internal static Func<DateTime> NowProviderForTesting;

        // Cache to avoid reconstructing Orbit objects every frame
        internal FlightOrbitCache orbitCache = new FlightOrbitCache();

        // Tracks which (recording index, anchor PID) combos have been logged for loop-relative playback start.
        internal readonly HashSet<long> loggedRelativeStart = new HashSet<long>();
        internal readonly HashSet<string> loggedRecordedRelativeStart =
            new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> loggedRelativeBodyFixedPrimaryStart =
            new HashSet<string>(StringComparer.Ordinal);
        // Tracks which anchor-not-found warnings have been logged
        internal readonly HashSet<long> loggedAnchorNotFound = new HashSet<long>();
        // Phase 4 HR-9: per-(recordingId, sectionIndex) dedup so an unrecognised
        // FrameTag warns once per session instead of every per-frame dispatch.
        // Cleared in the same Cleanup hooks as the other per-session log state.
        internal readonly HashSet<string> unknownFrameTagWarned =
            new HashSet<string>(StringComparer.Ordinal);
        internal const bool NormalPlaybackPointHermiteEnabled = false;

        private const double RecordedAnchorFallbackGapWarnThresholdSeconds = 5.0;

        internal const double RecordedRelativeOffsetSpikeNeighborMaxMeters = 5.0;
        internal const double RecordedRelativeOffsetSpikeMinDeviationMeters = 15.0;

        internal static bool IsFinite(Vector3d value)
        {
            return !double.IsNaN(value.x) && !double.IsInfinity(value.x)
                && !double.IsNaN(value.y) && !double.IsInfinity(value.y)
                && !double.IsNaN(value.z) && !double.IsInfinity(value.z);
        }

        /// <summary>
        /// Accessor for active ghost chains — used by ParsekUI for chain status display.
        /// Returns null when no chains are active.
        /// </summary>
        internal Dictionary<uint, GhostChain> ActiveGhostChains => activeGhostChains;

        internal int ghostChainEvaluationCount;

        /// <summary>
        /// How many times THIS flight-scene instance has run
        /// <see cref="EvaluateAndApplyGhostChains"/>, on any of its exits. Zero means the
        /// scene never derived its chain set (the component is re-created per scene, so a
        /// load always starts at zero). Read by the automation seam's
        /// <c>ListHandles kind=chains</c> to tell "derived an empty set" from "never derived".
        /// </summary>
        internal int GhostChainEvaluationCount => ghostChainEvaluationCount;

        internal void Log(string message) => ParsekLog.Verbose("Flight", message);
        internal void ScreenMessage(string message, float duration) => ParsekLog.ScreenMessage(message, duration);

        // Public accessors for ParsekUI, the watch-mode diagnostics and the pre-cleanup watch exit and
        // camera retarget.
        public bool IsRecording => recorder?.IsRecording ?? false;
        public bool IsPlaying => isPlaying;
        public GameObject PreviewGhost => ghostObject;
        public bool HasActiveTree => activeTree != null;

        // M-C2 EVA seam-verb read-only accessors (design-autotest-eva-missions.md, Data Model
        // / "What Doesn't Change"): two dispatch/completion bits the ParsekTestCommands seam
        // samples. No behavior change; both are pure reads over existing private state.

        /// <summary>True while a deferred split / branch is in progress
        /// (<c>pendingSplitInProgress</c>). The ParsekTestCommands seam's <c>EvaExit</c> defers
        /// on it so the <c>OnCrewOnEva</c> skip path cannot silently swallow the branch.</summary>
        internal bool StructuralSplitPending => pendingSplitInProgress;

        /// <summary>True when Parsek's board-merge machinery is quiescent: no
        /// <c>ChainToVesselPending</c> recorder flag and no <c>pendingBoardingTargetPid</c>. The
        /// seam's <c>EvaBoard</c> completion holds until this reads true so a next FIFO command
        /// can never land inside the board-merge window (F2). On a no-tree run neither token is
        /// ever armed, so the bit reads true and is inert.</summary>
        internal bool BoardMergeQuiescent =>
            !(recorder != null && recorder.ChainToVesselPending) && pendingBoardingTargetPid == 0;

        // Camera follow (watch mode) — forwarded from WatchModeController
        internal bool IsWatchingGhost => watchMode.IsWatchingGhost;
        internal FlightCamera.Modes ResolveNearWatchAutoMode(Vessel v, FlightCamera.Modes stockMode)
            => watchMode != null ? watchMode.ResolveNearWatchAutoMode(v, stockMode) : stockMode;

        /// <summary>Stock just wrote the flight camera's pivot (<see cref="FlightCameraTransformPatch"/>).</summary>
        internal void OnStockCameraTransformWritten(FlightCamera cam) => watchMode?.OnStockCameraTransformWritten(cam);

        /// <summary>Stock is about to take its horizon frame (<see cref="WatchCameraHorizonPatch"/>).</summary>
        internal void TurnStockFrameToGhostHorizon(FlightCamera cam, ref Quaternion frame) =>
            watchMode?.TurnStockFrameToGhostHorizon(cam, ref frame);

        /// <summary>The frame the watch camera's angles are read in (design-far-watch.md 7.7).</summary>
        internal Quaternion ReadWatchCameraFrame(bool stars) => watchMode.ReadWatchCameraFrame(stars);

        internal bool IsFarWatchDroneStillAtShip => farWatch != null && farWatch.IsDroneStillAtShip;

        /// <summary>The far watch changed its held camera frame with the view kept: the roll eases.</summary>
        internal void ArmWatchCameraRollForFarWatch(string context) => watchMode?.ArmWatchCameraRoll(context);
        internal void ArmWatchCameraRollForFarWatch(string context, Vector3 fromForward, Vector3 fromUp, float seconds)
            => watchMode?.ArmWatchCameraRoll(context, fromForward, fromUp, seconds);
        internal int WatchedRecordingIndexForDiagnostics => watchMode != null
            ? watchMode.WatchedRecordingIndex
            : -1;
        internal long WatchedLoopCycleIndexForDiagnostics => watchMode != null
            ? watchMode.WatchedLoopCycleIndex
            : -1;
        internal int WatchedRecordingIndex => watchMode.WatchedRecordingIndex;
        internal long WatchedOverlapCycleIndexForFarWatch => watchMode != null && watchMode.IsWatchingGhost ? watchMode.WatchedLoopCycleIndex : -1;
        internal bool TryGetWatchedGhostRootPoseForFarWatch(out Vector3d worldPosition, out Quaternion worldRotation)
        {
            worldPosition = Vector3d.zero;
            worldRotation = Quaternion.identity;
            return watchMode != null && watchMode.TryGetWatchedGhostRootPose(out worldPosition, out worldRotation);
        }
        /// <summary>
        /// W in a far watch to a newer copy of the watched recording (design-far-watch.md 13 #30):
        /// the W buttons' decision for the slot's copy, which is not the watched copy. The range
        /// is read from the ship (<see cref="GhostDistanceToShipForFarWatch"/>).
        /// </summary>
        internal FarWatchWatchRequest DecideFarWatchRequestForLoopCopy(int index, out double distanceToShip,
            out bool onShipBody)
        {
            distanceToShip = double.NaN;
            onShipBody = false;
            if (farWatch == null)
                return FarWatchWatchRequest.RefusedNoReading;
            IReadOnlyList<Recording> committed = PlaybackRows.All;
            bool resolvable = index >= 0 && index < committed.Count && committed[index] != null
                && engine != null && engine.ghostStates.ContainsKey(index);
            onShipBody = resolvable && IsGhostOnShipBody(index);
            distanceToShip = resolvable ? GhostDistanceToShipForFarWatch(index) : double.NaN;
            return farWatch.DecideWatchRequest(index, resolvable, false, onShipBody, distanceToShip,
                "w-loop-copy", false, out _, needsGround: resolvable && GhostNeedsGroundView(index, distanceToShip));
        }

        /// <summary>Carries out a far-watch-owned W decision for a loop copy (the hand-back).</summary>
        internal bool ActOnFarWatchRequestForLoopCopy(FarWatchWatchRequest d, int index, string recordingId)
        {
            return farWatch != null && farWatch.ActOnWatchRequest(d, index, recordingId);
        }

        /// <summary>The loop cycle the engine slot of <paramref name="index"/> draws, or -1.</summary>
        internal long SlotLoopCycleForFarWatch(int index)
        {
            GhostPlaybackState st;
            return engine != null && engine.ghostStates != null && engine.ghostStates.TryGetValue(index, out st)
                && st != null ? st.loopCycleIndex : -1;
        }
        internal string WatchedIdentityGuidForPolicy => watchMode != null
            ? watchMode.WatchedIdentityGuid
            : null;
        internal int KerbalRowForWarpForPolicy(int watchedIndex, double currentUT) => watchMode != null
            ? watchMode.KerbalRowForWarp(watchedIndex, currentUT)
            : -1;
        internal string DescribeWatchFocusForLogs() => watchMode != null
            ? watchMode.DescribeWatchFocusForLogs()
            : "watch=uninitialized";
        internal string DescribeWatchEligibilityForLogs(int index) => watchMode != null
            ? watchMode.DescribeWatchEligibilityForLogs(index)
            : $"watchEval(rec=#{index} unavailable=watchMode-null)";
        internal bool ExitWatchModeBeforeTimelineGhostCleanup(string context)
        {
            bool isWatchingGhost = watchMode != null && watchMode.IsWatchingGhost;
            string focus = watchMode != null
                ? watchMode.DescribeWatchFocusForLogs()
                : "watch=uninitialized";
            return ExitWatchModeBeforeTimelineGhostCleanup(
                isWatchingGhost,
                watchMode != null
                    ? new Action<bool>(skipCameraRestore => watchMode.ExitWatchMode(skipCameraRestore))
                    : null,
                isWatchingGhost
                    ? new Action(() => RetargetStockCamerasBeforeTimelineGhostCleanup(context, focus))
                    : null,
                context,
                focus);
        }

        internal static bool ExitWatchModeBeforeTimelineGhostCleanup(
            bool isWatchingGhost,
            Action<bool> exitWatchMode,
            Action detachStockCameraTarget,
            string context,
            string watchFocusForLogs = null)
        {
            string cleanupContext = string.IsNullOrEmpty(context)
                ? "timeline-ghost-cleanup"
                : context;
            string focus = string.IsNullOrEmpty(watchFocusForLogs)
                ? "watch=unknown"
                : watchFocusForLogs;

            if (!isWatchingGhost)
            {
                ParsekLog.Verbose("CameraFollow",
                    $"Watch cleanup guard: no active watch mode before {cleanupContext} ({focus})");
                return false;
            }

            if (exitWatchMode == null)
            {
                ParsekLog.Warn("CameraFollow",
                    $"Watch cleanup guard: active watch mode could not be exited before {cleanupContext} ({focus})");
                return false;
            }

            ParsekLog.Info("CameraFollow",
                $"Exiting watch mode before timeline ghost cleanup: context={cleanupContext} skipCameraRestore=true {focus}");
            detachStockCameraTarget?.Invoke();
            exitWatchMode(true);
            return true;
        }

        private void RetargetStockCamerasBeforeTimelineGhostCleanup(
            string context,
            string watchFocusForLogs)
        {
            string cleanupContext = string.IsNullOrEmpty(context)
                ? "timeline-ghost-cleanup"
                : context;
            string focus = string.IsNullOrEmpty(watchFocusForLogs)
                ? "watch=unknown"
                : watchFocusForLogs;
            FlightCamera flightCamera = FlightCamera.fetch;
            Vessel activeVessel = FlightGlobals.ActiveVessel;

            if (flightCamera != null
                && activeVessel != null
                && activeVessel.gameObject != null)
            {
                flightCamera.SetTargetVessel(activeVessel);
                ParsekLog.Verbose("CameraFollow",
                    $"Watch cleanup guard: FlightCamera retargeted to active vessel '{activeVessel.vesselName}' before {cleanupContext} ({focus})");
            }
            else
            {
                ParsekLog.Warn("CameraFollow",
                    $"Watch cleanup guard: could not retarget FlightCamera before {cleanupContext} ({focus}) " +
                    $"camera={(flightCamera != null)} activeVessel={(activeVessel != null)} " +
                    $"activeVesselGo={(activeVessel != null && activeVessel.gameObject != null)}");
            }

            if (!MapView.MapIsEnabled)
                return;

            if (PlanetariumCamera.fetch != null
                && activeVessel != null
                && activeVessel.mapObject != null)
            {
                MapCameraZoom.SetTargetKeepingZoom(
                    PlanetariumCamera.fetch, activeVessel.mapObject, "watch-cleanup-guard");
                ParsekLog.Verbose("GhostMap",
                    $"Watch cleanup guard: PlanetariumCamera retargeted to active vessel '{activeVessel.vesselName}' before {cleanupContext}");
                return;
            }

            ParsekLog.Verbose("GhostMap",
                $"Watch cleanup guard: skipped PlanetariumCamera retarget before {cleanupContext} " +
                $"map={MapView.MapIsEnabled} camera={(PlanetariumCamera.fetch != null)} " +
                $"activeVessel={(activeVessel != null)} mapObject={(activeVessel != null && activeVessel.mapObject != null)}");
        }

        // Flag planting and pick-up capture into the active tree.
        /// <summary>
        /// Appends the planting date to the plaque text, right-aligned via TMP rich text.
        /// </summary>
        internal static string FormatPlaqueWithDate(string originalText, string formattedDate)
        {
            if (string.IsNullOrEmpty(formattedDate))
                return originalText ?? "";

            if (string.IsNullOrEmpty(originalText))
                return formattedDate;

            return originalText + " - " + formattedDate;
        }

        /// <summary>
        /// Checks whether a flag planting event should be recorded for the given vessel.
        /// The planting kerbal must be the recorded vessel (EVA kerbal) or crew on the recorded vessel.
        /// </summary>
        internal static bool ShouldRecordFlagEvent(string placedBy, Vessel recordedVessel)
        {
            if (string.IsNullOrEmpty(placedBy) || recordedVessel == null) return false;

            return CrewContainsKerbalNamed(recordedVessel.GetVesselCrew(), placedBy);
        }

        internal static bool CrewContainsKerbalNamed(List<ProtoCrewMember> crew, string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName) || crew == null)
                return false;

            for (int i = 0; i < crew.Count; i++)
            {
                if (crew[i]?.name == kerbalName)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Finds the background-tracked vessel pid whose live crew contains the flag
        /// planter, so a flag planted by a background tree member (e.g. an EVA kerbal
        /// re-controlled after a vessel switch) can be captured into its recording.
        /// Returns 0 when no background vessel matches. Pure decision helper (crew
        /// lookup injected) so it is unit-testable without a live tree.
        /// </summary>
        internal static uint ResolveBackgroundFlagOwnerPid(
            string placedBy,
            IEnumerable<KeyValuePair<uint, string>> backgroundMap,
            Func<uint, List<ProtoCrewMember>> crewLookup)
        {
            if (string.IsNullOrEmpty(placedBy) || backgroundMap == null || crewLookup == null)
                return 0;

            foreach (var entry in backgroundMap)
            {
                if (entry.Key == 0)
                    continue;
                if (CrewContainsKerbalNamed(crewLookup(entry.Key), placedBy))
                    return entry.Key;
            }

            return 0;
        }

        /// <summary>
        /// Appends a captured flag to a tree recording's FlagEvents, keeping the list
        /// in stable UT order and marking the recording's sidecar dirty so the new
        /// event persists. Used for background-tracked tree members whose FlagEvents
        /// are written straight to the recording; the foreground recorder sorts and
        /// marks dirty at flush time instead. The MarkFilesDirty call is load-bearing:
        /// without it the .prec sidecar is skipped on the next OnSave and the flag is
        /// lost on scene reload (see Recording.MarkFilesDirty).
        /// </summary>
        internal static void AppendFlagEventToTreeRecording(Recording rec, FlagEvent fe)
        {
            if (rec == null)
                return;

            rec.FlagEvents.Add(fe);

            // Stable UT order: ApplyFlagEvents/SpawnFlagVesselsUpToUT cursor-walk the
            // list and break on the first future-UT event, so a recording reused
            // across rewind/re-fly that already holds a higher-UT flag would otherwise
            // shadow the new one. Mirrors the foreground flush sort (#287).
            var sorted = FlightRecorder.StableSortByUT(rec.FlagEvents, e => e.ut);
            rec.FlagEvents.Clear();
            rec.FlagEvents.AddRange(sorted);

            rec.MarkFilesDirty();
        }

        // The post-switch auto-record watch's types: its decisions, triggers, suppression reasons, the
        // watch state and the orbit snapshot. The behaviour is ParsekFlightPostSwitchAutoRecord.
        internal enum PostSwitchAutoRecordStartDecision
        {
            None,
            PromoteTrackedRecording,
            RestoreAndPromoteTrackedRecording,
            StartFreshRecording
        }

        internal enum PostSwitchAutoRecordArmDecision
        {
            None,
            ArmTrackedBackgroundMember,
            ArmOutsider
        }

        internal enum PostSwitchAutoRecordTrigger
        {
            None,
            EngineActivity,
            SustainedRcsActivity,
            AttitudeChange,
            CrewChange,
            ResourceChange,
            PartStateChange,
            LandedMotion,
            OrbitChange,
            // An undock or decouple of the watched vessel (owner ruling 2026-11-18): the
            // recording starts and the separated vessel gets its own child recording.
            StructuralSplit,
            // The watched ship was just built by a base: its flight starts at the build.
            ShipyardBuild,
            // The watched ship docks: the recording starts with both ships still apart, so the
            // dock names them both.
            Dock
        }

        internal enum PostSwitchAutoRecordSuppressionReason
        {
            None,
            Disabled,
            AlreadyRecording,
            NoActiveVessel,
            ActiveVesselMismatch,
            GhostMapVessel,
            RestoreInProgress,
            PendingTransition,
            WarpActive,
            PackedOrOnRails
        }

        internal struct PostSwitchOrbitSnapshot
        {
            public bool IsValid;
            public string BodyName;
            public double SemiMajorAxis;
            public double Eccentricity;
            public double Inclination;
            public double LongitudeOfAscendingNode;
            public double ArgumentOfPeriapsis;
            /// <summary>The body's gravity (m3/s2) and the orbital speed at the reading; 0 when unknown.</summary>
            public double GravParameter;
            public double Speed;
            /// <summary>The length of one physics step at the reading (s).</summary>
            public double PhysicsStepSeconds;
        }

        internal sealed class PostSwitchAutoRecordState
        {
            public uint VesselPid;
            public string VesselName;
            public double ArmedAtUt;
            public string ArmedReason;
            public bool TrackedInActiveTree;
            public string FreshStartParentRecordingId;
            public bool BaselineCaptured;
            public double BaselineCapturedUt;
            public double ComparisonsReadyUt;
            public double NextManifestEvaluationUt;
            public Vector3d BaselineWorldPosition;
            // Physics frames until KSP has a supply route's cargo in the vessel's centre of mass.
            public int RouteCargoMassFrames;
            // The time jump the baseline already knows of (TimeJumpManager.LastClockSetFrame).
            public int BaselineClockSetFrame = int.MinValue;
            public Quaternion BaselineWorldRotation;
            public TrajectoryPoint? BaselineSeedPoint;
            public PostSwitchOrbitSnapshot BaselineOrbit;
            public double AttitudeThresholdExceededAtUt = double.NaN;
            public bool BaselineSasEnabled;
            public int BaselineSasMode;
            public bool RotationCommandSeen;
            // The ship moves without the player until here (StepJumpSteadying); NaN when it does not.
            public double JumpSteadyingUntilUt = double.NaN;
            public bool JumpSteadyingRcsFired;
            // What the window above is for: a jump, a load, the end of a warp or a docking magnet.
            public string SteadyingCause;
            public bool SteeredInMagnetPull;
            public string MagnetPortState;
            // Frames the watch did not compare: a warp ran or the ship was on rails.
            public bool BackFromWarp;
            public bool MagnetPullUnderWarp;
            public List<PartModule> CachedDockingPorts = new List<PartModule>();
            public float PassiveAttitudeDriftDegrees;
            public Dictionary<string, ResourceAmount> BaselineResources;
            public Dictionary<string, InventoryItem> BaselineInventory;
            public Dictionary<string, int> BaselineCrew;
            public HashSet<string> BaselinePartStateTokens = new HashSet<string>();
            // A crashed flight is undecided (design 5.4 game rule 11): the stricter first change.
            public bool CrashedFlightWaits;
            public ShipActPicture ShipPicture;
            public HashSet<uint> PartsTornOff = new HashSet<uint>();
            // The ship's drain valves, read from the baseline on and under warp too: a valve can be
            // opened and the tank empty before the recording starts.
            public readonly DrainValvePoll DrainValves = new DrainValvePoll();
            public readonly List<PartEvent> ValveEvents = new List<PartEvent>();
            public bool ModuleCachesDirty;
            public int CachedPartCount;
            public List<(Part part, ModuleEngines engine, int moduleIndex)> CachedEngines
                = new List<(Part, ModuleEngines, int)>();
            public HashSet<ulong> ActiveEngineKeys = new HashSet<ulong>();
            public Dictionary<ulong, float> EngineThrottleMap = new Dictionary<ulong, float>();
            public List<(Part part, ModuleRCS rcs, int moduleIndex)> CachedRcsModules
                = new List<(Part, ModuleRCS, int)>();
            public Dictionary<ulong, int> RcsFrameCountMap = new Dictionary<ulong, int>();
            public HashSet<ulong> ActiveRcsKeys = new HashSet<ulong>();
            public Dictionary<ulong, float> RcsThrottleMap = new Dictionary<ulong, float>();
            // Separations of the watched vessel seen while nothing recorded it; the next watch
            // frame starts the recording and feeds them to the crash coalescer.
            public List<PostSwitchStructuralSplit> PendingStructuralSplits = new List<PostSwitchStructuralSplit>();
        }

        /// <summary>
        /// One separation of the post-switch watched vessel, captured at the split (snapshot and
        /// pose of the vessel that came off) for the recording the watch is about to start.
        /// </summary>
        internal sealed class PostSwitchStructuralSplit
        {
            public uint ChildPid;
            public bool HasController;
            public string Cause;
            public double UT;
            public uint ChildRootPartPid;
            public ConfigNode PreSnapshot;
            public TrajectoryPoint? PrePoint;
            public string Source;
            // The watched side at the split, used when focus moves to the separated vessel and
            // the watched vessel becomes the one that came off.
            public uint OriginalPid;
            public bool OriginalHasController;
            public uint OriginalRootPartPid;
            public ConfigNode OriginalPreSnapshot;
            public TrajectoryPoint? OriginalPrePoint;
        }

        // Vessel spawning from playback: chain-tip spawn, tree-leaf spawn, chain ghosting at flight
        // ready, orphaned and recovered timeline spawns, proximity candidates, warp-to and
        // fast-forward, and ghost labels.
        /// <summary>
        /// Pure: every vessel pid an active chain holds back on a flight load, the chain key
        /// first, then each claim folded into it (a tug that docks to a depot and carries it to
        /// a station ends both: the walker folds the station's chain into the depot's, and
        /// ghosting the key alone leaves the stale station live for the tip to adopt). A pid
        /// whose live vessel is conclusively another launch of the same craft (a craft-baked
        /// pid: the claim's launch guid and the live one both known and not joined by a link
        /// row) is left out, the key included (todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY:
        /// a fresh launch of the claimed vessel's craft keeps its pid when the claimed vessel is
        /// not live). An unknown guid on either side keeps the pid held: every doubt seals.
        /// <paramref name="liveGuidOf"/> answers the live vessel's launch guid for a pid (null
        /// when unknown or not live).
        /// </summary>
        internal static List<uint> SelectChainPidsToGhost(
            uint chainKey, GhostChain chain, Func<uint, string> liveGuidOf)
        {
            return SelectChainPidsToGhost(chainKey, chain, liveGuidOf, 0u, null);
        }

        /// <summary>
        /// <see cref="SelectChainPidsToGhost(uint, GhostChain, Func{uint, string})"/> for the
        /// flight load, which also knows the vessel that rolled out fresh from the editor in
        /// this scene (<paramref name="freshRolloutPid"/>, 0 = none,
        /// <see cref="SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid"/>): a brand-new
        /// launch is never the vessel a committed flight claims, even when the claim carries no
        /// launch guid. Every pid left out is added to <paramref name="notHeld"/> (when not null)
        /// with its reason, <see cref="ChainClaimNotHeldOtherLaunch"/> or
        /// <see cref="ChainClaimNotHeldFreshRollout"/>.
        /// </summary>
        internal static List<uint> SelectChainPidsToGhost(
            uint chainKey, GhostChain chain, Func<uint, string> liveGuidOf, uint freshRolloutPid,
            List<KeyValuePair<uint, string>> notHeld)
        {
            var pids = new List<uint>();
            var seen = new HashSet<uint>();
            if (chainKey != 0)
            {
                seen.Add(chainKey);
                string keyGuid = chain != null && chain.OriginalVesselPid == chainKey ? chain.LaunchGuid : null;
                TryHoldChainClaim(chainKey, keyGuid, chainKey, liveGuidOf, freshRolloutPid, pids, notHeld);
            }
            if (chain == null || chain.ClaimedVessels == null)
                return pids;
            List<ChainClaimedVessel> held = chain.HeldBackVessels();
            for (int i = 0; i < held.Count; i++)
            {
                ChainClaimedVessel claim = held[i];
                if (claim.Pid == 0 || !seen.Add(claim.Pid))
                    continue;
                TryHoldChainClaim(claim.Pid, claim.LaunchGuid, chainKey, liveGuidOf, freshRolloutPid, pids, notHeld);
            }
            return pids;
        }

        internal const string ChainClaimNotHeldOtherLaunch = "other-launch";
        internal const string ChainClaimNotHeldFreshRollout = "fresh-rollout";

        /// <summary>
        /// Pure: why the live vessel on a chain-claimed pid is not the claimed vessel, or null
        /// when it is (or may be) and stays held. <see cref="ChainClaimNotHeldFreshRollout"/>
        /// when it is the vessel that rolled out fresh from the editor in this scene;
        /// <see cref="ChainClaimNotHeldOtherLaunch"/> when its launch guid and the claim's are
        /// both known and differ with no link row joining them
        /// (<see cref="VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks"/>).
        /// </summary>
        internal static string ResolveChainClaimNotHeldReason(
            uint pid, string claimGuid, string liveGuid, uint freshRolloutPid)
        {
            if (pid == 0)
                return null;
            if (freshRolloutPid != 0 && pid == freshRolloutPid)
                return ChainClaimNotHeldFreshRollout;
            if (VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(liveGuid, claimGuid))
                return ChainClaimNotHeldOtherLaunch;
            return null;
        }

        private static void TryHoldChainClaim(
            uint pid, string claimGuid, uint chainKey, Func<uint, string> liveGuidOf, uint freshRolloutPid,
            List<uint> pids, List<KeyValuePair<uint, string>> notHeld)
        {
            string liveGuid = liveGuidOf != null ? liveGuidOf(pid) : null;
            string reason = ResolveChainClaimNotHeldReason(pid, claimGuid, liveGuid, freshRolloutPid);
            if (reason == null)
            {
                pids.Add(pid);
                return;
            }
            if (notHeld != null)
                notHeld.Add(new KeyValuePair<uint, string>(pid, reason));
            // Asked per frame by the Space Center / Tracking Station disposal gate: rate-limited
            // per pid and reason (a changed answer prints at once).
            ParsekLog.VerboseRateLimited("Ghoster",
                string.Format(CultureInfo.InvariantCulture, "chain-claim-not-held|{0}|{1}|{2}", pid, chainKey, reason),
                string.Format(CultureInfo.InvariantCulture,
                    "Chain claim not held back: pid={0} chain={1} reason={2} liveLaunch={3} claimLaunch={4} " +
                    "(not the claimed vessel)",
                    pid, chainKey, reason, liveGuid ?? "(none)", claimGuid ?? "(none)"));
        }

        /// <summary>
        /// Pure selection half of <see cref="RecoverTimelineSpawnedVessel"/>: does committed
        /// recording <paramref name="rec"/> hold a live timeline spawn of the same vessel the
        /// tree leaf <paramref name="leaf"/> is about to spawn? By launch identity
        /// (<see cref="VesselLaunchIdentity.RecordingsShareVesselIdentity"/>): a renamed copy
        /// of the vessel still qualifies, and a different launch that merely shares the name
        /// never does (its spawned vessel is another real ship). The name decides only for
        /// guid-less legacy recordings.
        /// </summary>
        internal static bool IsTimelineSpawnOfLeafVessel(Recording rec, Recording leaf)
        {
            if (rec == null || leaf == null) return false;
            if (!rec.VesselSpawned || rec.SpawnedVesselPersistentId == 0) return false;
            return VesselLaunchIdentity.RecordingsShareVesselIdentity(rec, leaf);
        }

        /// <summary>
        /// Routes spawn through VesselGhoster for chain tips, or existing
        /// SpawnOrRecoverIfTooClose for normal recordings.
        /// Handles collision-blocked chains: if spawn is blocked, chain stays active.
        /// If chain was previously blocked, tries to spawn at propagated position.
        /// Called by ParsekPlaybackPolicy when engine fires PlaybackCompleted with needsSpawn.
        /// </summary>
        internal void SpawnVesselOrChainTipFromPolicy(Recording rec, int index)
        {
            SpawnHost.SpawnVesselOrChainTip(rec, index);
        }

        /// <summary>
        /// Called by policy when a watched ghost has become a real vessel (item 17, owner ruling
        /// 2026-12-01 11:29Z, replacing the 2026-11-28 switch to it): the watch ends on the
        /// player's original vessel, with one screen message naming the new vessel. A far watch
        /// held for the spawn hands back to the ship (<see cref="FarWatchController.TryEndForGhostSpawned"/>);
        /// the near watch already exited, so the coroutine announces the vessel and gives it
        /// focus only when the original vessel is gone.
        /// </summary>
        internal void OnWatchedGhostSpawnedFromPolicy(uint vesselPid)
        {
            if (farWatch != null && farWatch.TryEndForGhostSpawned(vesselPid))
                return;
            StartCoroutine(DeferredActivateVessel(vesselPid));
        }

        /// <summary>Called by policy just before it leaves a watch whose ghost ends in a spawn (item 17).</summary>
        internal void ArmFarWatchEndSpawnSwitchFromPolicy(int index, string recordingId)
        {
            if (farWatch != null)
                farWatch.ArmEndSpawnSwitch(index, recordingId);
        }


        // UpdateWatchCamera, ProcessWatchEndHoldTimer, FindWatchedGhostState,
        // TryResolveOverlapRetarget moved to WatchModeController

        internal bool IsAnyWarpActive() => GhostPlaybackEngine.IsAnyWarpActiveFromGlobals();

        /// <summary>
        /// The near watch's end for its ghost's spawn: waits up to 5 s for the spawned vessel to
        /// appear, posts the one screen message naming it, and leaves the camera on the player's
        /// vessel (<see cref="WatchEndSpawn.DecideNearFocus"/>); only when that vessel is gone does
        /// focus go to the spawned one, and only when it is loaded (a switch to an unloaded
        /// vessel reloads the scene).
        /// </summary>
        IEnumerator DeferredActivateVessel(uint pid)
        {
            float deadline = UnityEngine.Time.time + 5f;
            while (UnityEngine.Time.time < deadline)
            {
                yield return null;
                Vessel v = FlightGlobals.Vessels?.Find(vessel => vessel.persistentId == pid
                    && !GhostMapPresence.IsGhostMapVessel(vessel.persistentId));
                if (v != null)
                {
                    AnnounceSpawnedVesselAfterNearWatch(v);
                    yield break;
                }
            }
            Log($"WARNING: Could not find spawned vessel pid={pid} within 5 seconds");
        }

        private void AnnounceSpawnedVesselAfterNearWatch(Vessel v)
        {
            Vessel original = FarWatchPlayerVessel.Resolve();
            bool originalUsable = original != null && original != v && original.state != Vessel.State.DEAD;
            NearGhostSpawnedFocus focus = WatchEndSpawn.DecideNearFocus(originalUsable, true, v.loaded);
            string bodyName = v.mainBody != null ? v.mainBody.bodyName : null;
            string message = WatchEndSpawn.FormatSpawnedMessage(v.vesselName, v.situation, bodyName);
            ParsekLog.Info(WatchEndSpawn.Tag, WatchEndSpawn.FormatSpawnedLine(v.persistentId, v.vesselName,
                v.situation, bodyName, false, focus.ToString(), message));
            ParsekLog.ScreenMessage(message, 5f);
            if (focus != NearGhostSpawnedFocus.SwitchToSpawned)
                return;
            v.IgnoreGForces(240);
            FlightGlobals.ForceSetActiveVessel(v);
            Log($"Activated spawned vessel pid={v.persistentId} ({v.vesselName}): the player's vessel is gone");
            ScheduleWatchEndWarpReset(WatchEndWarp.ReasonGhostSpawnedFallback);
        }

        /// <summary>
        /// Static query: returns chain status text for a recording, or null if not in a chain.
        /// Checks whether the recording's vessel PID matches any active ghost chain,
        /// or whether the recording is the tip recording for any chain.
        /// Callable from ParsekUI without needing an instance reference.
        /// </summary>
        internal static string GetChainStatusForRecording(
            Dictionary<uint, GhostChain> chains, Recording rec)
        {
            if (chains == null || chains.Count == 0 || rec == null)
                return null;

            // Check if this recording's vessel is ghosted (vessel PID match)
            GhostChain vesselChain;
            if (rec.VesselPersistentId != 0 &&
                chains.TryGetValue(rec.VesselPersistentId, out vesselChain))
            {
                var info = vesselChain;
                return SpawnWarningUI.FormatChainStatus(info, rec.VesselName, ParsekTimeFormat.PrintGameDate);
            }

            // Check if this recording is the tip recording for any chain
            foreach (var kvp in chains)
            {
                if (kvp.Value.TipRecordingId == rec.RecordingId)
                {
                    return SpawnWarningUI.FormatChainStatus(kvp.Value, rec.VesselName, ParsekTimeFormat.PrintGameDate);
                }
            }

            return null;
        }

        internal static SpawnWarpOutcomeInput BuildSpawnWarpOutcomeInput(
            Recording rec, double targetUT, double elapsedSeconds, bool chainSpawnBlocked,
            bool walkbackExhaustedAtArm, int collisionBlockCountAtArm)
        {
            if (rec == null)
                return new SpawnWarpOutcomeInput { RecordingFound = false, ElapsedSeconds = elapsedSeconds };
            return new SpawnWarpOutcomeInput
            {
                RecordingFound = true,
                SpawnedVesselPersistentId = rec.SpawnedVesselPersistentId,
                VesselSpawned = rec.VesselSpawned,
                SpawnAbandoned = rec.SpawnAbandoned,
                KscRetired = rec.VesselSpawned && rec.SpawnedVesselPersistentId == 0
                    && VesselSpawner.IsSettledAsKscRetirement(rec),
                WalkbackExhausted = rec.WalkbackExhausted,
                CollisionBlockCount = rec.CollisionBlockCount,
                WalkbackExhaustedAtArm = walkbackExhaustedAtArm,
                CollisionBlockCountAtArm = collisionBlockCountAtArm,
                ChainSpawnBlocked = chainSpawnBlocked,
                SpawnAttempts = rec.SpawnAttempts,
                TerminalSpawnCannotSpawnSafely = rec.TerminalSpawnCannotSpawnSafely,
                TerminalSpawnSafetyDeferred = rec.TerminalSpawnSafetyDeferred,
                TerminalSpawnSafetyReasonCode = rec.TerminalSpawnSafetyReasonCode,
                TerminalSpawnNextAttemptUT = rec.TerminalSpawnNextAttemptUT,
                TerminalDecisionAfterWarp = rec.TerminalSpawnSafetyDecisionUT >= targetUT,
                AbandonNote = SpawnWarpOutcomeWatch.GetAbandonNote(rec.RecordingId),
                ElapsedSeconds = elapsedSeconds
            };
        }

        // Split event handlers: dock, undock, EVA, board and joint-break GameEvents, OnPartCouple and
        // OnVesselsUndocking, and the per-frame split helpers Update calls.
        /// <summary>
        /// Not-recording half of <see cref="HandleKerbalLeftVehicleUndock"/>: the same routes
        /// as a hatch EVA (a tracked background parent branch, else the deferred auto-record),
        /// but only once the kerbal holds the focus. A seat dismount moves focus to the kerbal
        /// right after its undock (<c>ForceSetActiveVessel</c>); a claw release keeps it on the
        /// claw's vessel, and an auto-record armed there would wait for, and start on, whatever
        /// EVA kerbal the player next switches to.
        /// </summary>
        internal IEnumerator DeferredKerbalLeftVehicleNotRecording(
            GameEvents.FromToAction<Part, Part> evaData, Vessel kerbalVessel)
        {
            yield return null;
            bool kerbalActive = ShouldRouteKerbalLeftVehicleNotRecording(
                isRecording: IsRecording,
                kerbalVesselAlive: kerbalVessel != null,
                kerbalIsActive: kerbalVessel != null
                    && ReferenceEquals(FlightGlobals.ActiveVessel, kerbalVessel));
            if (!kerbalActive)
            {
                ParsekLog.Verbose("Flight",
                    $"OnVesselsUndocking: kerbal-left-vehicle not routed as a not-recording EVA " +
                    $"(recording={IsRecording} kerbalAlive={kerbalVessel != null} " +
                    $"activePid={FlightGlobals.ActiveVessel?.persistentId ?? 0u})");
                yield break;
            }
            // The background recorder's split check, which runs first, has recorded him.
            if (activeTree != null && activeTree.BackgroundMap.ContainsKey(kerbalVessel.persistentId))
            {
                ParsekLog.Verbose("Flight",
                    $"OnVesselsUndocking: kerbal-left-vehicle already recorded in the background " +
                    $"(kerbalPid={kerbalVessel.persistentId}) - no second EVA branch");
                yield break;
            }
            OnCrewOnEva(evaData);
        }

        /// <summary>Pure gate of <see cref="DeferredKerbalLeftVehicleNotRecording"/>.</summary>
        internal static bool ShouldRouteKerbalLeftVehicleNotRecording(
            bool isRecording, bool kerbalVesselAlive, bool kerbalIsActive)
        {
            return !isRecording && kerbalVesselAlive && kerbalIsActive;
        }

        /// <summary>
        /// Appends a segment event to a tree recording in stable UT order and marks its sidecar
        /// dirty, the segment-event twin of <see cref="AppendFlagEventToTreeRecording"/>.
        /// </summary>
        internal static void AppendSegmentEventToTreeRecording(Recording rec, SegmentEvent evt)
        {
            if (rec == null)
                return;
            rec.SegmentEvents.Add(evt);
            var sorted = FlightRecorder.StableSortByUT(rec.SegmentEvents, e => e.ut);
            rec.SegmentEvents.Clear();
            rec.SegmentEvents.AddRange(sorted);
            rec.MarkFilesDirty();
        }

        /// <summary>
        /// Handles deferred split checks: stops the recorder and starts a deferred vessel-creation
        /// check when FlightRecorder signals a joint break or a decouple-created vessel indicates
        /// a split without a matching joint-break callback.
        /// </summary>
        internal static DeferredSplitCheckTrigger ResolveDeferredSplitCheckTrigger(
            bool pendingSplitInProgress,
            bool recorderIsRecording,
            bool jointBreakPending,
            bool decoupleCreatedVesselsPending)
        {
            if (pendingSplitInProgress || !recorderIsRecording)
                return DeferredSplitCheckTrigger.None;

            if (jointBreakPending)
                return DeferredSplitCheckTrigger.JointBreak;

            if (decoupleCreatedVesselsPending)
                return DeferredSplitCheckTrigger.DecoupleCreatedVessel;

            return DeferredSplitCheckTrigger.None;
        }

        internal static bool ShouldCaptureDecoupleCreatedVessel(
            uint recordedVesselPid,
            uint originalVesselPid)
        {
            return recordedVesselPid != 0 && originalVesselPid == recordedVesselPid;
        }

        internal static bool TrySelectDecouplePartOriginSeed(
            uint rootPartPersistentId,
            TryResolveTrajectoryPoint resolvePartOriginSeed,
            out TrajectoryPoint seed)
        {
            seed = default;
            if (rootPartPersistentId == 0u || resolvePartOriginSeed == null)
                return false;

            return resolvePartOriginSeed(rootPartPersistentId, out seed);
        }

        internal static bool ShouldUseUndockPartOriginSeed(
            uint undockedPartPersistentId,
            uint rootPartPersistentId)
        {
            return undockedPartPersistentId != 0u
                && rootPartPersistentId != 0u
                && undockedPartPersistentId == rootPartPersistentId;
        }

        internal static double ResolveDeferredSplitBranchUT(
            double fallbackUT,
            double exactTriggerUT,
            IEnumerable<uint> newVesselPids,
            IReadOnlyDictionary<uint, TrajectoryPoint> capturedTrajectoryPoints)
        {
            double branchUT = !double.IsNaN(exactTriggerUT) ? exactTriggerUT : fallbackUT;
            if (newVesselPids == null || capturedTrajectoryPoints == null)
                return branchUT;

            foreach (uint pid in newVesselPids)
            {
                TrajectoryPoint point;
                if (!capturedTrajectoryPoints.TryGetValue(pid, out point) || double.IsNaN(point.ut))
                    continue;

                if (double.IsNaN(branchUT) || point.ut < branchUT)
                    branchUT = point.ut;
            }

            return double.IsNaN(branchUT) ? fallbackUT : branchUT;
        }
    }
}
