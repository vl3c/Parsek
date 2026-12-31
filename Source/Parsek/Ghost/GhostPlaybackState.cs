using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal class LightPlaybackState
    {
        public bool isOn;
        public bool blinkEnabled;
        public float blinkRateHz = 1f;
        // The UT of the recorded on / off change the lamp is fading from; NaN: settled.
        public double fadeStartUT = double.NaN;
        // The fade level (0 off, 1 on) the module's lights stood at when that change came.
        public float fadeStartLevel;
    }

    internal class GhostPlaybackState
    {
        public string vesselName;
        // Stamped at state creation in GhostPlaybackEngine.CreatePendingSpawnState
        // from the trajectory's RecordingId. Pure diagnostic plumbing: lets
        // TraceSeparation playback traces look up a sibling ghost (e.g. a
        // debris's parent) by recording id via
        // GhostPlaybackEngine.TryGetGhostWorldByRecordingId so the parent-vs-
        // debris rendered distance can be logged alongside the
        // recorded-data-derived distance. Empty string when no recording id
        // is available (legacy / pending states with null traj).
        public string recordingId;
        public GameObject ghost;
        // The Unity frame the flight positioner last wrote this ghost's world position in, -1
        // before the first write (ParsekFlightGhostPositioner.NoteGhostPositioned). The map icon
        // reads the model's transform as its pose only on that very frame
        // (GhostMapPlacementResolver.IsMeshPoseFresh). Never persisted.
        internal int positionedFrame = -1;
        public int playbackIndex;
        public int kscPlaybackFrameSourceKey;
        public int partEventIndex;
        // The first event at or after the part-event cursor that changes which parts are drawn, and
        // the list and cursor it was looked up for (GhostPlaybackLogic.IsPartsChangeDue). Never persisted.
        internal System.Collections.Generic.List<PartEvent> partsChangeEvents;
        internal int partsChangeFromIndex = -1;
        internal double partsChangeUT = double.PositiveInfinity;
        // The loop-unit part mask (a supply route's docked middle-stop stretch hides the
        // station's parts) was last applied at this part-event cursor and unit-set generation;
        // -1 = not applied to the current ghost hierarchy. Never persisted.
        public int loopPartMaskCursor = -1;
        public int loopPartMaskGeneration = -1;
        // The parts that mask (never a part event) hid on the current ghost hierarchy, so a changed
        // unit set can show them again. Null = none. Never persisted.
        internal HashSet<uint> loopPartMaskHiddenPids;
        public long loopCycleIndex = -1;
        // An own-end loop copy's own clock: the live UT at which recorded UT 0 would play for its cycle
        // under the schedule that drove it last. A cycle number means nothing once the player edits
        // the loop, so a copy whose clock moved is ended instead of being read on the new schedule.
        // NaN on every other ghost. Never persisted.
        public double fallClockOffsetUT = double.NaN;
        // True on a copy of a self-overlapping mission whose end is recorded or trimmed, not a predicted
        // fall's: the wording of its log lines and destroy reasons. Never persisted.
        public bool recordedEndCopy;
        // True once a watched copy reached its own end and stays only as the camera's invisible target
        // until the watch moves to the same vessel's next row. Never persisted.
        public bool endedCopyHeld;
        // Frames a held copy has waited for a next row that already started, and the mesh it hid (one built
        // later is hidden too). Never persisted.
        public int endedCopyWaitFrames;
        public GameObject endedCopyHiddenMesh;
        // True once this state's MeshSpawned trace line was written. An overlap copy writes its
        // MeshDestroyed line only when this is set, so a boundary-overlap secondary or a primary
        // demoted before its build finished (neither ever wrote MeshSpawned) cannot unbalance the
        // ghostlife pairing. Never persisted.
        public bool meshSpawnTraced;
        // BOUNDARY-OVERLAP launch render (docs/dev/plan-launch-boundary-overlap.md): true ONLY for the
        // secondary ghost the engine spawns during the borrow window of a zero-slack re-aim launch loop -
        // the early-launching NEXT instance (N+1) that renders concurrently with the still-live previous
        // instance (the primary). It lives in overlapGhosts[i] STORAGE but is driven by
        // UpdateBoundaryOverlapSecondary, NEVER the self-overlap UpdateOverlapPlayback / expiry path. The
        // watch camera EXCLUDES any state with this flag set (the camera always follows the long-lived
        // primary through-line). Never persisted; reset per scene with the ghost.
        public bool isBoundaryOverlapSecondary;
        // M4b phasing knob: the per-frame body-fixed time shift (seconds) of the launch this unit
        // member is currently replaying (loiter cut < 0, extension > 0; 0 for everything else).
        // Set by GhostPlaybackEngine.UpdateUnitMemberPlayback each frame; the positioner derotates
        // Absolute body-fixed point playback by it (TrajectoryMath.FrameTransform.Shift*). Never
        // persisted.
        public double bodyFixedShiftSeconds;
        // A direct hop's coast lead (GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds): the
        // seconds flown round the orbit while the loop clock is held; 0 for everything else.
        // Stamped by GhostPlaybackEngine.UpdateUnitMemberPlayback before the draw, cleared with
        // the loop turn-back stamp every entry; carried into the placement's LoopTurnBack. Never
        // persisted.
        internal double coastLeadSeconds;
        // The circling orbit the ghost is carried round this frame and whether its Relative sections
        // are drawn from their shadows (LoopTurnBack.Circling / ShadowSections). Stamped and cleared
        // with the coast lead.
        internal LoopCircling circling;
        internal bool shadowSections;
        // The approach whose docked hold draws this ghost on the live station's port this frame
        // (GhostPlaybackEngine.StationDockedHold.cs), null for every other ghost. A position read
        // then answers with the port, never with the recorded dock spot. Stamped and cleared with
        // the coast lead.
        internal LoopStationApproachPlan dockedHold;
        // Where the last frame drew this ship beside the live station it flies up to (LoopStationSpot); null when it was
        // never drawn so.
        internal LoopStationSpot stationSpot;
        // The launch cut bodyFixedShiftSeconds was worked out from, null when it is not a launch cut's
        // (GhostPlaybackEngine stamps the two together). A position read asks it for the shift of the
        // recorded time it reads (GhostPlaybackLogic.ResolveReadKnobShiftSeconds): on the tick that
        // crosses the cut the stamped number is still the last frame's, hundreds of km off.
        // Never persisted.
        internal LaunchCutClock launchCut;
        // Loop turn-back (todo LOOP-BODY-FIXED-PHASE-MISMATCH). The engine stamps the loop's
        // surface-coupled bodies (null outside a loop) and the live UT of the frame it drove the
        // ghost in; each positioner entry writes the replay offset of the placement it draws
        // (live UT minus the drawn UT, 0 outside a loop) and turns an Absolute body-fixed point on
        // an orbit-only body back by it (LoopTurnBack.ResolveShiftSeconds).
        // Never persisted.
        internal LoopTurnBackBodies loopTurnBackBodies;
        internal double loopTurnBackLiveUT;
        // The bodies whose conics this ghost's trajectory already hands out turned with the arrival
        // (a turned later piece, ReaimedPieceTrajectory.TurnedConicBodiesOf), none otherwise. Stamped
        // with the loop turn-back: a checkpoint conic on one takes no loop planet turn on top.
        internal TurnedBodies turnedConicBodies;
        // Landing-turn rider stamp (todo REAIM-LANDING-DROPPED-STAGE-TURN): the target body when
        // this ghost is a dropped stage of a turned landing window (its orbit pieces on that body
        // take the planet turn), null otherwise; and the frame's live UT. Written by the engine
        // (GhostPlaybackLogic.StampLandingTurnRider) before anything positions the ghost.
        internal string landingTurnRiderBody;
        internal double landingTurnRiderLiveUT = double.NaN;
        internal double loopReplayOffsetSeconds;
        // The station ladder's start station of a route's docking ship (StartStationPhase):
        // stamped by GhostPlaybackEngine.UpdateUnitMemberPlayback on the station approach
        // carrier's frames, cleared with the loop turn-back stamp every entry; carried into the
        // placement's LoopTurnBack. Never persisted.
        internal StartStationPhase startStationPhase;
        public Dictionary<uint, List<uint>> partTree;
        // The snapshot's own tree while partTree carries an arm that changed ends, else null.
        internal Dictionary<uint, List<uint>> snapshotPartTree;
        // Y4: the snapshot the ghost was built from (the one partTree is read from), and its part
        // tree and attach nodes, read on the first recorded joint break only; the last decouple
        // burst drawn, so an omni decoupler's several joints burst once.
        internal ConfigNode decoupleSnapshot;
        // The root part pid of decoupleSnapshot (0 = none or unreadable): a Decoupled event on it
        // is a false joint break and must not hide the whole ghost (RootPartDecouple).
        internal uint decoupleSnapshotRootPid;
        internal GhostDecoupleTopology decoupleTopology;
        internal uint lastDecoupleBurstPid;
        internal double lastDecoupleBurstUT = double.NaN;
        internal int lastDecoupleBurstFrame = -1;
        public HashSet<uint> logicalPartIds;
        // Keyed FlightRecorder.EncodeEngineKey(pid, canopy index): a stock chute is canopy 0, a
        // RealChute part one entry per canopy. Read through GhostPlaybackLogic.TryGetParachuteInfo.
        public Dictionary<ulong, ParachuteGhostInfo> parachuteInfos;
        // The first UT of the trajectory the part events walk, where the recorder writes its
        // start seeds: a chute event at or before it shows the stage's end, a later one grows
        // (GhostPlaybackLogic.CanopyGrowth.cs). Set by ApplyPartEvents; NaN: every event grows.
        internal double parachuteGrowthFloorUT = double.NaN;
        // True once a part-event walk applied a parachute event to this ghost; a walk that
        // starts over then re-stows the chutes first (GhostPlaybackLogic.ApplyPartEvents).
        internal bool parachuteEventsApplied;
        public Dictionary<uint, JettisonGhostInfo> jettisonInfos;
        public Dictionary<ulong, EngineGhostInfo> engineInfos; // key = EncodeEngineKey(pid, moduleIndex)
        public Dictionary<ulong, RcsGhostInfo> rcsInfos;   // separate from engineInfos — keys can overlap for same part
        public Dictionary<ulong, AudioGhostInfo> audioInfos; // engine/RCS audio — keyed same as engineInfos/rcsInfos
        public bool audioMuted;                              // true during high warp or when ghost hidden
        public bool audioPaused;                             // true while stock pause menu is open
        public float atmosphereFactor = 1f;                  // 0 in vacuum, 1 at sea level — updated per frame. Init 1 so first-frame events aren't swallowed.
        public CelestialBody cachedAudioBody;                // cached body for atmosphere lookup (avoid per-frame Find)
        public string cachedAudioBodyName;                   // body name the cache was built for
        public Dictionary<ulong, RoboticGhostInfo> roboticInfos; // key = EncodeEngineKey(pid, moduleIndex)
        // Arms that changed the end they hang by (GhostPlaybackLogic.DockedEnds). Null until the
        // first such event, and again when the walk starts over.
        internal GhostDockedArms dockedArms;
        public Dictionary<uint, DeployableGhostInfo> deployableInfos;
        public Dictionary<uint, WheelDamageGhostInfo> wheelDamageInfos;
        // S2: the deployable families with an interpolated stow<->deploy transition in flight this
        // frame. Entries are appended by ApplyDeployableState's animated path and dropped by
        // UpdateActiveDeployables at progress >= 1, so a ghost with nothing moving pays one
        // null/Count check per frame. Cleared wholesale on a loop cycle (a mid-transition panel
        // must re-stow, not resume against the new cycle's clock).
        internal List<DeployableGhostInfo> activeDeployableTransitions;
        // The end-marked deploy events of the trajectory this state replays, with the previous
        // same-part event's UT (GhostPlaybackLogic.BuildEndMarkedDeploySchedule), built once per
        // PartEvents list and count; and the look-ahead horizon over the deployable infos.
        internal List<EndMarkedDeployEntry> endMarkedDeploySchedule;
        internal object endMarkedDeployScheduleSource;
        internal int endMarkedDeployScheduleCount = -1;
        internal object endMarkedHorizonSource;
        internal double endMarkedHorizonSeconds;
        // For each robotic event of the trajectory this state replays, the index of the next
        // robotic event of the same module (-1 for none and for every other event), built once
        // per PartEvents list and count (GhostPlaybackLogic.EnsureRoboticNextEventIndex); and
        // whether any servo currently holds an interpolation segment.
        internal int[] roboticNextEventIndex;
        internal object roboticNextEventIndexSource;
        internal int roboticNextEventIndexCount = -1;
        internal bool roboticSegmentsArmed;
        // S3: gimbals / control surfaces / sun-tracking pivots discovered at build time. Null when
        // the craft carries none, which is the common case and costs one null check per frame.
        internal SynthesizedMotionGhostInfos synthesizedMotionInfos;
        // The parts painted during the flight, each made at its first repaint; null for none.
        internal Dictionary<uint, GhostRepaintInfo> repaints;
        // S3 attitude derivative. The ghost's APPLIED world rotation on the previous synthesis
        // frame, and the UT it was applied at. Deliberately the applied TRANSFORM and never a
        // TrajectoryPoint.rotation read out of a flat Points list: in a RELATIVE track section that
        // field is an anchor-local rotation, not srfRelRotation, and differencing the two would be
        // frame-mixing. The transform is post-resolution on every playback path.
        internal Quaternion prevSynthRotation = Quaternion.identity;
        internal double prevSynthUT = double.NaN;
        /// <summary>EMA-smoothed body-axis angular velocity, deg/s, in the ghost's own local frame.</summary>
        internal Vector3 smoothedAngularVelocity;
        // S3 wheel steering: the ghost's previous ground-track heading (unit vector, world) and the
        // UT it was sampled at. One per ghost, shared by every steered wheel.
        internal Vector3 prevGroundHeading;
        internal double prevGroundHeadingUT = double.NaN;
        internal float smoothedHeadingRateDegPerSec;
        // S3 launch dust (stock's ModuleSurfaceFX rule, GhostPlaybackEngine.LaunchDust.cs). Each
        // emitter is built lazily on the first frame a lit engine's raycast raises that surface,
        // under the same per-frame build cap the lazy reentry build uses.
        internal LaunchDustInfo launchDustInfo;
        // The last launch dust log signature (GhostPlaybackLogic.ComputeLaunchDustLogSignature):
        // the dust line is written only when it changes.
        internal int launchDustLogSignature = int.MinValue;
        // The coarse half of that signature (the surfaces drawn, any pad hit, the skip reason):
        // a change in it is always written, a strength-only change is rate limited.
        internal int launchDustLogKind = int.MinValue;
        // P9 Y6 water splash (GhostPlaybackEngine.Splash.cs): the per-part wet flags, the part
        // boxes and the last evaluated UT, built lazily the first time the ghost comes low over an
        // ocean body. Holds part transforms, so it goes with the ghost's visuals; a rebuilt ghost
        // starts with none and reseeds (no splash for a ghost that appears already afloat).
        internal GhostSplashInfo splashInfo;
        // Owner ruling Q1 (b): the pids judged in the water at their death by the latest splash
        // evaluation (cleared at the start of each one), read by the Destroyed part event and the
        // Destroyed ending's per-part blasts, which then play no explosion. Null until first used.
        internal HashSet<uint> splashWaterDeathPids;
        // S4 EVA: the three recorded flags plus the lazily-built jetpack puff. The flags live on
        // the state rather than being re-derived from the event stream each frame so the plume gate
        // is a pure read of three bools (GhostPlaybackLogic.ShouldEmitEvaJetpackPlume) and the
        // loop-cycle reset has something to clear. A non-EVA ghost never sets any of them and never
        // builds a plume.
        internal bool evaJetpackDeployed;
        internal bool evaJetpackThrusting;
        internal bool evaRagdoll;
        internal EvaJetpackPlumeInfo evaJetpackPlumeInfo;
        /// <summary>True once a plume build was attempted and failed, so it is never re-tried.</summary>
        internal bool evaJetpackPlumeUnavailable;
        /// <summary>
        /// Playback UT of the part-event walk that last emitted a jetpack puff burst, so many
        /// thrust starts consumed in one walk puff once (GhostPlaybackLogic.TryClaimEvaJetpackPuffBurst).
        /// </summary>
        internal double evaJetpackPuffBurstWalkUT = double.NaN;
        /// <summary>
        /// Playback UT of the last part-event walk since an engine or thruster stopped and left its
        /// particles to fade (GhostPlaybackLogic.KeepOrClearStoppedFx); NaN when nothing was left.
        /// </summary>
        internal double stoppedFxFadeUT = double.NaN;
        public Dictionary<uint, HeatGhostInfo> heatInfos;
        // Every heat info's nozzle glows, flat; null when the ghost has none.
        internal List<NozzleGlowInfo> nozzleGlows;
        // The variable nozzles among them, one per part; null when the ghost has none.
        internal List<NozzlePoseInfo> nozzlePoses;
        internal double nozzleGlowStartUT = double.NaN;
        public Dictionary<uint, LightGhostInfo> lightInfos;
        public Dictionary<uint, LightPlaybackState> lightPlaybackStates;
        // Lamps whose Waterfall light effects read the air (GhostPlaybackLogic.UpdateWaterfallLightFxAir's
        // work list); 0 on every ghost without one, so the per-frame drive returns at once.
        internal int waterfallAirLightFxCount;
        // The Waterfall engine and thruster plumes; null on a ghost with none (every stock install).
        internal GhostWaterfallPlumes waterfallPlumes;
        // The jet nozzles that leave a trail of the mod Contrails; null on a ghost with none.
        internal GhostContrailSet contrails;
        public Dictionary<uint, List<ColorChangerGhostInfo>> colorChangerInfos;
        public Dictionary<uint, FairingGhostInfo> fairingInfos;
        // M1 build-time module baselines read from the ghost snapshot, keyed by
        // persistentId. Applied once at spawn (after the stow/cold baselines, before the
        // prefix event replay) and re-applied on every loop cycle, so cycle N+1 restarts
        // from the recorded look instead of the all-stowed prefab look. Null when the
        // snapshot carried nothing readable.
        public Dictionary<uint, SnapshotPartBaseline> snapshotBaselines;
        public List<CompoundPartGhostInfo> compoundPartInfos;
        public Dictionary<uint, GameObject> fakeCanopies;
        public ReentryFxInfo reentryFxInfo;
        // Bug #450 B3: true when trajectory had reentry potential at spawn but the
        // expensive TryBuildReentryFx call was deferred to the first in-atmosphere
        // frame. Transitions to false the moment a lazy build fires, or when the ghost
        // has no loaded visuals (ClearLoadedVisualReferences clears it too). One-shot per
        // ghost lifetime.
        public bool reentryFxPendingBuild;
        public MaterialPropertyBlock reentryMpb; // per-ghost to avoid shared-state bugs with overlapping ghosts
        public bool explosionFired;
        /// <summary>The ghost of a ship that broke up, on its way to the ships it broke into; null on any other.
        /// Never persisted.</summary>
        internal BreakupSeam breakupSeam;
        public bool pauseHidden;
        public bool rcsSuppressed;
        public bool visualFxSuppressed;  // true when ApplyFrameVisuals stopped engine FX via suppressVisualFx; drives the symmetric engine-FX restart on un-suppress
        public bool fidelityReduced;     // true when ReduceFidelity soft cap disabled some renderers
        public bool distanceLodReduced;  // true when distance-based LOD applied ReduceFidelity
        public List<Renderer> fidelityDisabledRenderers; // renderers disabled by ReduceFidelity (for precise restore)
        public bool simplified;          // true when SimplifyToOrbitLine soft cap hid the ghost mesh
        public bool deferVisibilityUntilPlaybackSync; // fresh/rebuilt ghost stays hidden until positioned and synced
        // Bug #613 (PR #594 P1): set to true by the relative-frame positioner
        // when the recorded anchor pid is unresolvable in the current scene
        // (most common cause: a Re-Fly rewind erased the original anchor
        // vessel). The engine's per-frame render path clears the flag before
        // calling the positioner, reads it after positioning, and gates the
        // visuals / activation / appearance pipeline on it: a retired ghost
        // skips ApplyFrameVisuals' transient events (engine plumes from a
        // stale position would be wrong), skips ActivateGhostVisualsIfNeeded
        // (which would otherwise unconditionally re-show the ghost the same
        // frame it was hidden), and skips TrackGhostAppearance (logging a
        // root=(0,0,0) appearance for a retired ghost was the original
        // misleading symptom). FX teardown still runs via ApplyFrameVisuals
        // with suppressVisualFx=true so previously-emitting plumes/audio
        // get cleanly stopped on the retire frame. One-frame scope: the
        // engine resets it at the top of the next per-frame render pass for
        // this state.
        public bool anchorRetiredThisFrame;
        internal bool positionedThisFrame;
        /// <summary>Real time (Time.realtimeSinceStartup) of the last frame the warp exemption
        /// lifted this state's visual-range hide; NaN when it never did. Read by the hidden-ghost
        /// path to keep the model loaded for a while at 1x instead of rebuilding it at the next
        /// warp (GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded).</summary>
        internal float warpZoneExemptLastRealtime = float.NaN;
        public Transform cameraPivot; // child of ghost; centroid of active parts — camera targets this
        /// <summary>The middle of the parts shown, ghost-local: where the camera pivot belongs. The
        /// pivot itself runs behind it for half a second on the watched ghost (WatchPivotEase).</summary>
        internal Vector3 cameraPivotCentre;
        /// <summary>The same middle kept on a part, ghost-local: where the target marker sits. Null until
        /// the parts were read. Ask <see cref="GhostHullCentre.TryRead(GhostPlaybackState, out Vector3)"/>.</summary>
        internal Vector3? hullCentre;
        public Transform horizonProxy; // child of cameraPivot; horizon-aligned rotation for locked camera mode
        /// <summary>The successor state that took this state's ghost at a chain seam (todo
        /// SEAM-HANDOVER-NEAR-WATCH). Read only while this state holds no ghost, so the watch, which
        /// moves to the successor after the frame's loop, reads the ghost where it went for the rest
        /// of that frame. Cleared with the visual references.</summary>
        internal GhostPlaybackState seamGhostTakenBy;
        public PendingGhostVisualBuild pendingVisualBuild; // bug #450 B2: multi-frame snapshot build in progress
        public PendingSpawnLifecycle pendingSpawnLifecycle; // first-spawn / loop / overlap lifecycle event to fire when pending build completes
        public TrajectoryPlaybackFlags pendingSpawnFlags; // persisted with the lifecycle so watch-forced completion still fires the correct event payload
        // Recorded world vector as sampled: surface-relative below the body's
        // inverseRotThresholdAltitude, inertial above it, in the recording session's
        // world axes. Not a ground speed; readers that need one use
        // lastInterpolatedSurfaceVelocity.
        public Vector3 lastInterpolatedVelocity;
        // Velocity relative to the body surface, in today's world axes, derived from
        // body-fixed positions (or a known stationary hold / orbit). Meaningful only
        // when lastInterpolatedSurfaceVelocitySource != None.
        public Vector3 lastInterpolatedSurfaceVelocity;
        public GhostSurfaceVelocitySource lastInterpolatedSurfaceVelocitySource;
        // The surface speed stock's vessel.speed would read here, from the bracket's recorded
        // speeds (NaN = none), and the chord it was derived with (GhostSurfaceVelocity.SpeedForAeroFx).
        public float lastInterpolatedStockSurfaceSpeed = float.NaN;
        public Vector3 lastInterpolatedStockSpeedChord;
        public string lastInterpolatedBodyName;
        public double lastInterpolatedAltitude;
        // Air density cache of GhostPlaybackLogic.UpdateEngineSmokeTrailFades, keyed by body
        // and altitude (a pure function of both), so it needs no reset.
        internal string smokeDensityBodyName;
        internal double smokeDensityAltitude = double.NaN;
        internal double smokeDensity;
        // Air cache of GhostPlaybackLogic.UpdateEngineThrustFractions (a pure function of its own
        // keys, so it needs no reset); the serial counts its refreshes.
        internal GhostEngineAir engineAir;
        internal int engineAirSerial;
        // Ground-contact gate memo for RoboticVisualMode.WheelGroundSpeed spin. See
        // WheelGroundContactMemo and GhostPlaybackLogic.ResolveWheelGroundContact.
        internal WheelGroundContactMemo wheelGroundContact;
        public Vector3 lastValidHorizonForward; // fallback forward direction when velocity near zero
        public RenderingZone currentZone = RenderingZone.Physics; // distance-based rendering zone
        // The last zone pass hid this ghost by distance, so the positioning path is skipped and
        // lastInterpolatedBodyName is old. True already inside RenderingZone.Visual, past
        // DistanceThresholds.GhostFlight.LoopSimplifiedMeters.
        internal bool hiddenByZone;
        public double lastDistance; // meters from active vessel, updated per frame in ApplyZonePolicy
        public double lastRenderDistance = double.NaN; // meters from the active render camera/reference, updated per frame in ApplyZonePolicy
        public int flagEventIndex;               // tracks which flags have been spawned
        // The part an EVA kerbal held while placing it (GhostHeldPart, design section 4.14): the
        // parsed samples (read once per segment-event list), the mesh drawn under the ghost and
        // the part / variant it was built for. Never persisted.
        public List<HeldPartSample> heldPartSamples;
        public List<SegmentEvent> heldPartSamplesSource;
        public int heldPartSamplesSourceCount = -1;
        public GameObject heldPartVisual;
        public string heldPartVisualPart;
        public string heldPartVisualVariant;
        // The last build of this part and variant drew nothing: not retried until the part changes.
        public bool heldPartBuildFailed;
        public double heldPartShownSampleUT = double.NaN;
        // The recorded UT this ghost's parts were last driven to (NaN: not yet), and the cable events of
        // its recording (GhostCables, design section 4.17), read once per list. Never persisted.
        internal double drawnUT = double.NaN;
        internal List<CableSample> cableSamples;
        internal List<SegmentEvent> cableSamplesSource;
        internal int cableSamplesSourceCount = -1;
        // The ghost's kerbals (GhostKerbalAnimator, design section 4.16), found on its first visible
        // frame; the rigs are components of the ghost and die with it.
        internal GhostKerbal[] ghostKerbals;
        /// <summary>The ghost is one kerbal on EVA, not a vessel with one aboard.</summary>
        internal bool kerbalAlone;
        // The ghost's scorch, soot and dust (GhostMarks), found the same way.
        internal GhostMarks[] marks;
        public bool hadVisibleRenderersLastFrame; // true after the ghost produced visible mesh on the previous frame
        // The renderer that proved it: while this one is drawn, no walk over every part of the ghost.
        internal Renderer shownRenderer;
        public int appearanceCount;              // increments every time the ghost becomes visibly rendered again
        public bool initialRelativeActivationHiddenPrimed;
        public int initialRelativeActivationHiddenFramesRemaining;
        // Set at CreatePendingSpawnState time from flags.isChainSeamSuccessor. Sticky for the
        // life of the state. Read by ShouldHoldInitialActivationHiddenThisFrame to skip the
        // activation-settle fall-through (the predecessor's continuous terminal pose removes
        // the fresh-spawn race the settle window exists to mask), and by ResolveVisiblePlaybackUT to
        // draw the first frame at the present instead of the first sample.
        public bool spawnedAtChainSeam;
        // Set at CreatePendingSpawnState time from flags.isSeatDismountSuccessor: an EVA kerbal
        // whose parent recording ended on his dismount from a seat, its ghost drawing him in the
        // seat until that end (GhostPlaybackLogic.ClassifyHeldDismount). Same lifetime
        // and reset as spawnedAtChainSeam.
        public bool spawnedAtSeatDismount;
        // The kerbal part this ghost's recording decouples in its last moments (a seat dismount
        // the recording ends on), kept drawn until his own ghost is or this one ends; 0 when none.
        // Set at bind, with the recording of his EVA (null when none).
        public uint heldDismountKerbalPartPid;
        public string heldDismountEvaRecordingId;

        /// <summary>The spawn continues a ghost drawn the frame before (a chain seam, a seat
        /// dismount), so the fresh first-appearance settle has nothing to mask.</summary>
        internal bool SpawnedAtContinuousSeam => spawnedAtChainSeam || spawnedAtSeatDismount;

        /// <summary>Sets the snapshot a joint break's decoupler is read from (where partTree is
        /// set), dropping the topology read from an earlier one.</summary>
        internal void SetDecoupleSnapshot(ConfigNode snapshot)
        {
            decoupleSnapshot = snapshot;
            decoupleSnapshotRootPid = RootPartDecouple.ReadSnapshotRootPartPid(snapshot);
            decoupleTopology = null;
            lastDecoupleBurstPid = 0;
            lastDecoupleBurstUT = double.NaN;
            lastDecoupleBurstFrame = -1;
        }

        /// <summary>
        /// The snapshot's topology, read on first use; null with no snapshot. <paramref name="partNameOf"/>
        /// is the ghost builder's part-name reader, passed in so this state names no builder type.
        /// </summary>
        internal GhostDecoupleTopology EnsureDecoupleTopology(Func<string, string> partNameOf)
        {
            if (decoupleTopology == null && decoupleSnapshot != null)
            {
                decoupleTopology = GhostDecoupleTopology.Parse(decoupleSnapshot, partNameOf);
                ParsekLog.Verbose("DecoupleFx",
                    $"Read the joint-break topology of '{vesselName}': parts={decoupleTopology.PartCount}");
            }
            return decoupleTopology;
        }

        internal void ClearLoadedVisualReferences()
        {
            ghost = null;
            parachuteInfos = null;
            jettisonInfos = null;
            engineInfos = null;
            rcsInfos = null;
            audioInfos = null;
            audioMuted = false;
            audioPaused = false;
            cachedAudioBody = null;
            cachedAudioBodyName = null;
            wheelGroundContact = default;
            roboticInfos = null;
            dockedArms = null;
            deployableInfos = null;
            wheelDamageInfos = null;
            activeDeployableTransitions = null;
            synthesizedMotionInfos = null;
            repaints = null;
            prevSynthRotation = Quaternion.identity;
            prevSynthUT = double.NaN;
            smoothedAngularVelocity = Vector3.zero;
            prevGroundHeading = Vector3.zero;
            prevGroundHeadingUT = double.NaN;
            smoothedHeadingRateDegPerSec = 0f;
            // launchDustInfo holds Unity objects; GhostVisualBuilder.DestroyLaunchDust removed
            // them in DestroyGhostResourcesWithMetrics before this runs.
            launchDustInfo = null;
            launchDustLogSignature = int.MinValue;
            launchDustLogKind = int.MinValue;
            splashInfo = null;
            splashWaterDeathPids = null;
            // S4: same contract as launchDustInfo (DestroyEvaJetpackPlume).
            evaJetpackPlumeInfo = null;
            evaJetpackPlumeUnavailable = false;
            evaJetpackPuffBurstWalkUT = double.NaN;
            stoppedFxFadeUT = double.NaN;
            evaJetpackDeployed = false;
            evaJetpackThrusting = false;
            evaRagdoll = false;
            ghostKerbals = null;
            kerbalAlone = false;
            marks = null;
            heatInfos = null;
            nozzleGlows = null;
            nozzlePoses = null;
            nozzleGlowStartUT = double.NaN;
            heldDismountKerbalPartPid = 0u;
            heldDismountEvaRecordingId = null;
            lightInfos = null;
            lightPlaybackStates = null;
            waterfallAirLightFxCount = 0;
            waterfallPlumes = null;
            contrails = null;
            colorChangerInfos = null;
            fairingInfos = null;
            snapshotBaselines = null;
            compoundPartInfos = null;
            fakeCanopies = null;
            reentryFxInfo = null;
            reentryFxPendingBuild = false;
            reentryMpb = null;
            pauseHidden = false;
            rcsSuppressed = false;
            visualFxSuppressed = false;
            fidelityReduced = false;
            distanceLodReduced = false;
            fidelityDisabledRenderers = null;
            simplified = false;
            deferVisibilityUntilPlaybackSync = false;
            anchorRetiredThisFrame = false;
            positionedThisFrame = false;
            cameraPivot = null;
            hullCentre = null;
            horizonProxy = null;
            seamGhostTakenBy = null;
            pendingVisualBuild = null;
            pendingSpawnLifecycle = PendingSpawnLifecycle.None;
            pendingSpawnFlags = default;
            hadVisibleRenderersLastFrame = false;
            shownRenderer = null;
            initialRelativeActivationHiddenPrimed = false;
            initialRelativeActivationHiddenFramesRemaining = 0;
            // The chain-seam fast-path applies to "this spawn was a seam", not "this state
            // ever started at a seam". A long-lived state that distance-LOD unloads and
            // re-hydrates 3 minutes later must NOT silently take the activation-settle
            // skip on the rehydration — that rebuild has no predecessor terminal-pose
            // continuity claim. Reset alongside the other initial-hide state machine fields.
            spawnedAtChainSeam = false;
            spawnedAtSeatDismount = false;
        }

        public void SetInterpolated(InterpolationResult r)
        {
            lastInterpolatedVelocity = r.velocity;
            lastInterpolatedSurfaceVelocity = r.surfaceVelocity;
            lastInterpolatedSurfaceVelocitySource = r.surfaceVelocitySource;
            lastInterpolatedStockSurfaceSpeed = r.stockSurfaceSpeed;
            lastInterpolatedStockSpeedChord = r.surfaceVelocity;
            lastInterpolatedBodyName = r.bodyName;
            lastInterpolatedAltitude = r.altitude;
        }

        /// <summary>Clears both velocities (recorded and surface) to an unknown zero.</summary>
        public void ClearInterpolatedVelocities()
        {
            lastInterpolatedVelocity = Vector3.zero;
            lastInterpolatedSurfaceVelocity = Vector3.zero;
            lastInterpolatedSurfaceVelocitySource = GhostSurfaceVelocitySource.None;
            lastInterpolatedStockSurfaceSpeed = float.NaN;
            lastInterpolatedStockSpeedChord = Vector3.zero;
        }
    }

    /// <summary>
    /// Where a ghost's surface velocity came from. None means no ground speed is known
    /// (single sample, too long a gap, a body change inside the bracket, or a RELATIVE
    /// section without body-fixed frames); readers treat it as "do not invent motion".
    /// </summary>
    internal enum GhostSurfaceVelocitySource : byte
    {
        None = 0,
        Positions = 1,
        SurfaceHold = 2,
        Orbit = 3,
    }

    internal struct InterpolationResult
    {
        public Vector3 velocity;
        public string bodyName;
        public double altitude;
        // See GhostPlaybackState.lastInterpolatedSurfaceVelocity.
        public Vector3 surfaceVelocity;
        public GhostSurfaceVelocitySource surfaceVelocitySource;
        // The surface speed stock's vessel.speed would read here (GhostSurfaceVelocity.TryRecordedSurfaceSpeed
        // at StockSpeedFraction), NaN when none was derived. Only meaningful with surfaceVelocitySource Positions.
        public float stockSurfaceSpeed;

        public static readonly InterpolationResult Zero = new InterpolationResult
        {
            velocity = Vector3.zero,
            bodyName = null,
            altitude = 0,
            stockSurfaceSpeed = float.NaN,
        };

        public InterpolationResult(Vector3 vel, string body, double alt)
        {
            velocity = vel;
            bodyName = body;
            altitude = alt;
            surfaceVelocity = Vector3.zero;
            surfaceVelocitySource = GhostSurfaceVelocitySource.None;
            stockSurfaceSpeed = float.NaN;
        }

        /// <summary>
        /// Copy with the surface velocity set; None forces a zero vector. Any stock speed is
        /// dropped: it belongs to the chord it was derived with.
        /// </summary>
        public InterpolationResult WithSurfaceVelocity(
            Vector3 surface, GhostSurfaceVelocitySource source)
        {
            InterpolationResult copy = this;
            copy.surfaceVelocitySource = source;
            copy.surfaceVelocity = source == GhostSurfaceVelocitySource.None
                ? Vector3.zero
                : surface;
            copy.stockSurfaceSpeed = float.NaN;
            return copy;
        }

        /// <summary>Copy carrying the stock-read surface speed of its current chord.</summary>
        public InterpolationResult WithStockSurfaceSpeed(float speed)
        {
            InterpolationResult copy = this;
            copy.stockSurfaceSpeed = speed;
            return copy;
        }
    }

    /// <summary>
    /// Per-ghost memo of the last resolved wheel ground-contact answer, so the ground-contact gate
    /// costs one pair of double compares on a steady-state frame instead of an O(sections) scan.
    /// Owned by <see cref="GhostPlaybackState.wheelGroundContact"/>; resolved and updated only by
    /// <see cref="GhostPlaybackLogic.ResolveWheelGroundContact"/>.
    ///
    /// The window is the resolved <see cref="TrackSection"/>'s own [startUT, endUT) span, so it
    /// invalidates itself at every section change (and at a loop restart, where the UT jumps
    /// backwards out of the window). Half-open on purpose: <c>FindTrackSectionForUT</c> treats the
    /// LAST section's end as inclusive, so a probe at exactly that endUT re-resolves rather than
    /// reading a cached answer — a miss, never a wrong answer.
    /// </summary>
    internal struct WheelGroundContactMemo
    {
        public bool hasValue;
        public double startUT;
        public double endUT;
        public bool onGround;
    }
}
