using UnityEngine;

namespace Parsek
{
    internal enum GhostPlaybackSkipReason : byte
    {
        None = 0,
        NoRenderableData = 1,
        PlaybackDisabled = 2,
        ExternalVesselSuppressed = 3,
        BeforeActivation = 4,
        AnchorMissing = 5,
        LoopSyncFailed = 6,
        ParentLoopPaused = 7,
        WarpHidden = 8,
        VisualLoadFailed = 9,
        SessionSuppressed = 10,
        SupersededByRelation = 11,
        RewindRetired = 12,
        // #688 follow-up: chain-segment dead-on-arrival suppression. The
        // first-spawn branch detected past-effective-end + not-held at
        // spawn time and skipped the build entirely so a chain successor
        // whose section is already past its effective end at spawn doesn't
        // briefly flash at recording-start coords before stale-past-end
        // cleanup destroys it ~6 frames later. The fall-through past-end
        // handler still fires the PlaybackCompleted event for consumers
        // that expect it.
        SpawnSuppressedDeadOnArrival = 13,
        AnchorRotationUnreliable = 14,
        AnchorReFlyUnstable = 15,
        // Watch chain-seam handoff: when a chain HEAD slot would otherwise
        // render and a chain continuation slot is already rendering, suppress
        // the head this frame to avoid two coexisting ghosts for the same
        // physical vessel across the section overlap window. Pairs with
        // ChainBridgeHeld below for the gap-direction case.
        ChainShadowed = 16,
        // Watch chain-seam handoff: when a chain HEAD slot is past its
        // sectionUT end but the chain continuation has not yet activated
        // (sectionUT gap), hold the head ghost briefly instead of destroying
        // it via the stale-past-end cleanup. Bounded by a real-time bridge
        // window so a continuation that never spawns still tears down.
        ChainBridgeHeld = 17,
        // Chain-loop unit follower: this index is a unit member but the shared
        // span clock currently selects a DIFFERENT member (or sits in an
        // inter-member gap, or the span clock could not resolve this frame), so
        // this member's ghost is hidden. Exactly one unit member renders at a
        // time; the others count this skip. See UpdateUnitMemberPlayback.
        MissionLoopUnitInactive = 18,
        // BUG-B: a committed recording the player only ever progressed past in normal
        // forward time (never rewound to replay it). It is historical — no ghost, no
        // map icon, no terminal-vessel spawn — until a rewind puts its window back in
        // the player's forward path. Looping / mission-unit replays (explicit live
        // opt-in) and the active re-fly session are exempt and never carry this reason.
        // Host-decided in ComputePlaybackFlags via PlaybackScopeTracker.
        HistoricalNotReplayed = 19,
        // The host leaves this entry out for a reason of its own that says nothing about the
        // flight (for example its data is not open yet). A live ghost in the slot is destroyed and
        // nothing else happens. PlaybackDisabled is not a substitute: it means "the player hid this
        // ghost" and still reports the hidden past-end completion. The committed-recording host
        // (ParsekFlightPlaybackHost) never sets this.
        HostFiltered = 20,
    }

    internal static class GhostPlaybackSkipReasonExtensions
    {
        internal static string ToLogToken(this GhostPlaybackSkipReason reason)
        {
            switch (reason)
            {
                case GhostPlaybackSkipReason.None:
                    return "none";
                case GhostPlaybackSkipReason.NoRenderableData:
                    return "no-renderable-data";
                case GhostPlaybackSkipReason.PlaybackDisabled:
                    return "playback-disabled";
                case GhostPlaybackSkipReason.ExternalVesselSuppressed:
                    return "external-vessel-suppressed";
                case GhostPlaybackSkipReason.BeforeActivation:
                    return "before-activation";
                case GhostPlaybackSkipReason.AnchorMissing:
                    return "anchor-missing";
                case GhostPlaybackSkipReason.LoopSyncFailed:
                    return "loop-sync-failed";
                case GhostPlaybackSkipReason.ParentLoopPaused:
                    return "parent-loop-paused";
                case GhostPlaybackSkipReason.WarpHidden:
                    return "warp-hidden";
                case GhostPlaybackSkipReason.VisualLoadFailed:
                    return "visual-load-failed";
                case GhostPlaybackSkipReason.SessionSuppressed:
                    return "session-suppressed";
                case GhostPlaybackSkipReason.SupersededByRelation:
                    return "superseded-by-relation";
                case GhostPlaybackSkipReason.RewindRetired:
                    return "rewind-retired";
                case GhostPlaybackSkipReason.SpawnSuppressedDeadOnArrival:
                    return "spawn-suppressed-dead-on-arrival";
                case GhostPlaybackSkipReason.AnchorRotationUnreliable:
                    return "anchor-rotation-unreliable";
                case GhostPlaybackSkipReason.AnchorReFlyUnstable:
                    return "anchor-refly-unstable";
                case GhostPlaybackSkipReason.ChainShadowed:
                    return "chain-shadowed";
                case GhostPlaybackSkipReason.ChainBridgeHeld:
                    return "chain-bridge-held";
                case GhostPlaybackSkipReason.MissionLoopUnitInactive:
                    return "mission-loop-unit-inactive";
                case GhostPlaybackSkipReason.HistoricalNotReplayed:
                    return "historical-not-replayed";
                case GhostPlaybackSkipReason.HostFiltered:
                    return "host-filtered";
                default:
                    return "unknown";
            }
        }
    }

    internal struct GhostPlaybackFrameCounters
    {
        public int spawned;
        public int destroyed;
        public int deferred;
        public int beforeActivation;
        public int anchorMissing;
        public int loopSyncFailed;
        public int parentLoopPaused;
        public int warpHidden;
        public int visualLoadFailed;
        public int noRenderableData;
        public int playbackDisabled;
        public int externalVesselSuppressed;
        public int sessionSuppressed;
        public int supersededByRelation;
        public int rewindRetired;
        public int spawnSuppressedDeadOnArrival;
        public int anchorRotationUnreliable;
        public int anchorReFlyUnstable;
        public int chainShadowed;
        public int chainBridgeHeld;
        public int missionLoopUnitInactive;
        public int hostFiltered;
        public int active;
    }

    /// <summary>
    /// Pre-computed policy decisions passed alongside each trajectory.
    /// The engine reads these flags instead of accessing Recording policy fields.
    /// Built by the host (ParsekFlight) before calling engine.UpdatePlayback().
    /// </summary>
    internal struct TrajectoryPlaybackFlags
    {
        /// <summary>Don't render this ghost (chain-suppressed, disabled, external vessel).</summary>
        public bool skipGhost;

        /// <summary>Compact reason for <see cref="skipGhost"/> and aggregate frame summaries.</summary>
        public GhostPlaybackSkipReason skipReason;

        /// <summary>Mid-chain segment — hold ghost at end position instead of destroying.</summary>
        public bool isMidChain;

        /// <summary>UT when the full chain sequence ends (for pastChainEnd check).</summary>
        public double chainEndUT;

        /// <summary>
        /// The row is a linked old tip (split rule v4, design-split-rule-v4.md 5.4): its end is a
        /// chain seam, so the past-end path plays no ending effects (explosion, Destroyed splash)
        /// from the terminal it keeps as commit-time evidence.
        /// </summary>
        public bool endIsLinkedOldTip;

        /// <summary>Pre-computed ShouldSpawnAtRecordingEnd result.</summary>
        public bool needsSpawn;

        /// <summary>The end spawn was ready and only a ghost chain refused it: a later flight docks with or
        /// flies the vessel (<see cref="GhostPlaybackLogic.ShouldSuppressSpawnForChain"/>).</summary>
        public bool endSpawnLeftToGhostChain;

        /// <summary>This recording belongs to the currently active recording chain.</summary>
        public bool isActiveChainMember;

        /// <summary>The chain this belongs to has a branch-0 looping segment.</summary>
        public bool isChainLooping;

        /// <summary>Recording identity key (for event payloads and logging).</summary>
        public string recordingId;

        /// <summary>Vessel persistent ID (for event payloads and logging).</summary>
        public uint vesselPersistentId;

        /// <summary>Host-approved row eligibility for render-only session-suppression carve-outs.</summary>
        public bool sessionSuppressedRenderCarveOutEligible;

        /// <summary>
        /// True iff this recording is in the session-suppressed subtree of the active re-fly
        /// session. Populated by the host before each frame so the engine doesn't query
        /// <c>SessionSuppressionState</c> directly. False when no re-fly is in progress.
        /// </summary>
        public bool sessionSuppressed;

        /// <summary>Transient Re-Fly settle/FloatingOrigin stability hold; hide-only gate.</summary>
        public bool anchorReFlyUnstable;

        /// <summary>
        /// True when this recording is the immediate chain successor (same ChainId, ChainBranch=0,
        /// ChainIndex = predecessor.ChainIndex + 1) of a recording whose ghost is currently in
        /// <c>ghostStates</c> and at or past its own EndUT this frame. Signals that the first-spawn
        /// StandardEnter on this trajectory replaces a chain peer that just delivered its terminal
        /// pose. The engine uses this to (a) force immediate build of the successor so the camera
        /// transfer can succeed on its first attempt rather than defer-retry across the build
        /// window, and (b) skip the activation-settle fall-through clause whose race (fresh
        /// first-appearance pose pop) cannot happen at a chain seam where the predecessor's last
        /// pose is by construction continuous with the successor's first pose.
        /// </summary>
        public bool isChainSeamSuccessor;

        /// <summary>
        /// True when this recording is an EVA kerbal whose parent recording ended on his dismount
        /// from a seat (the parent's ghost keeps him drawn in the seat until its end), his first
        /// sample follows that end, and this frame is just past that sample with no ghost of his
        /// yet. The first StandardEnter spawn then builds at once and skips the activation settle,
        /// as a chain seam does, so the kerbal moves from the seat to his EVA ghost with no blank
        /// frames.
        /// </summary>
        public bool isSeatDismountSuccessor;

        /// <summary>
        /// The rows this recording's vessel goes on in within a moment of its end (<see cref="SeamCarry"/>), null
        /// for none: its ghost is drawn on until theirs are.
        /// </summary>
        public int[] seamSuccessors;

        /// <summary>When the last of <see cref="seamSuccessors"/>, or after a short pause the next piece of the
        /// chain, has its first sample; 0 for none.</summary>
        public double seamUntilUT;

        /// <summary>The successors' ghosts take some frames to build, and the old one waits for them.</summary>
        public bool seamWaitsForBuild;
    }

    /// <summary>
    /// Minimal per-frame data the engine needs from the host.
    /// Does not include any policy state — only physical context.
    /// </summary>
    internal struct FrameContext
    {
        /// <summary>Current universal time.</summary>
        public double currentUT;

        /// <summary>Current time warp rate (1.0 = normal).</summary>
        public float warpRate;

        /// <summary>Current time warp rate index (0 = no warp).</summary>
        public int warpRateIndex;

        /// <summary>Active vessel world position (for bubble-distance checks).</summary>
        public Vector3d activeVesselPos;

        /// <summary>Index of the watched ghost. -1 if none.</summary>
        public int protectedIndex;

        /// <summary>Exact loop cycle currently being watched. -1 for non-looped primary or bridge state, -2 during explosion hold.</summary>
        public long protectedLoopCycleIndex;

        /// <summary>Number of ghosts managed outside the engine (chain ghosts etc.) for soft cap accounting.</summary>
        public int externalGhostCount;

        /// <summary>True when the map view is active — ghosts should remain positioned
        /// so map markers can draw at the correct location even during high warp.</summary>
        public bool mapViewEnabled;

        /// <summary>Auto loop interval from settings (engine doesn't read ParsekSettings).</summary>
        public double autoLoopIntervalSeconds;

        /// <summary>
        /// Active re-fly session marker snapshotted once per frame by the host, or null when
        /// no re-fly is in progress. Lets the engine consume the marker without reaching into
        /// <c>SessionSuppressionState</c>; writers of the marker (scenario lifecycle, merge /
        /// rewind / revert orchestration, reconciliation apply) all run outside the engine's
        /// per-frame loop, so a single snapshot at frame start matches direct reads.
        /// </summary>
        public ReFlySessionMarker activeReFlyMarker;

        /// <summary>
        /// The host's committed-list version (<c>RecordingStore.StateVersion</c>) this frame. A
        /// recording whose playback threw stays paused until a fixed real time passed or this
        /// moved (<see cref="PlaybackEntryFailurePause"/>).
        /// </summary>
        public int committedStateVersion;
    }

    /// <summary>
    /// Base class for ghost lifecycle events fired by the engine.
    /// Policy subscribers receive these to make spawn/resource/camera decisions.
    /// </summary>
    internal class GhostLifecycleEvent
    {
        public int Index;
        public IPlaybackTrajectory Trajectory;
        public GhostPlaybackState State;
        public TrajectoryPlaybackFlags Flags;

        /// <summary>
        /// On a destroy: why a mission loop unit member's mesh went while its loop goes on
        /// (<see cref="LoopGhostHide.None"/> for every other destroy). The map presence keeps the
        /// member's map vessel across such a destroy (map icons step 10).
        /// </summary>
        public LoopGhostHide LoopHide;
    }

    /// <summary>
    /// Why a loop unit member's ghost mesh was destroyed while its loop goes on.
    /// </summary>
    internal enum LoopGhostHide
    {
        /// <summary>Not a loop hide: the ghost's life (or its loop) ended.</summary>
        None = 0,

        /// <summary>The member left its window this cycle (outside its window, after its landing,
        /// or handed to the unit's descent); it plays again next cycle.</summary>
        OutOfWindow = 1,

        /// <summary>The unit's cycle changed while the member was in its window: the mesh is
        /// rebuilt at once for a clean per-cycle visual.</summary>
        CycleRebuild = 2,
    }

    /// <summary>
    /// Fired when a ghost's trajectory reaches its end (or chain end).
    /// Policy layer uses this to decide: spawn real vessel, apply resources, manage camera.
    /// </summary>
    internal class PlaybackCompletedEvent : GhostLifecycleEvent
    {
        /// <summary>Whether a ghost GameObject was active when playback ended.</summary>
        public bool GhostWasActive;

        /// <summary>Whether the effective end UT was exceeded (may extend beyond this segment's own EndUT).</summary>
        public bool PastEffectiveEnd;

        /// <summary>The final trajectory point (for spawn positioning).</summary>
        public TrajectoryPoint LastPoint;

        /// <summary>The current UT when playback completed.</summary>
        public double CurrentUT;

        /// <summary>
        /// True for the spawn-only completion a looping recording fires when its first run
        /// ends (GhostPlaybackEngine.TryQueueLoopFirstRunSpawn). The loop ghost keeps cycling,
        /// so the policy spawns the vessel but does not treat the watched ghost as finished.
        /// </summary>
        public bool LoopFirstRun;
    }

    /// <summary>
    /// Fired when a looping ghost completes a cycle and restarts.
    /// </summary>
    internal class LoopRestartedEvent : GhostLifecycleEvent
    {
        public long PreviousCycleIndex;
        public long NewCycleIndex;
        public bool ExplosionFired;
        public Vector3 ExplosionPosition;
    }

    /// <summary>
    /// Fired once per (seam marker, unit cycle) when a looping mission's shared span clock enters a
    /// precomputed seam window (design-dock-event-graph.md 7.3): the moment a ghost grows because a
    /// partner mission's half joined it (R2), or ends because its line docked into a mission this
    /// one does not replay (R3).
    ///
    /// <para>The engine stays Recording-free: <see cref="Text"/> is FULLY FORMATTED at loop-unit
    /// build time and passed through opaquely. Clock-driven, not render-driven - it fires for a
    /// hidden-not-destroyed watched member too (edge case 17), and never during the inter-cycle
    /// tail or an unresolved span clock (edge case 19).</para>
    /// </summary>
    internal class SeamMarkerEvent : GhostLifecycleEvent
    {
        /// <summary>Which silent moment this explains (R2 / R3).</summary>
        public GhostPlaybackLogic.SeamMarkerKind Kind;

        /// <summary>What happened at the dock in plain words, for the log, built by <c>LoopSeamMarkerBuilder</c>.</summary>
        public string Text;

        /// <summary>The seam's recorded UT (the dock UT), for logs and correlation.</summary>
        public double SeamUT;

        /// <summary>The loop cycle this fired on; a marker fires once per cycle.</summary>
        public long UnitCycle;
    }

    /// <summary>
    /// Fired when an overlap ghost expires (negative-interval loop).
    /// </summary>
    internal class OverlapExpiredEvent : GhostLifecycleEvent
    {
        public long CycleIndex;
        public bool ExplosionFired;
        public Vector3 ExplosionPosition;
    }

    /// <summary>
    /// Type of camera action the engine requests from the host.
    /// The engine detects the visual state change; the host handles camera manipulation.
    /// </summary>
    internal enum CameraActionType
    {
        /// <summary>Hold camera at explosion position (create anchor GO).</summary>
        ExplosionHoldStart,

        /// <summary>Explosion hold complete — ready for retarget.</summary>
        ExplosionHoldEnd,

        /// <summary>New loop cycle ghost spawned — retarget camera to it.</summary>
        RetargetToNewGhost,

        /// <summary>Ghost gone with no successor — exit watch mode.</summary>
        ExitWatch,

        /// <summary>
        /// Chain-loop unit advanced to a new live member at a unit-internal segment boundary or the
        /// span wrap (edge 10). The camera, currently watching this unit, must transfer to the new
        /// live member (a DIFFERENT recording index carried in <see cref="CameraActionEvent.Index"/>).
        /// Distinct from <see cref="RetargetToNewGhost"/> (the explosion-bridge loop-cycle retarget,
        /// gated on watchedOverlapCycleIndex == -1 and consuming GhostPivot): a unit handoff targets
        /// a sibling member index, not a new cycle of the same index. Appended last so the existing
        /// ordinals (ExplosionHoldStart..ExitWatch) are unchanged.
        /// </summary>
        UnitHandoffRetarget,

        /// <summary>
        /// The watched copy of a self-overlapping mission ended with no explosion and no further row of
        /// its vessel: hold the camera there, then pick up the mission's running launch. The quiet twin
        /// of <see cref="ExplosionHoldStart"/>.
        /// </summary>
        EndHoldStart
    }

    /// <summary>
    /// Camera action event fired by the engine during loop/overlap cycle transitions.
    /// The engine provides the visual data; the host (ParsekFlight) manipulates FlightCamera.
    /// </summary>
    internal class CameraActionEvent
    {
        /// <summary>Recording index this action relates to.</summary>
        public int Index;

        /// <summary>Trajectory for logging and identification.</summary>
        public IPlaybackTrajectory Trajectory;

        /// <summary>Policy flags for identification.</summary>
        public TrajectoryPlaybackFlags Flags;

        /// <summary>What camera action is needed.</summary>
        public CameraActionType Action;

        /// <summary>Cycle index for RetargetToNewGhost.</summary>
        public long NewCycleIndex;

        /// <summary>UnitHandoffRetarget: the loop cycle the target copy must belong to, so a handoff in an
        /// overlapping mission never lands on another launch's copy. Null when the unit draws one copy.
        /// </summary>
        public long? RequiredCycleIndex;

        /// <summary>World position for ExplosionHoldStart anchor.</summary>
        public Vector3 AnchorPosition;

        /// <summary>EndHoldStart: <see cref="AnchorPosition"/> is not the copy's place (its anchor is gone,
        /// or it has no mesh), so the camera holds where it is.</summary>
        public bool AnchorUnresolved;

        /// <summary>Ghost camera pivot transform for RetargetToNewGhost.</summary>
        public Transform GhostPivot;

        /// <summary>UT until which to hold the camera (for ExplosionHoldStart).</summary>
        public double HoldUntilUT;
    }
}
