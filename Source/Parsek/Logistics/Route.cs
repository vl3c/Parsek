using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// A Supply Route — one origin, one or more stops, on a recurring
    /// dispatch schedule (design §4.7). Pure data; orchestration lives in
    /// <c>RouteStore</c> and later phases.
    /// </summary>
    /// <remarks>
    /// <para><b>Backing-mission model (design §0).</b> A v0 Supply Route is
    /// re-founded on the Missions subsystem: the route's visual is a looped
    /// Mission segment over <c>[launch .. undock]</c> of its source tree. The
    /// route holds the backing-mission DEFINITION (tree id + excluded interval
    /// keys + loop schedule) in the fields below; the Mission OBJECT itself is
    /// rebuilt on demand by <see cref="RouteBackingMission.BuildMission"/> and
    /// is NEVER inserted into <c>MissionStore</c> (the store would prune /
    /// normalize it by tree and surface it as a player mission). Guarantee:
    /// <see cref="BackingMissionTreeId"/> always equals the source tree id
    /// (<c>SourceRefs[].TreeId</c>) so the mutual-exclusion guard and the
    /// ghost-driving selector key on the same tree.</para>
    ///
    /// <para><b>(must-fix #3) Source-set contract.</b> The route's rendered
    /// member set is the backing-mission <c>[root.StartUT .. undockUT]</c> path
    /// (Mission-derived). On a multi-recording flight that path covers MORE than
    /// the single dock-child leaf, so the v0 contract widens
    /// <see cref="RecordingIds"/> / <see cref="SourceRefs"/> to cover EVERY
    /// <c>[root..undock]</c> member recording (one <see cref="RouteSourceRef"/>
    /// per member) and sets <see cref="TransitDuration"/> to the rendered span
    /// (<c>undockUT - root.StartUT</c>), not the leaf-only
    /// <c>source.EndUT - source.StartUT</c>. The leaf (dock-child) stays the
    /// delivery-binding carrier (its <c>RouteConnectionWindow</c> +
    /// <see cref="RecordedDockUT"/> / <see cref="DockMemberRecordingId"/>). This
    /// member-set capture is owned by Phase 5 <c>RouteBuilder</c>; Phase 1 pins
    /// the contract the codec + <c>RouteStore.RevalidateSources</c> must honor
    /// (revalidation tracks the whole rendered path, not just the leaf).</para>
    /// </remarks>
    internal sealed class Route
    {
        // --- Identity ---

        /// <summary>Unique route ID (GUID).</summary>
        public string Id;

        /// <summary>Ordered chain of source recording IDs that prove this route.</summary>
        public List<string> RecordingIds = new List<string>();

        /// <summary>Player-visible name (editable).</summary>
        public string Name;

        /// <summary>
        /// Immutable source proof/version refs captured at route creation;
        /// one entry per <see cref="RecordingIds"/> entry.
        /// </summary>
        public List<RouteSourceRef> SourceRefs = new List<RouteSourceRef>();

        // --- Endpoints ---

        /// <summary>Where the route starts each cycle.</summary>
        public RouteEndpoint Origin;

        /// <summary>Ordered stops along the route (v1: exactly one).</summary>
        public List<RouteStop> Stops = new List<RouteStop>();

        /// <summary>True = the cargo comes from the Space Center or another launch site, on any
        /// body (free, no origin vessel to debit).</summary>
        public bool IsKscOrigin;

        /// <summary>The launch site's name when <see cref="IsKscOrigin"/> is true and the site is
        /// not on the home world; null otherwise, and the origin then reads "KSC".</summary>
        public string OriginSiteName;

        /// <summary>
        /// True = the route's cargo was HARVESTED en route (M2, plan D7): the
        /// run started undocked and every delivered resource was covered by
        /// witnessed harvest windows, so there is no physical origin vessel
        /// and nothing to debit (19.2.2 item 3 "Harvested - Debit: none").
        /// <see cref="Origin"/> is a display-only endpoint built from the
        /// first harvest window's open location (pid 0); dispatch eligibility
        /// skips origin endpoint resolution and the origin-cargo gate, and
        /// the per-cycle <see cref="CostManifest"/> is EMPTY (the
        /// dispatch/debit route event pair still emits for row-shape
        /// stability, as a structural no-op). Mutually exclusive with
        /// <see cref="IsKscOrigin"/>. Sparse in the codec (omitted when
        /// false).
        /// </summary>
        public bool IsHarvestOrigin;

        /// <summary>
        /// The resources whose per-run harvest credit the plausibility bound
        /// lowered at creation (HARVEST-ROUTE-PLAUSIBILITY-CAP): on a harvest-origin
        /// route the delivery, on a docked-origin route the harvest that reduces
        /// the origin debit. Read only by the route's from/to hover. Null or empty
        /// when nothing was capped; sparse in the codec.
        /// </summary>
        public List<HarvestCapEntry> HarvestCaps;

        // --- Resource transfer ---

        /// <summary>Per-resource quantities used or delivered across the whole route.</summary>
        public Dictionary<string, double> CostManifest;

        /// <summary>Exact stored-part payloads used or delivered across the whole route.</summary>
        public List<InventoryPayloadItem> InventoryCostManifest;

        // --- Scheduling / timing ---

        /// <summary>Seconds of the RECORDED run (= total chain duration), docked time included.
        /// How long a run takes to play is <see cref="RunSeconds"/>.</summary>
        public double TransitDuration;

        /// <summary>
        /// Seconds one run takes to play when the route's loop leaves out docked time
        /// (docs/dev/plans/plan-route-instant-docks.md), or NaN when it plays the recorded run.
        /// Set only once the live loop unit has taken the cuts
        /// (<c>RouteStaySwitch</c>), and <c>RouteBackingMission.BuildMission</c> hands the cuts
        /// to the loop only while it is set, so the clock, the ghosts and this number change
        /// together. Sparse in the codec (key <c>runLength</c>).
        /// </summary>
        public double RunLengthSeconds = double.NaN;

        /// <summary>True when the route's loop leaves out docked time.</summary>
        internal bool HasCutRun => !double.IsNaN(RunLengthSeconds);

        /// <summary>Seconds one run takes to play: what every reader of the run's length uses.</summary>
        internal double RunSeconds => HasCutRun ? RunLengthSeconds : TransitDuration;

        /// <summary>Seconds between cycle starts.</summary>
        public double DispatchInterval;

        /// <summary>
        /// Player-facing dispatch cadence multiplier (Phase 6). Integer
        /// <c>&gt;= 1</c>; default 1 = the MINIMUM loop time = the floor (the
        /// route dispatches as often as the run allows; it cannot go faster). The
        /// player raises <c>N</c> to launch LESS often. For a v0 SAME-BODY route
        /// the run's natural period IS the run (<see cref="RunSeconds"/>), so
        /// <see cref="DispatchInterval"/> is DERIVED as
        /// <c>CadenceMultiplier * RunSeconds</c> (set in <c>RouteBuilder</c> at
        /// creation and recomputed by the cadence UI when <c>N</c> changes). The loop
        /// clock still reads <see cref="DispatchInterval"/> directly (Phase 4
        /// unchanged); <see cref="CadenceMultiplier"/> is only the UI/derivation
        /// handle. Always clamp <c>&gt;= 1</c> on every write (UI, builder, codec).
        /// M5 inter-body: <c>N</c> applies as a RESIDUAL modulo on the window
        /// index (<c>RouteLoopClock.ResolveResidualCadence</c>) - OFF for a
        /// flat route (N lives in the interval, this v0 contract), 1 for a
        /// zero-drift scheduled route (N is consumed Missions-side by the
        /// schedule's minSpacing throttle), N for a re-aim synodic route
        /// (deliver every Nth rendered window, anchored at
        /// <see cref="WindowAnchorCycleIndex"/>).
        /// </summary>
        public int CadenceMultiplier = 1;

        /// <summary>
        /// How important the route is at a depot it shares (design 6.5 rule 9). The LOWER number is
        /// the more important one and goes first when two runs are due at one instant
        /// (<see cref="RouteOrchestrator.CompareRoutesForTick"/>); the window shows it with the sign
        /// turned (<see cref="RoutePriority.Shown"/>), because saves of 1.0 count this way. Default 0,
        /// the window goes to <see cref="MaxPriority"/> either way, and a save keeps what it has beyond that.
        /// Sparse in the codec. A build before 1.0.7 reads a negative number as 0.
        /// </summary>
        public int DispatchPriority;

        /// <summary>Original flight start UT; anchors inter-body synodic phase.</summary>
        public double DispatchWindowEpochUT;

        /// <summary>
        /// INFORMATIONAL ONLY. No production path writes it non-zero (<c>RouteBuilder</c>
        /// hard-codes 0.0), so it says nothing about whether a route is same-body or inter-body.
        /// The journey's cadence is the LOOP's business (<c>RouteLoopClock.DeriveWindowBasis</c>,
        /// derived per tick and never persisted). Nothing in the logistics runtime reads this field.
        ///
        /// <para>KEPT, NOT DELETED, and the codec still writes/reads it unconditionally
        /// (<c>RouteCodec</c>): every committed save and fixture carries a
        /// <c>dispatchWindowPeriod = 0</c> line, so dropping it would change the ROUTE node bytes
        /// for nothing. There is NO schema bump here - the node shape is unchanged and existing
        /// ROUTE nodes round-trip byte-identically. The value is still reported into the M-A7
        /// manifest's route record so a reading run can see what a save carries.</para>
        /// </summary>
        public double DispatchWindowPeriod;

        /// <summary>UT of next scheduled dispatch.</summary>
        public double NextDispatchUT;

        /// <summary>UT when the in-transit cycle began; null when idle.</summary>
        public double? CurrentCycleStartUT;

        /// <summary>Retry backoff for resource / capacity waits; null when not waiting.</summary>
        public double? NextEligibilityCheckUT;

        /// <summary>0-based active source-recording index; -1 when not in transit.</summary>
        public int CurrentSegmentIndex = -1;

        // --- Per-stop pending delivery (computed at each stop boundary during transit) ---

        /// <summary>UT when next route boundary is due; null when not in transit.</summary>
        public double? PendingDeliveryUT;

        /// <summary>Stop due at <see cref="PendingDeliveryUT"/>, or -1 when current boundary has no stop.</summary>
        public int PendingStopIndex = -1;

        /// <summary>The runs of a route with several stops that are between their first and their last, oldest
        /// first; null when none is. Sparse in the codec (one <c>OPEN_RUN</c> node each; additive).</summary>
        internal List<OpenRouteRun> OpenRuns;

        /// <summary>The ids of runs that were under way when the loop was started over, oldest first; null when none.
        /// The next runs take them, and so bring what those had still to bring. Sparse in the codec
        /// (<c>droppedRun</c>; additive).</summary>
        internal List<string> DroppedRunIds;

        /// <summary>The id of the run whose window is being flown; null between windows. Never saved.</summary>
        internal string FlyingRunId;

        /// <summary>What the run that is being checked and sent burns to circle
        /// (<see cref="RouteCirclingFuel"/>), units per resource; null when it does not. Set from the
        /// run's gate, which takes out what the origin has no tank for, to its dispatch. Never saved.</summary>
        internal Dictionary<string, double> PendingCirclingFuel;

        /// <summary>The room at the stops that ships already on the way will fill, while a launch of this
        /// route is checked (<c>RouteOrchestrator.CheckLaunch</c>); null at every other time. Never saved.</summary>
        internal RouteRoomClaims PendingRoomClaims;

        /// <summary>True while a launch of this route is checked: the start station is asked for its cargo,
        /// the pickup sources on the way are not, for they may fill up before the ship is there. Never
        /// saved.</summary>
        internal bool JudgesLaunch;

        // --- Linking ---

        /// <summary>Paired route for round-trip; null if standalone.</summary>
        public string LinkedRouteId;

        /// <summary>
        /// Round-trip linking alternation cursor (M4c Phase C1, plan D12 / OQ8):
        /// the partner route's <see cref="CompletedCycles"/> value at the moment
        /// THIS route last consumed a partner cycle (i.e. last dispatched under the
        /// chain constraint). The partner gate
        /// (<see cref="RouteDispatchEvaluator.PartnerConstraintSatisfied"/>) holds
        /// this route <see cref="RouteDispatchEvaluator.EligibilityFailureKind.WaitingForPartner"/>
        /// while <c>partner.CompletedCycles &lt;= LastConsumedPartnerCycle</c>, i.e.
        /// until the partner completes a NEW cycle; on a dispatch the orchestrator
        /// advances it to the partner's current <see cref="CompletedCycles"/>, so
        /// the route holds again until the partner completes ANOTHER cycle (strict
        /// A-&gt;B-&gt;A alternation).
        ///
        /// <para><b>Default 0</b> (NOT -1): a fresh mutual chain has both routes at
        /// 0 with the partner at 0 completions, so both compute <c>0 &lt;= 0</c> =
        /// held - the deadlock the seed rule breaks. -1 would let both dispatch on
        /// cycle 0 (<c>0 &lt;= -1</c> = false), breaking alternation. Only routes
        /// with a non-null <see cref="LinkedRouteId"/> ever advance it; an unlinked
        /// route keeps the 0 default forever.</para>
        ///
        /// <para>Sparse in the codec: omitted at the 0 default (mirrors the
        /// <see cref="DispatchPriority"/> / <c>lastObservedLoopCycleIndex</c> sparse
        /// convention), so an unlinked / pre-M4c route writes NOTHING new and
        /// round-trips byte-identically.</para>
        /// </summary>
        public int LastConsumedPartnerCycle;

        // --- Status ---

        /// <summary>
        /// UT at which the route was committed to the store (route-timeline events);
        /// -1 when unknown (constructed off-Unity, e.g. unit tests, or a route saved
        /// before the field existed). Stamped once by <c>RouteStore.AddRoute</c> when
        /// still unset; never rewritten afterward. This is the route's creation point
        /// on the timeline: a rewind below it reverts the route away with the save
        /// snapshot, and the planned rewind-visibility extension keys dormant
        /// re-materialization on it. Sparse in the codec (omitted when &lt; 0).
        /// </summary>
        public double CreatedUT = -1.0;

        /// <summary>
        /// Dormant routes only: true when a Re-Fly or a plain rewind put this route to sleep while it
        /// was running, so it switches itself on when the clock reaches <see cref="CreatedUT"/> again
        /// (owner rulings 2026-12-27 and 2026-12-29). False comes back Paused. Set by
        /// <c>RouteRewindClassifier.ReconcileStoreAtRewind</c>, cleared when the route comes
        /// back; sparse in the codec.
        /// </summary>
        public bool RunsWhenBack;

        /// <summary>Lifecycle state. Always mutate through <see cref="TransitionTo"/>.</summary>
        public RouteStatus Status = RouteStatus.Active;

        /// <summary>
        /// The status the route held immediately BEFORE
        /// <see cref="RouteStore.RevalidateSources"/> flipped it to
        /// <see cref="RouteStatus.MissingSourceRecording"/>. Captured on the
        /// into-missing edge so a deliberate <see cref="RouteStatus.Paused"/> (or
        /// any other non-source status) is restored faithfully when the missing
        /// sources flicker back into ERS, instead of silently un-pausing to
        /// <see cref="RouteStatus.Active"/>. Cleared (back to the
        /// <see cref="RouteStatus.Active"/> sentinel default) on recovery. Sparse
        /// in the codec: only written when it is NOT the default
        /// <see cref="RouteStatus.Active"/>, so it never bloats a healthy save.
        /// </summary>
        public RouteStatus PreMissingStatus = RouteStatus.Active;

        /// <summary>Pause requested while InTransit; transition to Paused after completion.</summary>
        public bool PauseAfterCurrentCycle;

        /// <summary>
        /// True while a player "Send Once" one-shot is armed and its cycle has not
        /// yet completed (route-timeline events). Distinguishes the Send Once arm
        /// from an ordinary pause-after-cycle request (both set
        /// <see cref="PauseAfterCurrentCycle"/>): the Logistics window shows the
        /// "Sending one cycle" state from this, and the dispatched route event is
        /// stamped <c>RouteSendOnce</c> from it so the one-shot run is identifiable
        /// in the timeline. Set by <c>RouteOrchestrator.TrySendOneCycleNow</c>;
        /// cleared by the armed-pause completion, a player Pause, and a player
        /// Activate. Sparse in the codec (omitted when false).
        /// </summary>
        public bool SendOnceArmed;

        /// <summary>Total successful cycle completions.</summary>
        public int CompletedCycles;

        /// <summary>
        /// Count of loop-route cycles that crossed but were blocked by eligibility
        /// (destination full, origin empty, endpoint lost, etc.). The
        /// loop-clock path (Phase 4) increments this on a blocked cycle: the ghost
        /// still flies (the world looks busy) but nothing is debited or delivered,
        /// and the crossing index is snapped forward. The increment is load-bearing
        /// for cycleId uniqueness — the per-delivery cycleId is
        /// <c>cycle-{CompletedCycles + SkippedCycles}</c>, so bumping SkippedCycles
        /// on a blocked cycle advances the next cycleId and keeps the
        /// dispatch/deliver pairing unique (no double-charge after a skip).
        /// </summary>
        public int SkippedCycles;

        // --- Last hold reason (M6 hold reasons) ---

        /// <summary>
        /// Eligibility-failure kind of the most recent hold (a blocked loop
        /// crossing, a legacy wait/endpoint-lost transition, or an
        /// endpoint-lost-at-delivery); <see
        /// cref="RouteDispatchEvaluator.EligibilityFailureKind.None"/> when no
        /// hold is recorded. Written via <see cref="RecordHold"/>, reset via
        /// <see cref="ClearHold"/> (eligible crossing, legacy dispatch, player
        /// Activate). Persisted sparsely by <see cref="RouteCodec"/> (omitted
        /// at the None default; serialized by NAME so an unknown future value
        /// loads back as None).
        /// </summary>
        public RouteDispatchEvaluator.EligibilityFailureKind LastHoldKind =
            RouteDispatchEvaluator.EligibilityFailureKind.None;

        /// <summary>
        /// Raw evaluator reason token of the most recent hold, VERBATIM (e.g. a
        /// bare resource name, <c>stop-0-no-live-vessels</c>,
        /// or a legacy-prefixed <c>origin-lacks-X</c>); null when no hold is
        /// recorded. Player-language mapping happens in the UI formatter
        /// (<c>LogisticsHoldPresentation</c>), never here. Sparse in the codec
        /// (omitted when null/empty).
        /// </summary>
        public string LastHoldDetail;

        /// <summary>
        /// Measured shortfall of the most recent hold (an origin-cargo short's
        /// missing amount, in the resource's own units); 0 when none was measured.
        /// Sparse in the codec (omitted when not &gt; 0).
        /// </summary>
        public double LastHoldShortfall;

        /// <summary>
        /// UT at which the most recent hold was recorded; -1 when no hold is
        /// recorded. Drives the display-side "checked {age} ago" suffix so a
        /// reason held across a long warp reads as historical fact, not a live
        /// claim. Sparse in the codec (omitted when &lt; 0).
        /// </summary>
        public double LastHoldUT = -1.0;

        /// <summary>
        /// Plain-ASCII summary of the most recent PARTIAL delivery
        /// (actual-vs-requested per short item, built by
        /// <c>RouteOrchestrator.BuildPartialDeliverySummary</c>); null when the
        /// most recent delivery was full or none has happened. A run fills a
        /// stop until it is full, so the Logistics window shows what did not
        /// fit (the origin paid only for what the stop took). CLEARED by the
        /// next FULL delivery so a stale report never outlives the condition. Sparse
        /// in the codec (omitted when null/empty).
        /// </summary>
        public string LastPartialDeliverySummary;

        /// <summary>
        /// UT of the most recent partial delivery; -1 when
        /// <see cref="LastPartialDeliverySummary"/> is unset. Drives the
        /// display-side "{age} ago" suffix. Sparse in the codec (omitted when
        /// &lt; 0).
        /// </summary>
        public double LastPartialDeliveryUT = -1.0;

        /// <summary>
        /// Cycle id the partial report belongs to; null when unset. A
        /// multi-stop cycle delivers several windows under ONE cycle id, so
        /// the orchestrator APPENDS same-cycle partials into one report and a
        /// full window only clears a report from an EARLIER cycle - without
        /// this key, window B's full delivery would erase window A's recorded
        /// loss inside the same cycle. Sparse in the codec (omitted when
        /// null/empty).
        /// </summary>
        public string LastPartialDeliveryCycleId;

        // --- Backing-mission definition (design §0; Phase 1) ---

        /// <summary>
        /// Tree id of the source recording tree this route loops over. The route
        /// renders as a Mission segment over this tree's <c>[launch .. undock]</c>
        /// path. Guaranteed to equal <c>SourceRefs[].TreeId</c>. Null/empty until
        /// the route is founded on a backing mission (Phase 5 capture); a null
        /// value makes <see cref="IsLoopRoute"/> false.
        /// </summary>
        public string BackingMissionTreeId;

        /// <summary>
        /// Composition-interval keys (<c>MissionCompositionNode.HeadLegId</c>
        /// values) EXCLUDED from the backing mission so its render window
        /// end-trims to <c>[launch .. undock]</c> (drops the post-undock
        /// survivor / payload tail). Copied verbatim into
        /// <c>Mission.ExcludedIntervalKeys</c> by
        /// <see cref="RouteBackingMission.BuildMission"/>. Empty set = whole
        /// segment renders (honest fallback). Derived once at creation by
        /// <see cref="RouteBackingMission.ComputeExcludedIntervalKeys"/>.
        /// </summary>
        public HashSet<string> ExcludedIntervalKeys = new HashSet<string>();

        /// <summary>
        /// Runtime-only cache (M-MIS-9; NOT serialized, <see cref="RouteCodec"/>
        /// untouched) of composition-interval keys auto-excluded by
        /// <see cref="RouteBackingMission.BuildMission"/> against post-creation
        /// branches (re-fly fork or switch-fly continuation landing on the
        /// backing tree outside the member path). Two prongs (see
        /// <see cref="RouteBackingMission.ComputeAutoExcludedNewIntervalKeys"/>):
        /// keys whose BASE recording id was not known at creation, plus a
        /// UT-based end-trim re-derived against the CURRENT tree from the
        /// persisted <see cref="RecordedDockUT"/> (immune to positional
        /// <c>/segN</c> key renumbering). Unioned into the synthesized backing
        /// mission's <c>Mission.ExcludedIntervalKeys</c> so the rendered loop and
        /// the delivery span stay frozen to the creation-time member set.
        /// Re-derived from persisted route data (<see cref="SourceRefs"/> +
        /// <see cref="ExcludedIntervalKeys"/> + <see cref="RecordedDockUT"/>) on
        /// the first BuildMission after load. Null until the first derivation.
        /// </summary>
        public HashSet<string> AutoExcludedNewIntervalKeys;

        /// <summary>
        /// Runtime-only cache (M-MIS-9; NOT serialized): topology signature of
        /// the backing tree at the last <see cref="AutoExcludedNewIntervalKeys"/>
        /// derivation: the BranchPoints/Recordings counts (mirroring the
        /// per-tree fold in <c>MissionLoopUnitBuilder.BuildSignature</c>) plus
        /// rolling ordinal hashes of the recording ids and branch-point ids, so
        /// a count-neutral mutation (e.g. a paired discard + re-fly batched into
        /// one observation) still re-derives.
        /// <see cref="RouteBackingMission.BuildMission"/> re-derives only when
        /// this signature changes, so the per-frame BuildMission stays cheap and
        /// an unchanged tree never re-runs the composition walk. Null until the
        /// first derivation.
        /// </summary>
        public string AutoExcludeTopologySignature;

        /// <summary>
        /// Runtime-only cache (NOT serialized) of the middle-stop render trim
        /// (<see cref="RouteBackingMission.ComputeIntermediateStopRender"/>): the interval
        /// keys of each middle stop's station leg after the transporter undocks, and the
        /// station part persistentIds the docked stretch hides, so a multi-stop route's
        /// ghost draws only the transporter (a trimmed start's dropped stops included).
        /// Re-derived when
        /// <see cref="IntermediateStopRenderSignature"/> changes. Null until the first
        /// derivation.
        /// </summary>
        public RouteIntermediateStopRender IntermediateStopRenderCache;

        /// <summary>Runtime-only cache key of <see cref="IntermediateStopRenderCache"/>: the
        /// backing tree's topology signature plus the stops' recorded dock UTs, the loop's
        /// start and end and the depot it starts at.</summary>
        public string IntermediateStopRenderSignature;

        /// <summary>
        /// Runtime-only cache (NOT serialized) of the docked time this route's loop can leave
        /// out (<see cref="RouteStayCuts.Plan"/> over the stored route), derived by
        /// <c>RouteBackingMission.BuildMission</c> and re-derived when
        /// <see cref="StayCutPlanSignature"/> changes. Null until the first derivation, and while
        /// the tree or its body cannot be read.
        /// </summary>
        internal RouteStayCutPlan StayCutPlan;

        /// <summary>Runtime-only cache key of <see cref="StayCutPlan"/>.</summary>
        internal string StayCutPlanSignature;

        /// <summary>Runtime-only: the body that did not resolve when the plan was last read under
        /// <see cref="StayCutPlanSignature"/>; null when none was missing.</summary>
        internal string StayCutPlanMissingBody;

        /// <summary>Runtime-only: <see cref="StayCutPlan"/>'s cuts as the loop builder takes them,
        /// derived with it; null when there is none. The backing mission is built every rendered
        /// frame, so they are kept.</summary>
        internal IReadOnlyList<GhostPlaybackLogic.LoopCut> StayLoopCuts;

        /// <summary>
        /// Runtime-only state of the switch to the cut run (NOT serialized,
        /// <c>RouteStaySwitch</c>); null until the switch first looks at the route.
        /// </summary>
        internal RouteStaySwitchState StaySwitch;

        /// <summary>
        /// Runtime-only cache (M-MIS-11 item 1; NOT serialized, <see cref="RouteCodec"/>
        /// untouched) of the route's built backing-mission loop unit, written by
        /// <c>RouteOrchestrator.ResolveLoopUnit</c>. Null means either "cache not
        /// primed yet" (<see cref="LoopUnitBuilderSignature"/> null) or "the
        /// builder yielded no unit for the current inputs" (signature non-null) -
        /// both re-resolve exactly like the pre-cache code would. Invalidated by
        /// the two signatures below and by <see cref="LoopUnitStationReadingsEpoch"/>.
        /// A Cold load rebuilds the routes (null cache); an in-session load keeps
        /// the route and this cache, and the readings epoch then forces the one
        /// rebuild that reads the station again.
        /// </summary>
        public GhostPlaybackLogic.LoopUnit? CachedLoopUnit;

        /// <summary>
        /// Runtime-only cache key (M-MIS-11 item 1; NOT serialized): the
        /// <c>MissionLoopUnitBuilder.BuildSignature</c> of the synthesized
        /// one-element backing-mission list at the last
        /// <see cref="CachedLoopUnit"/> build. Covers every builder input the
        /// render seams' own signature caching covers: the mission fields
        /// (dispatch interval, loop anchor, excluded interval keys INCLUDING the
        /// M-MIS-9 auto-excluded set), the backing tree's branch/recording
        /// counts, the committed-list identity (count + rolling id hash), the
        /// auto-loop-interval setting, the transited-body geometry + station
        /// anchor digests, and the rotation-mode setting. Null until the first
        /// build.
        /// </summary>
        public string LoopUnitBuilderSignature;

        /// <summary>
        /// Runtime-only cache key (M-MIS-11 item 1; NOT serialized): the backing
        /// tree's topology signature (the M-MIS-9
        /// <c>RouteBackingMission.ComputeTopologySignature</c> pattern - counts
        /// PLUS rolling ordinal hashes of recording ids and branch-point ids) at
        /// the last <see cref="CachedLoopUnit"/> build. Paired with
        /// <see cref="LoopUnitBuilderSignature"/> because the builder signature
        /// folds only the tree's COUNTS: a count-neutral tree mutation (paired
        /// discard + re-fly observed in one batch) moves this hash and forces the
        /// rebuild the counts alone would miss. Null until the first build.
        /// </summary>
        public string LoopUnitTopologySignature;

        /// <summary>
        /// Runtime-only cache key (NOT serialized): <c>StationLoopCancel.ReadingsEpoch</c>
        /// at the last <see cref="CachedLoopUnit"/> build. The build reads the station of a
        /// looped station dock and leaves that reading for the route's station gate
        /// (<c>RouteStationOrbitGate</c>); every load clears the readings and bumps the epoch,
        /// so the next resolve rebuilds and the gate has its reading before the tick checks a
        /// crossing (fable review E4).
        /// </summary>
        public int LoopUnitStationReadingsEpoch;

        /// <summary>
        /// Runtime-only (NOT serialized): what <see cref="CachedLoopUnit"/> was built from apart from where the
        /// bodies and stations are, when every station of the route was in place; null when one was not. While
        /// one is off its orbit and this still holds, the route keeps that unit's clock.
        /// </summary>
        internal string LoopUnitInputsInPlace;

        /// <summary>Runtime-only (NOT serialized): where the route's bases on the ground belong and
        /// stand (<c>RouteBaseGate</c>).</summary>
        internal RouteBaseReadings BaseReadings;

        /// <summary>
        /// Recorded dock UT lifted from the leaf (dock-child) recording's
        /// <c>RouteConnectionWindow.DockUT</c>. The loop clock fires delivery
        /// when it crosses this UT within the backing-mission span each cycle
        /// (Phase 4). Default -1 (unset / no backing mission).
        /// </summary>
        public double RecordedDockUT = -1.0;

        /// <summary>
        /// Recorded undock UT that ends the part of the flight this route uses: the last undock
        /// of its last stop. The flight after it stays re-flyable while the route exists (owner
        /// ruling 2026-12-27); read through <see cref="RouteLastUndock.Of"/>, which finds it in
        /// the flight for a route stored without it. Default -1; sparse in the codec.
        /// </summary>
        public double LastUsedUndockUT = -1.0;

        /// <summary>
        /// (M-MIS-5 P2b) Recorded ORIGIN UNDOCK UT lifted from the origin
        /// connection window's <c>UndockUT</c> on a mid-tree docked-origin
        /// (shuttle) route: the rendered span STARTS here instead of the
        /// tree-root launch, and the M-MIS-9 freeze re-derives the start-side
        /// UT trim from this value
        /// (<c>RouteBackingMission.ComputeAutoExcludedNewIntervalKeys</c>
        /// prong 2b). Default -1 (launch-rooted route, no start trim); sparse
        /// in the codec (omitted at default).
        /// </summary>
        public double RecordedOriginUndockUT = -1.0;

        /// <summary>
        /// The UT the route's loop starts at inside a recording: T, the first
        /// contributing harvest window's open, on a mining-site start
        /// (<see cref="RouteStartKind.Harvest"/>, plan-route-loop-start-choice.md
        /// 2.4). The backing mission clips every member window to start at or
        /// after it (<c>Mission.SpanStartFloorUT</c>), and the M-MIS-9 freeze
        /// re-derives the start-side trim from it. Default -1 (no floor); sparse
        /// in the codec; part of the clock definition.
        /// </summary>
        public double SpanStartFloorUT = -1.0;

        /// <summary>
        /// Where the route's loop starts (plan-route-loop-start-choice.md 2.1):
        /// Default (the automatic origin) or Stop (the undock of
        /// <see cref="StartWindowId"/>, a stop-start route whose origin debit is
        /// the provenance clamp's origin draw). Part of the clock definition.
        /// Sparse in the codec (omitted at Default); an unknown stored value is
        /// held as its number and written back.
        /// </summary>
        public RouteStartKind StartKind = RouteStartKind.Default;

        /// <summary>
        /// The cargo window whose undock starts a Stop-start route; null on a
        /// Default route. Sparse in the codec.
        /// </summary>
        public string StartWindowId;

        /// <summary>
        /// The cargo window whose stop ends the route's loop when the player
        /// trimmed it short of the flight's last stop; null when the loop ends at
        /// the last stop. Part of the clock definition. Sparse in the codec.
        /// </summary>
        public string EndWindowId;

        /// <summary>
        /// Recording id of the leaf (dock-child) member that carries the
        /// delivery binding (the <c>RouteConnectionWindow</c> +
        /// <see cref="RecordedDockUT"/>). One of the
        /// <c>[root..undock]</c> member recordings. Null until captured.
        /// </summary>
        public string DockMemberRecordingId;

        /// <summary>
        /// Loop anchor UT set when the route is activated. Fed into the
        /// route-owned <c>Mission.LoopAnchorUT</c> by
        /// <see cref="RouteBackingMission.BuildMission"/>; the loop builder takes the
        /// phase anchor as <c>max(LoopAnchorUT, spanEndUT)</c>, so this is the index
        /// space <see cref="LastObservedLoopCycleIndex"/> and the per-stop cursors
        /// count in: a cursor is meaningful only with the anchor it was observed
        /// against. Default -1 (unset).
        /// </summary>
        public double LoopAnchorUT = -1.0;

        /// <summary>
        /// Highest loop-clock cycle index observed by the crossing detector
        /// (Phase 4). A crossing fires when the current cycle index exceeds this.
        /// Resets to -1 on activate (first post-activate cycle fires) and
        /// persists through the codec so a save/reload mid-cycle does not
        /// double-fire. Default -1 (no cycle observed yet).
        /// </summary>
        public long LastObservedLoopCycleIndex = -1;

        /// <summary>
        /// (M5 D3) Window index adopted on the FIRST owed crossing that ARRIVES
        /// under the <c>RouteWindowBasis.ReaimWindows</c> basis - the offset
        /// anchor of the residual cadence modulo (deliver every Nth window
        /// counted from this). Adoption is on crossing ARRIVAL, not on a
        /// successful fire: the anchor is set even when that crossing then
        /// blocks on eligibility and emits nothing (the plan's literal adoption
        /// rule - the anchor pins the window PHASE, not a delivery).
        /// -1 = unset; when -1 and an owed crossing arrives on a ReaimWindows
        /// unit, the crossing adopts <c>anchor = dockCycleIndex</c> and is
        /// deliverable (the first crossing after creation / activation / rebase
        /// is ALWAYS deliverable). Reset to -1 wherever <see cref="LastObservedLoopCycleIndex"/>
        /// rebases (<c>RouteOrchestrator.TryActivate</c>,
        /// <c>RouteCadence.ApplyMultiplier</c>, the <c>RouteBuilder</c> default)
        /// and on every D6 basis transition. Never consulted for
        /// <c>FlatInterval</c> / <c>ZeroDriftSchedule</c> routes (their residual
        /// is off / 1). Sparse in the codec: omitted at -1 so pre-M5 route nodes
        /// stay byte-identical.
        /// </summary>
        public long WindowAnchorCycleIndex = -1;

        /// <summary>
        /// (M5 D6) Persisted flip-detector marker: true while the route's last
        /// evaluated tick derived the <c>RouteWindowBasis.ReaimWindows</c> basis.
        /// NOT a basis cache (the basis is re-derived from the resolved unit
        /// every tick); only the memory that lets the transition evaluator
        /// detect a build-level engage/decline FLIP across ticks (and across
        /// save/reload) and re-baseline the cycle cursors between the flat and
        /// window index spaces - a stale cursor from one space compared in the
        /// other either mis-fires (decline) or permanently silences the route
        /// (re-engage, review C6). Sparse in the codec: omitted when false so
        /// pre-M5 route nodes stay byte-identical.
        /// </summary>
        public bool ReaimWindowBasisEngaged;

        /// <summary>
        /// The warp catch-up's seed request (docs/dev/done/plans/plan-route-warp-catch-up.md 4.2):
        /// true after a cursor reset that KEEPS the loop anchor (a cadence change, a rewind
        /// whose save cursors are not restored, the tick that finds no loop unit). The first
        /// tick with a unit raises every loop cursor to the newest passed dock cycle minus one
        /// (<c>RouteOrchestrator.SeedPendingCursors</c>) and clears it, so the time before the
        /// reset owes no backlog. A reset that MOVES the anchor to the press (Activate, Send
        /// once, endpoint rescan) clears it instead: every cycle of the new anchor is owed.
        /// Persisted because a save can fall between the reset and that tick. Sparse in the
        /// codec (omitted when false), so a route node without it stays byte-identical.
        /// </summary>
        public bool CursorSeedPending;

        /// <summary>
        /// The UT of the change that asked for the seed, NaN when only "the time before the tick" is known: the
        /// seed waits for a run under way, and the windows between the change and the tick that ends that run
        /// are owed. Sparse in the codec, forgotten with the seed.
        /// </summary>
        internal double CursorSeedFromUT = double.NaN;

        /// <summary>
        /// Up to when this route's launches have been checked for room at their stops
        /// (<c>RouteOrchestrator.CheckLaunch</c>). A game time and not a cycle number, so a change of the
        /// loop clock leaves it valid. A run that left at or before it is in the air until its last dock
        /// fires, unless it is in <see cref="HeldLaunches"/>. NaN (a route saved before the check, a
        /// rewind that restores no loop position) = the next tick counts every ship then in the air as
        /// sent. Sparse in the codec (omitted when NaN; additive key).
        /// </summary>
        public double LaunchesCheckedUT = double.NaN;

        /// <summary>The launches that did not leave, each by its own UT, oldest first: those whose first dock is
        /// still ahead, and the newest launch checked when it is one of them, for which the scenes draw no ship
        /// (<see cref="RouteLaunchGate"/>). Null or empty = none. Sparse in the codec (one <c>HELD_LAUNCH</c>
        /// node each).</summary>
        internal List<HeldLaunch> HeldLaunches;

        /// <summary>The launches that did not leave, each by its <see cref="LaunchTimings.WindowUT"/>, oldest first. Kept
        /// after <see cref="HeldLaunches"/> has let them go, because a ship flies on after its last dock: a launch that is
        /// under way is drawn again after a high warp or a load, and one that never left must not be. As many as copies of
        /// one recording are drawn, for each ship. Null = none. Sparse in the codec (one <c>launchAtHome</c>
        /// each).</summary>
        internal List<double> LaunchesAtHome;

        /// <summary>The next launch, looked at just before its time so that the scenes show or hide its ship
        /// from its first moment: when it is, and whether it is held. A loop that starts anew is held from its
        /// anchor on until its first launch is checked. NaN = none looked at. Never saved. The wait is
        /// <see cref="LaunchTimings.WaitSeconds"/>.</summary>
        internal double NextLaunchUT = double.NaN;
        internal double NextLaunchWaitSeconds;
        internal bool NextLaunchHeld;

        /// <summary>The newest launches that stayed home, also those that <see cref="HeldLaunches"/> has forgotten: in fast
        /// warp several are checked between two looks of the exchange of a multiplayer game. Those in a row are one entry. Nothing
        /// else reads it: <see cref="LaunchesAtHome"/> is the list the scenes draw by. Never saved.</summary>
        internal List<LaunchAtHome> LaunchesHomeToTell;
        internal const int MostLaunchesHomeToTell = 100;

        /// <summary>Copies the launch check's state, which goes with the loop cursors.</summary>
        internal void CopyLaunchChecksFrom(Route other)
        {
            LaunchesCheckedUT = other.LaunchesCheckedUT;
            HeldLaunches = other.HeldLaunches == null ? null : new List<HeldLaunch>(other.HeldLaunches);
            LaunchesAtHome = other.LaunchesAtHome == null ? null : new List<double>(other.LaunchesAtHome);
            LaunchesHomeToTell = other.LaunchesHomeToTell == null ? null : new List<LaunchAtHome>(other.LaunchesHomeToTell);
            NextLaunchUT = double.NaN;
        }

        /// <summary>Starts the launch check anew: launches after <paramref name="checkedUT"/> are checked, and a
        /// ship then in the air counts as sent. NaN = the next tick says from when. What
        /// <see cref="LaunchesHomeToTell"/> holds from before stays told: the next check cuts it at its launch.</summary>
        internal void ClearLaunchChecks(double checkedUT = double.NaN)
        {
            LaunchesCheckedUT = checkedUT;
            HeldLaunches = null;
            LaunchesAtHome = null;
            NextLaunchUT = double.NaN;
        }

        /// <summary>
        /// The loop clock the cursors (<see cref="LastObservedLoopCycleIndex"/>, every stop's
        /// <see cref="RouteStop.LastFiredCycleIndex"/>) count: the cadence of the backing unit the
        /// last tick ran on, when that unit is reserved (W1 landings PR M: a looped landing whose
        /// arrival hold does not fit its cadence flies every k-th window) or runs a plain lattice
        /// clock (no relaunch schedule). The clock can change under the cursors: a reserve, or a
        /// destination station moved off its orbit, which drops the station lock until it is back
        /// (todo ROUTES-FINISH-1-0-6 C3). NaN (the default, every route saved before the stamp,
        /// a reset, a scheduled unit) means "the unit's unreserved clock"
        /// (<c>LoopUnit.UnreservedCadenceSeconds</c>) on a reserved unit, and an unknown clock on
        /// an unreserved lattice unit, whose first stamping tick clamps the cursors into its
        /// current cycle (<c>RouteOrchestrator.ClampUnstampedCursorsToLoadClock</c>).
        /// The loop tick converts the cursors when this differs from the unit's current clock
        /// (<c>RouteOrchestrator.ReconcileCursorClock</c>) and stamps it; every cursor reset
        /// clears it with the cursors. Sparse in the codec (omitted when NaN; additive key).
        /// </summary>
        public double BackingCadenceSeconds = double.NaN;

        /// <summary>The phase anchor of the clock <see cref="BackingCadenceSeconds"/> names (NaN
        /// with it). Kept so a conversion back to another clock reads where that clock's cycles
        /// started. Sparse in the codec.</summary>
        public double BackingPhaseAnchorUT = double.NaN;

        /// <summary>The launches of the unit that clock was read from, for the ones that do not leave on its
        /// step (<c>RouteLadderChain.StampedLaunchUT</c>). Never saved: null after a load until the next
        /// stamp, and null for a listed unit, whose launches do not carry the clock's numbers.</summary>
        internal LaunchTimings BackingLaunches;

        /// <summary>
        /// The UT today's launch timing counts from (<c>Mission.LoopTrueWindowsFromUT</c> of the backing
        /// mission): the loaded clock for a route whose loop position came from a save, so a run under way
        /// there is finished on the clock it was started with. NaN once the route runs today's clock
        /// (<c>RouteOrchestrator.SettleHandOver</c>, every restart of the loop). Never saved: the save's
        /// cursor clock (<see cref="BackingCadenceSeconds"/>) and <see cref="RunsTodaysTiming"/>, both absent
        /// in a save of an earlier release or in the middle of a hand-over, say which clock its cursors count.
        /// </summary>
        internal double TrueWindowsFromUT = double.NaN;

        /// <summary>
        /// The UT the timing rules of 1.0.7 hold from (<c>Mission.LoopRules107FromUT</c> of the backing mission): a run under
        /// way there is finished as it left, every launch after it goes by them. The loop anchor on a route made, started or
        /// restarted since; the loaded clock on one whose save has no such date, or one ahead of the clock
        /// (<c>RouteLoadReconcile.RulesOf107From</c>). Kept once that run is over: a flight past several planets works its
        /// earlier launches out again from it. Where several ships are under way, each ends its run
        /// first (<c>MissionLoopUnitBuilder.ShipsOfRouteHandedOver</c>). Sparse in the codec (omitted when NaN; additive key).
        /// </summary>
        internal double LoopRules107FromUT = double.NaN;

        /// <summary>
        /// The UT from which the further ships of a flight between planets leave
        /// (docs/dev/done/plans/plan-ships-at-every-window.md): set, the cursors count the launches of all its
        /// ships, and <see cref="BackingCadenceSeconds"/> is the whole flight's. The loop anchor on a route
        /// that starts, later on one that had one ship until then, so that none appears in the middle of a
        /// flight it never started. NaN on every other route. Sparse in the codec (omitted when NaN;
        /// additive key).
        /// </summary>
        internal double ShipsFromUT = double.NaN;

        /// <summary>True when the cursors count a stored clock.</summary>
        internal bool HasBackingClock =>
            !double.IsNaN(BackingCadenceSeconds) && BackingCadenceSeconds > 0.0
            && !double.IsNaN(BackingPhaseAnchorUT);

        /// <summary>
        /// What a tick last read the cursors of a route on a launch list against: the launch that was up
        /// (-1 before the first), its UT (<see cref="CountedLaunchUT"/>) and the tick's own
        /// (<see cref="CountedUntilUT"/>). The cursors are places in that list, and a list with more launches
        /// or fewer (a station whose orbit changed) has the same launch at another place
        /// (<c>RouteOrchestrator.MoveCursorsOntoChangedSchedule</c>). Unset on every other clock and after a
        /// cursor reset. Sparse in the codec (additive keys).
        /// </summary>
        public long CountedLaunch = -1;

        /// <summary>The UT of <see cref="CountedLaunch"/>; NaN before the first launch.</summary>
        public double CountedLaunchUT = double.NaN;

        /// <summary>The newest launch whose first dock had passed at that tick, -1 for none.</summary>
        public long CountedDock = -1;

        /// <summary>The UT of the tick that noted <see cref="CountedLaunch"/>.</summary>
        public double CountedUntilUT = double.NaN;

        /// <summary>True when the cursors count a known launch list.</summary>
        internal bool HasCountedLaunch =>
            !double.IsNaN(CountedUntilUT) && (CountedLaunch < 0 || !double.IsNaN(CountedLaunchUT));

        /// <summary>True once a scheduled tick looked for cursors parked at the old launch cap
        /// (<c>RouteOrchestrator.ReleaseCursorsParkedAtOldLaunchCap</c>). Never saved: only a save
        /// can bring a parked cursor in, so a load starts it false and
        /// <c>RouteLoadReconcile.RestoreLoopPositionFromSave</c> clears it with the cursors it
        /// copies.</summary>
        internal bool OldLaunchCapChecked;

        /// <summary>Forgets the stored cursor clock (the cursors were reset and count no clock).</summary>
        internal void ClearBackingClock()
        {
            BackingCadenceSeconds = double.NaN;
            BackingPhaseAnchorUT = double.NaN;
            BackingLaunches = null;
            CountedLaunch = -1;
            CountedLaunchUT = double.NaN;
            CountedDock = -1;
            CountedUntilUT = double.NaN;
        }

        /// <summary>
        /// The base of the route's station ladder chain (docs/dev/plans/plan-route-destination-lock.md
        /// 4.6 item 4): a supply route between two orbiting stations counts its cursors in the
        /// absolute cycles of a ladder chain that starts here, so a rebuild (a station's phase
        /// moved, a load) re-derives only the launches after it and the count of launches before
        /// now never changes. The cycle (-1 = unset), the launch UT, the rung (1 to 4; 0 = a
        /// virtual base, which has no launch: the cycle is the last one the cursors consumed and
        /// the UT the first ladder launch may not precede) and the extra laps. Written by every
        /// loop tick on a ladder unit (<c>RouteOrchestrator.RecordLadderBase</c>), copied into the
        /// backing mission by <see cref="RouteBackingMission.BuildMission"/>, cleared with the
        /// cursors at every reset that does not restore the save's cursors and when the unit
        /// stops being a ladder. Sparse in the codec (additive keys, no format bump).
        /// </summary>
        public long LadderBaseCycle = -1;

        /// <summary>The base launch's UT (see <see cref="LadderBaseCycle"/>).</summary>
        public double LadderBaseUT = double.NaN;

        /// <summary>The base launch's rung; 0 for a virtual base.</summary>
        public byte LadderBaseRung;

        /// <summary>The base launch's extra laps (rung 2).</summary>
        public long LadderBaseLaps;

        /// <summary>The coast lap <see cref="LadderBaseLaps"/> is counted in (seconds), so a run
        /// under way keeps its coast across a load. 0 with no extra lap, and in a save written
        /// before it was kept.</summary>
        public double LadderBaseCoastLapSeconds;

        /// <summary>The waits after the first dock the base launch flies (laps docked at the
        /// destination, laps of the coast back); null for none. A run under way keeps them.</summary>
        internal LadderWait[] LadderBaseWaits;

        /// <summary>The base launch's circling on the way to the destination (rung 3); null for
        /// none. A run under way keeps its numbers.</summary>
        internal LadderCircling LadderBaseCircling;

        /// <summary>
        /// The ladder launch announced after the base (4.6 item 4): seeds the schedule's
        /// commitment after a load, so an announced launch keeps its cycle, rung and UT while it
        /// is still admissible. Stored without a base while the route waits for its first launch.
        /// -1 = none. Same lifecycle and codec rule as the base.
        /// </summary>
        public long LadderNextCycle = -1;

        /// <summary>The announced launch's UT.</summary>
        public double LadderNextUT = double.NaN;

        /// <summary>The announced launch's rung (1 to 4).</summary>
        public byte LadderNextRung;

        /// <summary>The announced launch's extra laps.</summary>
        public long LadderNextLaps;

        /// <summary>The coast lap <see cref="LadderNextLaps"/> is counted in (see
        /// <see cref="LadderBaseCoastLapSeconds"/>).</summary>
        public double LadderNextCoastLapSeconds;

        /// <summary>The same of the announced launch (see <see cref="LadderBaseWaits"/>).</summary>
        internal LadderWait[] LadderNextWaits;

        /// <summary>The announced launch's circling (see <see cref="LadderBaseCircling"/>).</summary>
        internal LadderCircling LadderNextCircling;

        /// <summary>True when the route stores a ladder base: a cycle, a known rung, and a
        /// finite UT (a virtual base carries its floor UT).</summary>
        internal bool HasLadderBase => IsValidLadderPoint(LadderBaseCycle, LadderBaseUT, LadderBaseRung, true);

        /// <summary>True when the route stores an announced next ladder launch.</summary>
        internal bool HasLadderNext => IsValidLadderPoint(LadderNextCycle, LadderNextUT, LadderNextRung, false);

        /// <summary>True when the cursors count a launch chain, or wait for its first launch.</summary>
        internal bool CountsLaunchChain => HasLadderBase || HasLadderNext;

        /// <summary>
        /// True once the route settled on today's launch timing: a restart of its loop, a finished hand-over, or a
        /// tick that read its cursors on today's launches. Saved (sparse, additive), because the clock stamp does
        /// not say it for a route on a launch list, which has none: without it every load would take the route for
        /// one of 1.0.5 and finish its run on a clock it never flew.
        /// </summary>
        public bool RunsTodaysTiming;

        /// <summary>True when the save itself says that the cursors count today's launches: 1.0.5 wrote neither the
        /// flag nor a counted launch, and a run finished on its earlier clock writes neither.</summary>
        internal bool CountsTodaysLaunches => RunsTodaysTiming || CountsLaunchChain || HasCountedLaunch;

        /// <summary>Moves the start the launches count from. The rules of 1.0.7 go with it unless a run from before them
        /// is still counted from the earlier start; a route without a date keeps none, or its ship under way would jump.</summary>
        internal void MoveLoopAnchor(double ut)
        {
            if (LoopRules107FromUT <= LoopAnchorUT || LoopRules107FromUT < ut)
                LoopRules107FromUT = ut;
            LoopAnchorUT = ut;
        }

        /// <summary>Puts the route on today's launch timing for good: no earlier run is left to finish.</summary>
        internal void SettleOnTodaysTiming()
        {
            TrueWindowsFromUT = double.NaN;
            RunsTodaysTiming = true;
        }

        /// <summary>True when the route counted a launch chain until its cursors were reset, as a rewind does
        /// before it reads what the save's cursors count. Not saved.</summary>
        internal bool ForgotLaunchChain { get; private set; }

        /// <summary>True for a stored ladder point: cycle at least 0, a finite UT, a rung a
        /// launch can be on (or 0 where a virtual point is allowed). Pure.</summary>
        internal static bool IsValidLadderPoint(long cycle, double ut, byte rung, bool allowVirtual)
        {
            if (cycle < 0 || double.IsNaN(ut) || double.IsInfinity(ut))
                return false;
            return StationLadder.IsLaunchRung(rung) || (allowVirtual && rung == 0);
        }

        /// <summary>True for the extra laps of a stored ladder point: only rung 2 flies any
        /// (negative = fewer than recorded). Whether the coast can fly them is the schedule's
        /// check. Pure.</summary>
        internal static bool IsValidLadderLaps(byte rung, long laps)
        {
            return rung == 2 || laps == 0;
        }

        /// <summary>The coast lap kept with a ladder point: 0 unless the point flies extra laps
        /// and the lap is finite and positive. Pure.</summary>
        internal static double LadderCoastLapFor(long laps, double lapSeconds)
        {
            return laps != 0 && lapSeconds > 0.0 && !double.IsInfinity(lapSeconds) ? lapSeconds : 0.0;
        }

        /// <summary>Copies the ladder base and the announced launch from <paramref name="from"/>
        /// (they travel with the cursors they count).</summary>
        internal void CopyLadderBaseFrom(Route from)
        {
            if (from == null)
            {
                ClearLadderBase();
                return;
            }
            ForgotLaunchChain = false;
            LadderBaseCycle = from.LadderBaseCycle;
            LadderBaseUT = from.LadderBaseUT;
            LadderBaseRung = from.LadderBaseRung;
            LadderBaseLaps = from.LadderBaseLaps;
            LadderBaseCoastLapSeconds = from.LadderBaseCoastLapSeconds;
            LadderNextCycle = from.LadderNextCycle;
            LadderNextUT = from.LadderNextUT;
            LadderNextRung = from.LadderNextRung;
            LadderNextLaps = from.LadderNextLaps;
            LadderNextCoastLapSeconds = from.LadderNextCoastLapSeconds;
            LadderBaseWaits = from.LadderBaseWaits;
            LadderNextWaits = from.LadderNextWaits;
            LadderBaseCircling = from.LadderBaseCircling;
            LadderNextCircling = from.LadderNextCircling;
        }

        /// <summary>Forgets the ladder base and the announced launch (the cursors were reset,
        /// or now count another clock).</summary>
        internal void ClearLadderBase()
        {
            ForgotLaunchChain |= CountsLaunchChain;
            LadderBaseCycle = -1;
            LadderBaseUT = double.NaN;
            LadderBaseRung = 0;
            LadderBaseLaps = 0;
            LadderBaseCoastLapSeconds = 0.0;
            LadderBaseWaits = null;
            LadderBaseCircling = null;
            ClearLadderNext();
        }

        /// <summary>Forgets the announced launch alone.</summary>
        internal void ClearLadderNext()
        {
            LadderNextCycle = -1;
            LadderNextUT = double.NaN;
            LadderNextRung = 0;
            LadderNextLaps = 0;
            LadderNextCoastLapSeconds = 0.0;
            LadderNextWaits = null;
            LadderNextCircling = null;
        }

        /// <summary>
        /// The player's re-captured endpoint part sets (owner ruling 2026-10-07): one entry per
        /// endpoint (origin or stop) whose current parts were adopted by
        /// <see cref="RouteEndpointPartAdoption.AdoptCurrentParts(Route)"/>, keyed to that
        /// endpoint's binding at the time. <see cref="RouteEndpointPartScope"/> consults the
        /// matching entry BEFORE the recorded part sets, so a module docked to a station after
        /// the route was recorded can be opted in. Null = none (the recorded-set behaviour).
        /// Sparse in the codec (the <c>ADOPTED_ENDPOINT_PARTS</c> node is omitted when there is
        /// no entry with a part), so a route never updated round-trips byte-identically and
        /// an older build ignores the node.
        /// </summary>
        public List<RouteEndpointAdoptedParts> AdoptedEndpointParts;

        /// <summary>
        /// Phase 0 discriminator (design §0.5, §0.6): TRUE when this route has a
        /// backing-mission tree, which is every v0 route. v0 has no non-loop
        /// dispatch model, so the self-timer paths (<see cref="NextDispatchUT"/>,
        /// <see cref="TransitDuration"/> arrival, <see cref="PendingDeliveryUT"/>
        /// fire) are dead for every loop-route but stay serialized for
        /// diagnostics and a possible future Send-Once mode.
        /// </summary>
        public bool IsLoopRoute => !string.IsNullOrEmpty(BackingMissionTreeId);

        /// <summary>
        /// Clamps a cadence multiplier to the floor (<c>&gt;= 1</c>). The single
        /// place the <c>N &gt;= 1</c> invariant is enforced; every writer (UI,
        /// <c>RouteBuilder</c>, codec) routes through this so 0 / negative inputs
        /// can never land a sub-floor cadence. Default 1 is the MINIMUM loop time.
        /// </summary>
        internal static int ClampCadenceMultiplier(int n)
        {
            return n < 1 ? 1 : n;
        }

        /// <summary>How far the window lets <see cref="DispatchPriority"/> go from 0 either way.</summary>
        internal const int MaxPriority = 99;

        /// <summary>
        /// Canonical save shape — writes every Route field into <paramref name="node"/>
        /// per design §4.8. Implementation lives in <see cref="RouteCodec"/>.
        /// </summary>
        internal void SerializeInto(ConfigNode node)
        {
            RouteCodec.SerializeInto(this, node);
        }

        /// <summary>
        /// Canonical load entry point — returns a fully populated route, or
        /// <c>null</c> on a rejected route (missing STOP children or malformed
        /// SOURCE entry). See <see cref="RouteCodec"/> for the reject rules.
        /// </summary>
        internal static Route DeserializeFrom(ConfigNode node)
        {
            return RouteCodec.DeserializeFrom(node);
        }

        /// <summary>
        /// Centralizes status transitions so every state change emits a log line and
        /// no caller can mutate <see cref="Status"/> directly without leaving an audit
        /// trail. Use <see cref="ParsekLog.Info"/> for genuine transitions and
        /// <see cref="ParsekLog.Verbose"/> for self-transitions (a→a).
        /// </summary>
        internal void TransitionTo(RouteStatus next, string reason)
        {
            RouteStatus prev = Status;
            if (prev == next)
            {
                ParsekLog.Verbose("Route",
                    $"Route {ShortIdForLog()} stay={prev} reason={reason ?? "<none>"}");
                return;
            }
            Status = next;
            ParsekLog.Info("Route",
                $"Route {ShortIdForLog()} {prev}→{next} reason={reason ?? "<none>"}");
        }

        /// <summary>
        /// Records the last hold reason (M6 hold reasons): writes the four
        /// <c>LastHold*</c> fields in one place, keeping the audit-trail
        /// discipline of <see cref="TransitionTo"/>. Logs Verbose ONLY when the
        /// kind or detail changed - a route re-blocking on the same reason every
        /// crossing refreshes the UT silently (no per-crossing log spam).
        /// Persisted across save/load by <see cref="RouteCodec"/>; cleared by
        /// <see cref="ClearHold"/> on an eligible crossing, a legacy dispatch,
        /// or a player Activate.
        /// </summary>
        internal void RecordHold(
            RouteDispatchEvaluator.EligibilityFailureKind kind,
            string detail,
            double shortfall,
            double ut)
        {
            bool changed = LastHoldKind != kind
                || !string.Equals(LastHoldDetail, detail, StringComparison.Ordinal);
            LastHoldKind = kind;
            LastHoldDetail = detail;
            LastHoldShortfall = shortfall;
            LastHoldUT = ut;
            if (changed)
            {
                ParsekLog.Verbose("Route",
                    $"Route {ShortIdForLog()} hold recorded kind={kind} " +
                    $"detail={detail ?? "<none>"} " +
                    $"shortfall={shortfall.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"ut={ut.ToString("R", CultureInfo.InvariantCulture)}");
            }
        }

        /// <summary>Takes the hold of the save that was loaded, which goes with its loop cursors: whether the last
        /// ship stayed home for want of cargo decides what a depot keeps (<see cref="RouteKeptCargo"/>).</summary>
        internal void CopyHoldFrom(Route other)
        {
            LastHoldKind = other.LastHoldKind;
            LastHoldDetail = other.LastHoldDetail;
            LastHoldShortfall = other.LastHoldShortfall;
            LastHoldUT = other.LastHoldUT;
        }

        /// <summary>
        /// Clears the last hold reason back to the "no hold recorded" defaults
        /// (None / null / 0 / -1). Logs Verbose only when something was actually
        /// cleared, so the per-crossing clear on a healthy route stays silent.
        /// </summary>
        internal void ClearHold(string reason)
        {
            bool hadHold = LastHoldKind != RouteDispatchEvaluator.EligibilityFailureKind.None
                || LastHoldDetail != null
                || LastHoldShortfall != 0.0
                || LastHoldUT >= 0.0;
            if (!hadHold)
                return;
            LastHoldKind = RouteDispatchEvaluator.EligibilityFailureKind.None;
            LastHoldDetail = null;
            LastHoldShortfall = 0.0;
            LastHoldUT = -1.0;
            ParsekLog.Verbose("Route",
                $"Route {ShortIdForLog()} hold cleared reason={reason ?? "<none>"}");
        }

        private string ShortIdForLog()
        {
            return RouteIds.Short(this.Id);
        }
    }
}
