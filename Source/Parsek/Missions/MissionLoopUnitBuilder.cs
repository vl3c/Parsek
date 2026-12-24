using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // Pure adapter: turns every looping Mission's selection into a span-clock LoopUnitSet
    // (GhostPlaybackLogic.LoopUnit / LoopUnitSet), one unit per looping Mission. Multiple
    // Missions loop concurrently, at most one per tree (enforced by MissionStore), so their
    // committed indices are disjoint and each owns its own span clock. Each unit carries TWO
    // cadences from the same user input: a span-clock cadence (never shorter than the span,
    // so a single span instance always plays in full - used by KSC, the Tracking Station,
    // and the flight no-overlap branch) and an overlap cadence (the TRUE launch-to-launch
    // period, Auto = the global auto-loop interval, cap-clamped to MaxOverlapMissionInstances).
    // When the overlap cadence is shorter than the span the flight engine relaunches the
    // whole mission on that cadence so several staggered instances play concurrently, exactly
    // like a single recording with period < duration. Pure: no Unity calls, no shared mutable
    // state, no recording mutation.
    internal static partial class MissionLoopUnitBuilder
    {
        // Set true in tests to silence the single per-build Verbose summary.
        internal static bool SuppressLogging;

        /// <summary>
        /// The per-frame unit set a scene publishes: <paramref name="built"/> minus every unit still
        /// before its first loop instance (<see cref="GhostPlaybackLogic.LoopUnitSet.LiveAt"/>), so a
        /// looped mission's first run plays as an ordinary recording until its anchor (operator
        /// ruling 2026-09-24). Logs once per change of the published view (an anchor crossing, a
        /// rewind back before one, or a rebuild), never per frame: the view is memoized, so an
        /// unchanged frame returns the same reference as <paramref name="previousLive"/>.
        /// <paramref name="standaloneLoopSource"/> (the committed list; null = off) makes the published
        /// set's map / Tracking Station sample seam also replay the scene's Recordings-tab loops on their
        /// own loop clock (<see cref="GhostPlaybackLogic.LoopUnitSet.WithStandaloneLoopSource"/>); the
        /// flight and Tracking Station drivers pass it, KSC (no map) does not.
        /// </summary>
        internal static GhostPlaybackLogic.LoopUnitSet ResolveLiveUnits(
            string scene,
            GhostPlaybackLogic.LoopUnitSet built,
            GhostPlaybackLogic.LoopUnitSet previousLive,
            double currentUT,
            IReadOnlyList<IPlaybackTrajectory> standaloneLoopSource = null)
        {
            if (built == null)
                built = GhostPlaybackLogic.LoopUnitSet.Empty;
            GhostPlaybackLogic.LoopUnitSet live = built.LiveAt(currentUT);
            if (standaloneLoopSource != null)
                live = live.WithStandaloneLoopSource(standaloneLoopSource);
            if (ReferenceEquals(live, previousLive) || built.Count == 0)
                return live;

            int pending = built.Count - live.Count;
            if (pending == 0 && (previousLive == null || previousLive.Count == live.Count))
                return live;

            var ic = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("Loop units live at UT=").Append(currentUT.ToString("F2", ic))
              .Append(" scene=").Append(scene ?? "?")
              .Append(": live=").Append(live.Count.ToString(ic))
              .Append(" beforeFirstInstance=").Append(pending.ToString(ic));
            if (pending > 0)
            {
                sb.Append(" [");
                bool first = true;
                foreach (var kv in built.UnitsByOwner)
                {
                    if (!GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance(currentUT, kv.Value))
                        continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append("owner=#").Append(kv.Key.ToString(ic))
                      .Append(" members=").Append((kv.Value.MemberIndices?.Length ?? 0).ToString(ic))
                      .Append(" span=[").Append(kv.Value.SpanStartUT.ToString("F2", ic))
                      .Append(',').Append(kv.Value.SpanEndUT.ToString("F2", ic))
                      .Append("] anchor=").Append(kv.Value.PhaseAnchorUT.ToString("F2", ic));
                }
                sb.Append("] (first run plays as an ordinary recording until the anchor)");
            }
            if (!SuppressLogging)
                ParsekLog.Info("MissionLoopFirstRun", sb.ToString());
            return live;
        }

        /// <summary>
        /// Builds the LoopUnitSet for every looping Mission (one unit per Mission). Multiple Missions
        /// loop concurrently - at most one per tree (enforced by MissionStore), so their committed
        /// indices are disjoint and each Mission owns its own span clock. Returns
        /// <see cref="GhostPlaybackLogic.LoopUnitSet.Empty"/> when nothing loops or no looping Mission
        /// maps to any committed member. Member indices are committed-list indices (the alignment
        /// invariant the engine consumes). Collisions (only possible if the one-per-tree invariant is
        /// violated upstream): a unit whose owner index is already taken is dropped wholesale with a
        /// warn (the realistic same-tree case, since same-tree variants share the trunk root and so
        /// the same earliest/owner index); a stray shared member index is kept on its FIRST claimant
        /// in OwnerByIndex, so the engine's per-index dispatch always routes a shared index to one
        /// unit.
        /// </summary>
        internal static GhostPlaybackLogic.LoopUnitSet Build(
            IReadOnlyList<Mission> missions,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed,
            double autoLoopIntervalSeconds,
            IBodyInfo bodyInfo = null,
            TransitedBodyRotationMode transitedBodyRotationMode = TransitedBodyRotationMode.Tight,
            bool forceFaithful = false,
            DockEventGraph dockGraph = null,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            if (missions == null)
                return GhostPlaybackLogic.LoopUnitSet.Empty;

            Dictionary<string, int> indexById = MissionCountingFlight.BuildIndexById(committed, supersedes);

            var unitsByOwner = new Dictionary<int, GhostPlaybackLogic.LoopUnit>();
            var ownerByIndex = new Dictionary<int, int>();
            int builtUnits = 0;

            for (int mi = 0; mi < missions.Count; mi++)
            {
                Mission mission = missions[mi];
                if (mission == null || !mission.LoopPlayback)
                    continue;

                if (!TryBuildMissionUnit(
                        mission, trees, committed, indexById, autoLoopIntervalSeconds, bodyInfo,
                        transitedBodyRotationMode, forceFaithful, dockGraph, missions, supersedes,
                        out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray))
                    continue;

                // Owner-index collision across units: only reachable if two looping Missions share a
                // tree (one-per-tree violated upstream). The earlier unit wins its owner slot.
                if (unitsByOwner.ContainsKey(unit.OwnerIndex))
                {
                    ParsekLog.Warn("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' tree={mission.TreeId} owner index " +
                        $"{unit.OwnerIndex} already owned by another looping unit; skipping (expected " +
                        "one loop per tree)");
                    continue;
                }

                // Member-index collision: keep the first claimant so OwnerByIndex and the unit's
                // MemberIndices never disagree. Defensive - disjoint trees never collide.
                int claimedConflicts = 0;
                for (int k = 0; k < memberArray.Length; k++)
                {
                    int idx = memberArray[k];
                    if (ownerByIndex.ContainsKey(idx))
                        claimedConflicts++;
                    else
                        ownerByIndex[idx] = unit.OwnerIndex;
                }
                if (claimedConflicts > 0)
                    ParsekLog.Warn("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' tree={mission.TreeId} had " +
                        $"{claimedConflicts} member index(es) already claimed by another looping unit; " +
                        "kept the first claimant (expected one loop per tree)");

                unitsByOwner[unit.OwnerIndex] = unit;
                builtUnits++;
            }

            if (builtUnits == 0)
                return GhostPlaybackLogic.LoopUnitSet.Empty;

            return new GhostPlaybackLogic.LoopUnitSet(unitsByOwner, ownerByIndex);
        }

        /// <summary>
        /// (M-MIS-11 item 1) First-class SINGLE-selection entry point for the
        /// Missions -&gt; Logistics loop-unit seam: builds the one
        /// <see cref="GhostPlaybackLogic.LoopUnit"/> for <paramref name="mission"/>
        /// without the <see cref="GhostPlaybackLogic.LoopUnitSet"/> wrapper.
        /// Byte-identical to <c>Build(new List&lt;Mission&gt; { mission }, ...)</c>
        /// followed by extracting the single unit: it runs the SAME
        /// <c>BuildIndexById</c> + <c>TryBuildMissionUnit</c> pipeline (the
        /// cross-mission owner/member collision handling in <see cref="Build"/>
        /// is unreachable for a one-element list, so skipping it changes
        /// nothing). Returns false (unit = default) when the mission is null,
        /// not looping, its tree is missing, or its selection maps to no
        /// committed members - exactly the cases where the one-element
        /// <see cref="Build"/> returns Empty. The builder's INTERNAL logic is
        /// untouched; this is only a named door for consumers (the route
        /// delivery clock's <c>RouteOrchestrator.ResolveLoopUnit</c>) that were
        /// synthesizing a throwaway one-element list to get one unit out.
        /// Member indices are committed-list indices (the alignment invariant),
        /// so callers must pass the SAME committed snapshot the render seams
        /// use. Pure.
        /// </summary>
        internal static bool TryBuildLoopUnitForSelection(
            Mission mission,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed,
            double autoLoopIntervalSeconds,
            IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful,
            out GhostPlaybackLogic.LoopUnit unit,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            unit = default;
            if (mission == null || !mission.LoopPlayback)
                return false;
            Dictionary<string, int> indexById = MissionCountingFlight.BuildIndexById(committed, supersedes);
            // No dock graph: the route-delivery clock consumes the unit's TIMING, never its seam
            // markers (they are raised by the flight engine only), so this door stays marker-free.
            return TryBuildMissionUnit(
                mission, trees, committed, indexById, autoLoopIntervalSeconds, bodyInfo,
                transitedBodyRotationMode, forceFaithful, null, null, supersedes, out unit, out int[] _);
        }

        /// <summary>
        /// Builds one span-clock <see cref="GhostPlaybackLogic.LoopUnit"/> for a single looping
        /// Mission. Returns false (and logs why at Verbose) when the tree is missing or the
        /// selection maps to no committed members. <paramref name="indexById"/> is the shared
        /// committed id -> index map (built once by <see cref="Build"/>).
        /// <para><paramref name="dockGraph"/> (null = no seam markers, the default everywhere but
        /// the flight scene) and <paramref name="allMissions"/> (the name source for the marker
        /// text) feed the design-7.3 loop seam markers; both null keeps the unit byte-identical to
        /// its pre-marker shape.</para>
        /// </summary>
        private static bool TryBuildMissionUnit(
            Mission mission,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed,
            Dictionary<string, int> indexById,
            double autoLoopIntervalSeconds,
            IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful,
            DockEventGraph dockGraph,
            IReadOnlyList<Mission> allMissions,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            out GhostPlaybackLogic.LoopUnit unit,
            out int[] memberArray)
        {
            unit = default;
            memberArray = System.Array.Empty<int>();

            // 1. Resolve its tree by TreeId.
            RecordingTree tree = FindTree(trees, mission.TreeId);
            if (tree == null)
            {
                ParsekLog.Verbose("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' treeId={mission.TreeId ?? "<null>"} " +
                    "tree not found; no unit");
                return false;
            }

            // 2. Structure + through-line view + composition tree (the intervals the interval-level
            //    start/end-trim selection toggles).
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            List<MissionCompositionNode> compRoots = MissionCompositionBuilder.Build(structure);

            // 3-5. Per-vessel render windows from the interval-level selection, mapped to committed
            //      indices + their TRIMMED render window (the vessel window intersected with the
            //      member's own [StartUT, EndUT]; a member entirely outside the window is dropped).
            //      Extracted into ComputeTrimmedMemberWindows so the Missions UI (period-cell span
            //      display + watch target) consumes the IDENTICAL member set + windows this builder
            //      uses, so the UI never ignores the interval-level trims the loop actually applies. With no
            //      exclusions every window spans the whole vessel (no behavior change).
            var memberWindowByIndex = MissionMemberWindows.ComputeTrimmedMemberWindows(
                view, compRoots, committed, mission.ExcludedIntervalKeys, indexById,
                out int vesselWindowCount, out int skippedNotCommitted, mission.SpanStartFloorUT,
                mission.RouteHiddenRecordingIds);

            // M-MIS-8: merge the included cross-tree PARTNER-JOURNEY members (the docked stretch
            // + the partner's post-undock offshoot, derived from the foreign controller's tree
            // via PID + launch-guid dock-link matching). First claimant wins on a duplicate
            // committed index. All members ride ONE shared span clock, so the recorded dock
            // alignment is preserved by construction.
            int foreignMembers = 0;
            if (mission.IncludedForeignDockLinkIds.Count > 0)
            {
                foreignMembers = MissionCrossTreeDock.MergeForeignMemberWindows(
                    mission, tree, trees, committed, indexById, memberWindowByIndex,
                    out int _, out int _);
            }

            // Everything below times the flight that counts. The windows above needed the raw
            // structure (its keys are the ones the mission stores); a replaced attempt's docks and
            // legs would lend a station lock or a vessel line the loop never plays.
            MissionCountingFlight counting = MissionCountingFlight.Of(tree, structure, supersedes);
            tree = counting.Tree;
            structure = counting.Structure;
            if (counting.AnyReplaced)
                ParsekLog.Verbose("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} leaves out " +
                    $"replaced={counting.ReplacedIds.Count} for reflights={counting.Reflights.Count}");

            var memberIndices = new List<int>(memberWindowByIndex.Keys);
            if (memberIndices.Count == 0)
            {
                ParsekLog.Verbose("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} " +
                    $"vessels={vesselWindowCount} no committed members in window; no unit");
                return false;
            }

            // Sort by the TRIMMED render start (the member's effective start), tiebreak by index.
            memberIndices.Sort((a, b) =>
            {
                int cmp = memberWindowByIndex[a].StartUT.CompareTo(memberWindowByIndex[b].StartUT);
                if (cmp != 0)
                    return cmp;
                return a.CompareTo(b);
            });

            // 5. Span = [min trimmed start, max trimmed RECORDED end] over the members (owner ruling
            //    2026-11-24): every timing below reads it. A predicted tail is drawn but not timed, so
            //    the members' own windows keep it and only renderSpanEndUT reaches its end.
            double spanStartUT = double.PositiveInfinity;
            double renderSpanEndUT = double.NegativeInfinity;
            for (int i = 0; i < memberIndices.Count; i++)
            {
                GhostPlaybackLogic.LoopUnit.MemberWindow w = memberWindowByIndex[memberIndices[i]];
                if (w.StartUT < spanStartUT) spanStartUT = w.StartUT;
                if (w.EndUT > renderSpanEndUT) renderSpanEndUT = w.EndUT;
            }
            double spanEndUT = MissionMemberWindows.ComputeTimingSpanEndUT(memberWindowByIndex, committed, out int fallMembers);

            // 6. Two cadences from the same user input:
            //
            //    (a) Span-clock cadence: never shorter than the span so a SINGLE span instance never
            //        truncates. Auto = span; an explicit period is raised to the span when shorter,
            //        both floored at MinCycleDuration. Consumed by the single-instance scenes (KSC,
            //        Tracking Station) and the flight engine's no-overlap branch.
            //
            //    (b) Overlap cadence: the TRUE launch-to-launch period (Auto = the GLOBAL auto-loop
            //        interval, same as single recordings - NOT the span; an explicit period kept
            //        as-is). Floored at MinCycleDuration, then cap-clamped so ceil(span / cadence)
            //        stays within MaxOverlapMissionInstances (mirrors the per-recording
            //        ComputeEffectiveLaunchCadence cap, but over the SPAN at mission granularity).
            //        When this is shorter than the span the flight engine overlaps the whole mission
            //        with itself; when >= span it falls back to the single span instance.
            double span = spanEndUT - spanStartUT;
            IReadOnlyList<GhostPlaybackLogic.LoopCut> dockedCuts = ResolveStayCuts(
                mission, tree, committed, memberIndices, memberWindowByIndex, spanStartUT, spanEndUT, bodyInfo,
                out int leadCuts);
            double cadence = mission.LoopTimeUnit == LoopTimeUnit.Auto
                ? Math.Max(span, LoopTiming.MinCycleDuration)
                : Math.Max(Math.Max(mission.LoopIntervalSeconds, span), LoopTiming.MinCycleDuration);

            double rawOverlapPeriod = mission.LoopTimeUnit == LoopTimeUnit.Auto
                ? autoLoopIntervalSeconds
                : mission.LoopIntervalSeconds;
            // ComputeEffectiveLaunchCadence floors at MinCycleDuration and raises only as far as the
            // cap needs; pass the SPAN as the per-instance "duration" so ceil(span/cadence) is the
            // live mission-instance count.
            double overlapCadence = GhostPlaybackLogic.ComputeEffectiveLaunchCadence(
                rawOverlapPeriod, span, GhostPlayback.MaxOverlapMissionInstances);

            // The trip, read once from the final member windows and handed to everything below that
            // needs a station. A looped mission's is only written to the log, so a build that logs
            // nothing (the Missions window's, every frame) does not read it.
            MissionTrip readTrip = bodyInfo != null && (TripTiming.UsesTripStations(mission) || !SuppressLogging)
                ? TripTiming.Read(mission, tree, memberWindowByIndex, committed)
                : null;
            MissionTrip trip = TripTiming.Deciding(mission, readTrip);

            // 7. Owner = earliest-start member (first after the StartUT sort).
            int ownerIndex = memberIndices[0];

            // 7b. Phase anchor: today's behavior is "the UT the loop was enabled at" (the span clock
            //     measures phase from this so re-enabling restarts from the recording's start; an
            //     unset NaN anchor falls back to spanStartUT, the old absolute-phase behavior).
            double baseAnchorUT = double.IsNaN(mission.LoopAnchorUT)
                ? spanStartUT
                : mission.LoopAnchorUT;

            // 7b-i. First-play floor: a looped mission must NEVER relaunch before its first real play
            //       completes - the original recording, which runs [spanStart, spanEnd] (a predicted
            //       fall still in the air then is not waited for). The span clock (TryComputeSpanLoopUT /
            //       ComputeNewestMissionInstanceSpanLoopUT) never produces an instance before
            //       phaseAnchorUT, so clamping the anchor (and the phase-lock window-search reference
            //       below) to at least spanEndUT is sufficient to guarantee it. In the normal flow
            //       (loop enabled after the recording finished) LoopAnchorUT is already > spanEndUT,
            //       so this is a no-op; it only bites a NaN anchor or a future-dated recording (e.g.
            //       after a career rewind, whose faithful window can otherwise fall before the launch),
            //       where it stops the loop from playing the mission before it ever actually flew.
            //       Before the anchor the members are not loop-driven at all: every scene publishes
            //       the LIVE view (ResolveLiveUnits / LoopUnitSet.LiveAt), which leaves this unit out,
            //       so the first run renders and spawns as an ordinary recording.
            double firstPlayEndUT = spanEndUT;
            baseAnchorUT = Math.Max(baseAnchorUT, firstPlayEndUT);

            // 7c. Mission periodicity (Phase 1, Tier 1): when the included config's constraints can
            //      be phase-locked, SNAP the anchor to the next faithful launch (UT0 + k*P at or
            //      after the loop-enable UT) and quantize the cadence to a multiple of P. This is a
            //      STRICT SUPERSET of today's behavior: with no body-info (tests / not yet wired) or
            //      an unsupported config (cross-parent / rendezvous / no constraints to lock) the
            //      solver returns the no-lock sentinel and we keep baseAnchorUT + the raw cadences
            //      EXACTLY as before (byte-identical to the merged #958 looping). Affects ONLY
            //      looping Missions; non-looping ghosts and per-recording auto-loop are untouched.
            double phaseAnchorUT = baseAnchorUT;
            double effectiveCadence = cadence;
            double effectiveOverlapCadence = overlapCadence;
            bool phaseLocked = false;
            MissionRelaunchSchedule relaunchSchedule = null;
            bool scheduleRejectedForOverlap = false;
            PeriodicitySolution solution = default;
            ReaimMissionPlan? reaimPlan = null;
            ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule = null;
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts = null;
            ArrivalHoldPlanner.ArrivalHoldResult arrivalHold = ArrivalHoldPlanner.ArrivalHoldResult.None;
            // The recorded instant a re-timed destination loiter lines the planet up with; NaN without one.
            double retimedForUT = double.NaN;
            // Per-loop launch alignment (docs/dev/design-reaim-launch-hold-seam.md, borrow-at-launch /
            // repay-at-SOI-exit): launch delta_N EARLIER so the in-SOI replay runs at the recorded launch-body
            // rotation (the launch->escape seam closes), and repay delta_N as a coast hold at the SOI-exit
            // boundary so everything from the SOI exit onward is UNCHANGED vs baseline. Engaged only inside the
            // re-aim block (re-aim engaged && !pad.Applied && plan.Supported && a valid SOI-exit boundary);
            // NaN period + not-engaged here keeps the unit byte-identical for every other shape, so
            // ComputePerLoopLaunchAdvanceSeconds returns 0 and the span clock is unchanged.
            bool launchHoldEngaged = false;
            double launchHoldRotationPeriod = double.NaN;
            double launchHoldSoiExitUT = double.NaN;
            // The landing room reserve (W1 landings PR M): today's cadence and phase anchor when the
            // reserve raised the cadence of a looped landing, NaN on every other unit.
            double unreservedCadenceSeconds = double.NaN;
            double unreservedPhaseAnchorUT = double.NaN;
            // Descent trigger (re-aim looped LANDING, docs/dev/plans/reaim-descent-trigger.md): detach the
            // deorbit->reentry->landing clip from the loop clock and re-anchor it to the first rotation-aligned
            // moment after the icon reaches the parking-orbit deorbit point. Engaged only when the destination
            // loiter trim resolves a landing rotation alignment AND the re-aimed transfer arrives early
            // (captureShift < 0, the conic-shift gap). Sentinels keep every other unit byte-identical.
            int[] descentMemberIndices = null;
            double descentRecordedDeorbitUT = double.NaN;
            double descentEndUT = double.NaN;
            double descentRotationPeriod = double.NaN;
            double descentLoiterPeriod = double.NaN;
            double descentCaptureShift = double.NaN;
            // The transfer member's SHIFTED PARKING-conic end (= the destination loiter run end + captureShift =
            // the deorbit point = the start of the first deorbit-transition segment, in the re-aimed display
            // frame). The map-presence segment-lookup clamp boundary, in the SAME frame as conicEnd and the
            // effective-segment lookup effUT, distinct from descentRecordedDeorbitUT (the LAST target-body segment
            // end / descent re-anchor). NaN keeps every non-descent unit byte-identical.
            double descentParkingConicEndUT = double.NaN;
            // The committed index of the member whose OWN segments classified Supported = the DESTINATION transfer
            // member (the one that loiters at the target and owns descentRun / seamUT). The loiter-gap predicate +
            // line-hold gate EXACTLY on this member so a ride-along (e.g. a launch-body-orbit probe in a
            // DIFFERENT/unshifted frame) never fires the clamp. -1 until the supported plan is captured; stays -1
            // on every non-re-aim / declined unit (keeping the predicate byte-identical-off).
            int transferMemberIndex = -1;
            // The renderer's FIRST deorbit-arc polyline leg startUT for the transfer member (UNSHIFTED, same
            // frame as descentRecordedDeorbitUT). Computed below by calling the SAME leg builder the map
            // Driver calls, so the C1 icon-ride gate engages exactly when that leg first draws. NaN keeps
            // every non-descent unit byte-identical.
            double descentFirstDeorbitLegStartUT = double.NaN;
            // The transfer member's recording id (the re-aim resolver's memberId), set ONLY when the
            // descent trigger engages: the S4 arrival re-stitch trigger offset is resolved per cycle by
            // reading the resolver's cached rotation for (this id, cycle)
            // (docs/dev/plans/reaim-s4-arrival-restitch.md). Null keeps the offset 0 (byte-identical)
            // on every non-descent unit.
            string transferMemberRecordingId = null;
            // Station meeting diagnostic (todo LOOPED-DOCK-LIVE-STATION, step 1): what today's
            // extraction did with a station, read-only. "skipped" = no extraction ran.
            string stationConstraintState = "skipped";
            uint emittedStationPid = 0;
            StationLockResult stationLock = default;
            StationLockResult laterDockLock = default;
            // What the departure turn reads of the extraction (step 7h): the mission's launch body and
            // its constraints. The transfer row of a moon launch names the planet.
            ConstraintExtraction departureExtraction = default;
            // M-MIS-8 FAIL CLOSED: with cross-tree partner-journey members aboard, the
            // periodicity extraction and the re-aim classifier only see the mission's OWN tree
            // (two trees = two launches, two pads, two constraint sets), so a phase-locked
            // anchor / zero-drift schedule / phasing knob / re-aimed transfer would be derived
            // from half the members. Skip the whole block and keep the faithful base anchor +
            // raw cadences; cross-tree phase-lock is future work (design note section 4).
            if (bodyInfo != null && foreignMembers > 0)
            {
                if (!SuppressLogging)
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} has " +
                        $"{foreignMembers} cross-tree partner-journey member(s); " +
                        "periodicity/re-aim fail closed to faithful (single-tree constraint " +
                        "extraction cannot span two launches)");
            }
            else if (bodyInfo != null)
            {
                // A supply route's destination (todo ROUTES-FINISH-1-0-6 C3): the extraction and the
                // lock consider that station alone. None for a trip without one and for every other
                // mission (today's rules).
                StationLockFocus routeFocus = trip?.DestinationFocus ?? StationLockFocus.None;
                ConstraintExtraction extraction = ExtractPeriodicityConstraints(
                    view, compRoots, committed, mission.ExcludedIntervalKeys, bodyInfo,
                    mission.SpanStartFloorUT, routeFocus, supersedes, mission.RouteHiddenRecordingIds);
                departureExtraction = extraction;
                stationConstraintState = ClassifyStationConstraintState(extraction, out emittedStationPid);
                // The lock is focused only when the extraction was: a cross-parent route keeps
                // today's extraction and lock, which the re-aim arrival hold reads.
                StationLockFocus lockFocus = extraction.RendezvousFocusApplied
                    ? routeFocus
                    : StationLockFocus.None;
                // Looped station dock step 3: lock the station constraint to the live station (or
                // add one from a foreign Dock branch point) when the live station still passes
                // the recorded meeting point. Runs in every build, logged or not, so the scene
                // drivers and the Missions window build the same unit. A station that does not
                // match leaves the extraction untouched.
                stationLock = StationPhaseLock.Apply(
                    ref extraction, tree, MissionMemberWindows.ComputeTimingMemberWindows(memberWindowByIndex, committed),
                    committed, bodyInfo, bodyInfo as IStationGeometrySource, lockFocus);
                StationLockMemo.Remember(mission.Id, stationLock);
                if (routeFocus.IsSet)
                    LogRouteDestinationLock(mission, tree, routeFocus, extraction, stationLock);
                // The origin half of the route station hold: a route that starts docked at an
                // orbital station reads that station against the orbit it was on at the recorded
                // undock, beside the destination lock and independent of it. Read only; changes no
                // timing (StationOriginLock).
                StationLockResult originLock = default;
                bool originRead = false;
                if (trip != null && trip.StartFocus.IsSet)
                {
                    originLock = StationOriginLock.Read(
                        trip, tree, bodyInfo as IStationGeometrySource);
                    originRead = true;
                    StationLockMemo.Remember(StationOriginLock.MemoKey(mission.Id), originLock);
                    StationLoopCancel.ObserveRouteBackingOrigin(mission, originLock, committed);
                }
                else
                {
                    // A route backing mission whose route no longer starts at an orbital station
                    // (re-trimmed to another start) drops its last origin reading, so no stale
                    // reading outlives the origin until the next load.
                    StationLoopCancel.ForgetRouteBackingOrigin(mission);
                    StationLockMemo.Forget(StationOriginLock.MemoKey(mission.Id));
                }
                if (!StationNextLock.FocusFor(mission, trip).IsSet)
                {
                    StationLoopCancel.ForgetRouteBackingNext(mission);
                    StationLockMemo.Forget(StationNextLock.MemoKey(mission.Id));
                }
                // Looped station dock step 6 (StationLoopCancel): the one station outside the
                // mission no longer passes the recorded meeting point (Gone / NotAnOrbit /
                // OtherBody / Moved), so the mission's loop is cancelled: no unit, no ghost,
                // nothing scheduled. Derived on every build (no save key, LoopPlayback untouched);
                // the loop comes back by itself when the station matches again. A route's backing
                // mission (the Logistics read side owns it) and a meeting recorded on the ground
                // are not cancelled here.
                if (StationLoopCancel.Observe(mission, stationLock, committed))
                {
                    if (!SuppressLogging)
                        ParsekLog.Verbose("Mission",
                            $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} station loop cancelled " +
                            $"(station={stationLock.Candidate.StationPid.ToString(CultureInfo.InvariantCulture)} " +
                            $"class={stationLock.Match.Class}); no unit");
                    LogStationMeeting(
                        mission, tree, memberWindowByIndex, committed, bodyInfo, stationConstraintState,
                        emittedStationPid, false, baseAnchorUT, spanStartUT, null, stationLock, readTrip, trip);
                    return false;
                }
                // Reference time for "the next window at or after the loop was enabled": the
                // loop-enable UT (LoopAnchorUT), so the snap is stable across frames (it does not
                // drift with the live clock). NaN anchor -> reference the span start (cycle-0 lands
                // on UT0 itself).
                double referenceUT = double.IsNaN(mission.LoopAnchorUT)
                    ? extraction.UT0
                    : mission.LoopAnchorUT;
                // Same first-play floor as baseAnchorUT: never snap to a faithful window before the
                // first play. NextWindow returns the smallest UT0 + k*P >= referenceUT, so clamping
                // the reference keeps the result a faithful window AND >= spanEndUT.
                referenceUT = Math.Max(referenceUT, firstPlayEndUT);
                solution = MissionPeriodicity.Solve(
                    extraction.Constraints, extraction.Support, extraction.UT0, referenceUT, bodyInfo);
                // The station ladder (lock plan section 4, step 2b): a supply route between two
                // orbiting stations whose destination is locked and whose start station reads
                // Match is timed by both stations, launch by launch. Ahead of the Solve gate:
                // Solve may collapse two stations on equal laps into one constraint, which the
                // ladder never does. Any other shape keeps the paths below.
                phaseLocked = TryApplyStationLadder(
                    routeFocus.IsSet, originRead, mission, trip, tree, extraction, originLock, stationLock,
                    memberWindowByIndex, committed, memberIndices, spanStartUT, spanEndUT,
                    referenceUT, bodyInfo, cadence, span, transitedBodyRotationMode, ref relaunchSchedule,
                    ref phaseAnchorUT, ref effectiveCadence, ref effectiveOverlapCadence, out laterDockLock)
                    || TryApplyStationOverhead(
                        mission, tree, extraction, stationLock, committed, memberIndices,
                        dockedCuts != null && dockedCuts.Count > 0, referenceUT, bodyInfo, cadence, span,
                        ref relaunchSchedule, ref phaseAnchorUT, ref effectiveCadence, ref effectiveOverlapCadence);
                if (!phaseLocked && SolveLocksPhase(solution))
                {
                    phaseAnchorUT = solution.NextWindowUT;
                    effectiveCadence = QuantizeCadenceToMultipleOfP(cadence, solution.P);
                    effectiveOverlapCadence = QuantizeCadenceToMultipleOfP(overlapCadence, solution.P);
                    phaseLocked = true;

                    // 7d. Zero-drift per-window reschedule (docs/dev/plans/zero-drift-reschedule.md):
                    //     for a DRIFTING multi-constraint incommensurate config, replace the fixed
                    //     cadence with a NON-UNIFORM schedule so each relaunch is independently within
                    //     tolerance instead of accumulating drift. The schedule anchors on the TIGHTEST
                    //     constraint (the pad) for the densest attainable cadence, then THROTTLES down to
                    //     the player's requested relaunch period (minSpacing) - the player picks how
                    //     often to launch, never faster than physics allows. TryBuildRelaunchSchedule
                    //     returns no schedule for single-constraint / tidal-collapse / unsupported
                    //     configs (they keep the fixed cadence above, byte-identical).
                    // minSpacing = the throttle = `cadence` (the player's requested relaunch period,
                    // already raised to at least the span and floored at MinCycleDuration). FLOORING AT
                    // THE SPAN is the non-overlap guarantee: the schedule places consecutive launches
                    // >= minSpacing apart, and minSpacing >= span, so EVERY interval is >= span. That
                    // makes a scheduled unit non-overlapping BY CONSTRUCTION (UnitMemberOverlaps false),
                    // independent of the MinIntervalSeconds probe - which only sampled the first few
                    // launches and could otherwise miss a later short gap (review S1). Auto throttles to
                    // one mission instance per span (faithful windows >= span apart); an explicit period
                    // launches no more often than that. The realistic faithful gap (days for an
                    // inter-body mission) is >> span, so this floor only bites a pathological short-gap
                    // config (where it correctly merges to one-at-a-time single-instance playback).
                    // A locked station that is the only constraint (an orbit start that meets one
                    // station) builds the lone-station schedule, timed to the station alone (owner
                    // ruling Q6), except on a supply route's backing mission (ShouldBuildLoneStationSchedule).
                    bool loneStation = DecideLoneStationSchedule(mission, tree, stationLock, extraction.Constraints);
                    // Docked time on the ground is left out of every launch, so the
                    // throttle and the floor read the played run. The lone-station schedule takes no
                    // cuts and plays the recorded run, so it is spaced for that one.
                    MissionRelaunchSchedule.StayCuts stayCuts = loneStation ? null : ResolveScheduleStayCuts(
                        dockedCuts, leadCuts, extraction, spanStartUT, spanEndUT);
                    double playedSpan = PlayedSpan(stayCuts, span);
                    double minSpacing = ScheduleSpacing(mission, stayCuts, cadence);
                    // M4b phasing-loiter knob (docs/dev/plans/mission-loiter-knob.md): builder-side
                    // engagement rules 2 and 5 (a phasing run exists on the owner's own segments
                    // before the rendezvous/SOI guard; the extraction UT0 coincides with the span
                    // start). Rules 3/4 (anchor placement, shiftable partition) are checked inside
                    // TryBuildRelaunchSchedule on the same effective constraint list the schedule
                    // uses. A null input simply builds the schedule exactly as before (fail closed).
                    PhasingKnobInput knobInput = BuildPhasingKnobInput(
                        committed, memberIndices, ownerIndex, extraction, spanStartUT, spanEndUT,
                        bodyInfo, mission.Name);
                    // A station-locked schedule keeps the launches the last build resolved while
                    // they are still admissible under this build's reading (StationLaunchCommitment).
                    if (MissionPeriodicity.TryBuildRelaunchSchedule(
                            extraction.Constraints, extraction.Support, extraction.UT0, referenceUT,
                            bodyInfo, out MissionRelaunchSchedule sched, minSpacing,
                            extraction.LaunchBodyName, transitedBodyRotationMode, knobInput,
                            StationLaunchCommitment.For(mission.Id, minSpacing), loneStation,
                            stayCuts: stayCuts))
                    {
                        if (sched.IsStationLocked)
                            StationLaunchCommitment.Publish(mission.Id, minSpacing, sched.ResolvedStationLaunches);
                        LogLoneStationSchedule(mission, tree, stationLock, extraction.Constraints, sched);
                        // minSpacing >= span guarantees sched.MinIntervalSeconds >= span; this gate is a
                        // defensive belt-and-suspenders that always passes for a built schedule.
                        if (sched.IsPendingNoLaunch)
                        {
                            // Station-locked with no admissible launch in the look-ahead window:
                            // "no launch scheduled yet". The unit parks (the schedule resolves no
                            // active launch) and the schedule scans on as time moves.
                            relaunchSchedule = sched;
                            phaseAnchorUT = sched.NoLaunchScannedUntilUT;
                            effectiveCadence = Math.Max(span, cadence);
                            effectiveOverlapCadence = effectiveCadence;
                            if (!SuppressLogging)
                                ParsekLog.Info("Mission",
                                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} station-locked: " +
                                    "no launch scheduled yet (no admissible window up to UT " +
                                    sched.NoLaunchScannedUntilUT.ToString("F0", CultureInfo.InvariantCulture) +
                                    "); the schedule scans on as time moves");
                        }
                        else if (sched.IsStationLocked || sched.MinIntervalSeconds >= playedSpan)
                        {
                            relaunchSchedule = sched;
                            phaseAnchorUT = sched.FirstLaunchUT;             // L_0 (>= the first-play floor)
                            // A station-locked schedule may hold a single launch (its next one still
                            // pending), whose probe measured no gap: NaN-safe max.
                            effectiveCadence = double.IsNaN(sched.MinIntervalSeconds)
                                ? Math.Max(span, cadence)
                                : Math.Max(span, sched.MinIntervalSeconds);
                            effectiveOverlapCadence = effectiveCadence;       // >= span -> never overlaps
                        }
                        else
                        {
                            scheduleRejectedForOverlap = true;                // (unreachable with the span floor)
                        }
                    }
                }

                // 7e. Re-aim (cross-parent interplanetary): the faithful path reports cross-parent
                //      targets UnsupportedCrossParent (their faithful celestial geometry recurs on the
                //      order of ~1000 Kerbin years - useless for logistics), so phaseLocked stays
                //      false. When that happens, try the re-aim model: classify the recorded SOI chain
                //      as a single-hop interplanetary transfer and, if eligible, REPLACE the recorded
                //      heliocentric geometry with a per-window re-aimed transfer that relaunches every
                //      SYNODIC window (~2 Kerbin years for Kerbin->Duna). The classifier + planner both
                //      fail closed: a same-parent target, a missing heliocentric leg, a multi-hop chain,
                //      or degenerate geometry all leave the mission on today's faithful path (the raw
                //      cadence above), never half-applied. Only the per-window transfer ORIENTATION
                //      varies between windows; the Hohmann tof (hence the recorded span) is constant.
                if (!phaseLocked)
                {
                    bool keepFirstLeg = KeepsFirstLeg(
                        mission, structure, committed, bodyInfo, memberIndices, memberWindowByIndex,
                        transitedBodyRotationMode, forceFaithful, spanStartUT, spanEndUT, referenceUT, extraction,
                        departureExtraction, span, tree, trip, fallMembers,
                        phaseAnchorUT, effectiveCadence, effectiveOverlapCadence);
                    bool roomToWait = !LandsWithoutWaiting(
                        mission, structure, committed, bodyInfo, memberIndices, memberWindowByIndex,
                        transitedBodyRotationMode, forceFaithful, keepFirstLeg, spanStartUT, spanEndUT, referenceUT,
                        extraction, span, tree, trip, fallMembers, phaseAnchorUT, effectiveCadence, effectiveOverlapCadence);
                    ApplyReaim(
                        mission, structure, committed, bodyInfo, memberIndices, memberWindowByIndex,
                        transitedBodyRotationMode, forceFaithful, keepFirstLeg, roomToWait,
                        spanStartUT, spanEndUT, referenceUT, extraction, span, tree, trip, fallMembers,
                        ref phaseAnchorUT, ref effectiveCadence, ref effectiveOverlapCadence,
                        ref relaunchSchedule, ref reaimPlan, ref reaimSchedule, ref loiterCuts,
                        ref arrivalHold, ref retimedForUT, ref launchHoldEngaged, ref launchHoldRotationPeriod,
                        ref launchHoldSoiExitUT, ref descentMemberIndices, ref descentRecordedDeorbitUT,
                        ref descentEndUT, ref descentRotationPeriod, ref descentLoiterPeriod,
                        ref descentCaptureShift, ref descentParkingConicEndUT, ref transferMemberIndex,
                        ref descentFirstDeorbitLegStartUT, ref transferMemberRecordingId,
                        ref unreservedCadenceSeconds, ref unreservedPhaseAnchorUT);
                }
            }

            // 7e-ii. The docked time left out of the loop, a supply route's or a mission's own: the
            //        timing above is final, so the unit is known to be flat or not. None changes nothing.
            ApplyStayCuts(
                mission, dockedCuts, leadCuts, autoLoopIntervalSeconds, reaimPlan.HasValue || reaimSchedule.HasValue, spanStartUT, spanEndUT,
                relaunchSchedule, phaseLocked, solution.P,
                ref loiterCuts, ref phaseAnchorUT, ref effectiveCadence, ref effectiveOverlapCadence);

            // M4c arrival-amber transition (set/clear once per change): evaluated on EVERY build,
            // not just inside the re-aim branch, so the amber also CLEARS when re-aim disengages,
            // the station vanishes, or the dual constraint resolves (arrivalHold defaults to None
            // with a null AmberReason on all those paths).
            LogArrivalAmberTransition(tree.Id, mission.Name, arrivalHold.AmberReason);

            // 7f. Loop seam markers (design 7.3): the member windows are FINAL here, which is the
            //     whole reason the computation sits at this point - R2 asks whether a partner is a
            //     member, R3 asks whether a member's window ENDS at a dock, and both questions are
            //     only answerable once the trims and any partner-journey merge have landed. Null
            //     graph (KSC / Tracking Station / the Missions-window mirror / every existing test)
            //     -> null SeamMarkers -> today's silent seams everywhere.
            IReadOnlyList<GhostPlaybackLogic.LoopSeamMarker> seamMarkers = null;
            if (dockGraph != null)
            {
                bool prevSeamSuppress = LoopSeamMarkerBuilder.SuppressLogging;
                LoopSeamMarkerBuilder.SuppressLogging = SuppressLogging;
                try
                {
                    List<GhostPlaybackLogic.LoopSeamMarker> built = LoopSeamMarkerBuilder.Build(
                        dockGraph, tree.Id, memberWindowByIndex, indexById,
                        treeId => ResolveMissionNameForTree(allMissions, treeId),
                        out int _, out int _);
                    if (built.Count > 0)
                        seamMarkers = built;
                }
                finally
                {
                    LoopSeamMarkerBuilder.SuppressLogging = prevSeamSuppress;
                }
            }

            // 7g. Station approach (looped station dock step 5, LoopStationAnchor): the docking
            //     member of a station-locked mission is drawn against the live station. Built only
            //     on a station-locked schedule; null keeps every other unit byte-identical.
            LoopStationApproachPlan stationApproach = null;
            if (relaunchSchedule != null && relaunchSchedule.IsStationLocked)
            {
                stationApproach = StationApproachPlanBuilder.TryBuild(
                    stationLock, tree, memberWindowByIndex, committed, relaunchSchedule,
                    out string approachReason);
                if (!SuppressLogging)
                {
                    if (stationApproach != null)
                        ParsekLog.Info(LoopStationAnchor.Tag,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} station approach plan: " +
                            stationApproach.Describe());
                    else
                        ParsekLog.Info(LoopStationAnchor.Tag,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} no station approach: " +
                            (approachReason ?? "?"));
                }
                stationApproach = AddLaterApproach(
                    stationApproach, laterDockLock, mission, tree, memberWindowByIndex, committed);
            }

            // 7h. Departure turn (OrbitDepartureTurn): decided after ApplyReaim has settled every
            //     arrival hold, so no hold-room check reads a launch hold this turn would switch on.
            if (reaimPlan.HasValue)
                reaimPlan = StampDepartureTurn(
                    mission, tree, trip, committed, memberIndices, departureExtraction, bodyInfo, reaimPlan.Value,
                    transferMemberIndex, spanStartUT, spanEndUT, phaseAnchorUT, fallMembers, reaimSchedule,
                    launchHoldEngaged);
            EngageMoonTurn(
                mission.Name, committed, transferMemberIndex, reaimPlan, ref reaimSchedule, ref phaseAnchorUT);

            // 8. Build the unit (carrying the per-member trimmed render windows + the optional
            //    zero-drift schedule; null schedule => the existing uniform-cadence span clock; the
            //    optional re-aim plan + synodic schedule drive the flight engine's per-window transfer
            //    substitution).
            memberArray = memberIndices.ToArray();
            Dictionary<int, HashSet<uint>> memberHiddenPartPids =
                ResolveMemberHiddenPartPids(mission, indexById, memberArray);
            // The transfer member's recorded segments ride the unit so the S4 site-align offset can
            // build its window's answer on demand (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE). The same
            // list the flight render and the map hand the resolver, so they share one entry.
            IReadOnlyList<OrbitSegment> transferMemberSegments =
                transferMemberRecordingId != null
                && transferMemberIndex >= 0 && transferMemberIndex < committed.Count
                && committed[transferMemberIndex] != null
                && committed[transferMemberIndex].RecordingId == transferMemberRecordingId
                    ? committed[transferMemberIndex].OrbitSegments
                    : null;
            // Each member's re-aim cache token (eligibility + plan digest), computed once here so every
            // reader of this unit (flight, map, span clock, route clock, render manifest) reads the
            // same token in O(1); a rebuild (the committed set or the missions changed) computes fresh
            // ones (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE).
            reaimPlan = StampLaterPieceDigests(committed, reaimPlan, reaimSchedule);
            Dictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys =
                BuildReaimMemberKeys(committed, memberArray, reaimPlan, reaimSchedule);
            Recording laterPieceTransfer = ResolveLaterPieceTransfer(committed, transferMemberIndex, reaimPlan);
            bool unturnedLaunchIsAligned = EngageDepartureTurnClock(
                reaimPlan, bodyInfo, ref launchHoldEngaged, ref launchHoldRotationPeriod, ref launchHoldSoiExitUT);
            unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex, memberArray, spanStartUT, spanEndUT, effectiveCadence, phaseAnchorUT,
                effectiveOverlapCadence, memberWindowByIndex, relaunchSchedule, reaimPlan, reaimSchedule,
                loiterCuts, arrivalHold.HoldSeconds, arrivalHold.HoldAtUT,
                arrivalHold.AlignPeriodSeconds, arrivalHold.AmberReason,
                launchHoldRotationPeriod, launchHoldEngaged, launchHoldSoiExitUT,
                descentMemberIndices, descentRecordedDeorbitUT, descentEndUT,
                descentRotationPeriod, descentLoiterPeriod, descentCaptureShift,
                descentParkingConicEndUT, transferMemberIndex, descentFirstDeorbitLegStartUT,
                arrivalHold.IsJointHold ? arrivalHold.JointSecondaryPeriodSeconds : double.NaN,
                arrivalHold.IsJointHold ? arrivalHold.JointSecondaryToleranceSeconds : double.NaN,
                arrivalHold.IsJointHold ? arrivalHold.JointMaxWholeHoldPeriods : 0,
                transferMemberRecordingId,
                seamMarkers,
                renderSpanEndUT,
                stationApproach,
                memberHiddenPartPids,
                transferMemberSegments,
                reaimMemberKeys,
                unreservedCadenceSeconds,
                unreservedPhaseAnchorUT,
                // Only a unit that turns its landing or its launch carries one (every clock reader
                // forwards it); a null source keeps every hold, launch advance and countdown as it was.
                arrivalTurnSource: BuildWindowTurnSource(
                    committed, transferMemberIndex, reaimPlan, reaimSchedule, reaimMemberKeys,
                    unturnedLaunchIsAligned),
                // Only an engaged parking-path descent unit carries one: its trigger and loiter
                // clamps read each window's applied capture shift (W1 landings PR A3).
                descentCaptureShiftSource: BuildDescentCaptureShiftSource(
                    mission.Name, committed, transferMemberIndex, descentMemberIndices,
                    descentCaptureShift, reaimPlan, reaimSchedule, reaimMemberKeys),
                // The transfer member every switched-on later piece turns with (W1 step E2).
                laterPieceTransferRecordingId: laterPieceTransfer?.RecordingId,
                laterPieceTransferSegments: laterPieceTransfer?.OrbitSegments,
                launchCutShiftEndUT: ResolveLaunchCutShiftEnd(
                    mission, committed, memberIndices, reaimPlan, relaunchSchedule, loiterCuts),
                launchSideTurnOf: LaunchSideTurnOf(reaimPlan, reaimSchedule, bodyInfo),
                arrivalOrbitTurnOf: ArrivalOrbitTurnOf(
                    committed, transferMemberIndex, reaimPlan, reaimSchedule, reaimMemberKeys, bodyInfo),
                launchOrbitTurnOf: LaunchOrbitTurnOf(
                    committed, transferMemberIndex, reaimPlan, reaimSchedule, reaimMemberKeys, bodyInfo),
                launchSideMemberIndices: SelectLaunchSideMembers(
                    committed, memberIndices, descentMemberIndices, reaimPlan, bodyInfo),
                arrivalCutShift: ResolveArrivalCutShift(
                    mission, committed, memberIndices, reaimPlan, loiterCuts, arrivalHold,
                    descentMemberIndices != null, bodyInfo, retimedForUT));

            LogMissionUnitSummary(
                mission, tree, memberArray, skippedNotCommitted, spanStartUT, spanEndUT, span,
                effectiveCadence, effectiveOverlapCadence, ownerIndex, relaunchSchedule, phaseAnchorUT,
                phaseLocked, scheduleRejectedForOverlap, baseAnchorUT, solution, cadence, bodyInfo,
                foreignMembers, renderSpanEndUT, fallMembers);

            LogStationMeeting(
                mission, tree, memberWindowByIndex, committed, bodyInfo, stationConstraintState,
                emittedStationPid, phaseLocked, phaseAnchorUT, spanStartUT, relaunchSchedule,
                stationLock, readTrip, trip);

            return true;
        }

        /// <summary>
        /// The members of a descent-trigger unit that the landing leaves on screen
        /// (<see cref="GhostPlaybackLogic.LoopUnit.LaunchSideMemberIndices"/>): all their data lies at the
        /// launch body or its moons, and no descent-set member is the same vessel. A member with any data
        /// elsewhere (coasting to the destination, or already there) is left out: its later row can be in the
        /// descent set, also under another vessel's identity after a dock. Null when there is none. Pure.
        /// </summary>
        internal static int[] SelectLaunchSideMembers(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, int[] descentMemberIndices,
            ReaimMissionPlan? plan, IBodyInfo bodyInfo)
        {
            if (descentMemberIndices == null || descentMemberIndices.Length == 0 || !plan.HasValue
                || committed == null || memberIndices == null || string.IsNullOrEmpty(plan.Value.LaunchBody))
                return null;
            string launch = plan.Value.LaunchBody;
            List<int> kept = null;
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int idx = memberIndices[m];
                Recording rec = idx >= 0 && idx < committed.Count ? committed[idx] : null;
                if (rec == null || Array.IndexOf(descentMemberIndices, idx) >= 0
                    || Parsek.Reaim.OrbitArrivalTurn.AnyBodyAfter(rec, double.NegativeInfinity,
                        b => !string.Equals(b, launch, StringComparison.Ordinal)
                            && !Parsek.Reaim.OrbitArrivalTurn.IsMoonOf(b, launch, bodyInfo.ReferenceBodyName)))
                    continue;
                bool sameShipLands = false;
                for (int d = 0; d < descentMemberIndices.Length && !sameShipLands; d++)
                    sameShipLands = descentMemberIndices[d] >= 0 && descentMemberIndices[d] < committed.Count
                        && VesselLaunchIdentity.RecordingsShareVesselIdentity(rec, committed[descentMemberIndices[d]]);
                if (!sameShipLands)
                    (kept ?? (kept = new List<int>())).Add(idx);
            }
            return kept?.ToArray();
        }

        /// <summary>
        /// Where the loiter cut's body-fixed shift at the launch planet ends
        /// (<see cref="GhostPlaybackLogic.DecideLaunchCutShiftEndUT"/>), NaN on a unit that is not a
        /// re-aimed loop. One Info line per build of a unit that cuts its launch parking orbit.
        /// </summary>
        private static double ResolveLaunchCutShiftEnd(
            Mission mission, IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices,
            ReaimMissionPlan? plan, MissionRelaunchSchedule relaunchSchedule,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts)
        {
            if (!plan.HasValue || relaunchSchedule != null)
                return double.NaN;
            double end = GhostPlaybackLogic.DecideLaunchCutShiftEndUT(
                cuts, plan.Value.RecordedSoiExitUT, committed, memberIndices,
                out double removed, out string reason);
            if (removed > 0.0 && !SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{mission.Name}' launch parking orbit cut by " +
                    removed.ToString("F1", CultureInfo.InvariantCulture) + "s: recorded samples after it " +
                    (reason == null
                        ? "shifted to stay on their orbit until soiExit="
                            + end.ToString("F1", CultureInfo.InvariantCulture)
                        : "drawn as before (" + reason + ")"));
            return end;
        }

        /// <summary>
        /// The shift of a re-aimed landing's samples before the cut of its parking orbit at the target
        /// (<see cref="GhostPlaybackLogic.DecideArrivalCutShift"/>), null on every other unit. One Info line per
        /// build of a unit that cuts a parking orbit there.
        /// </summary>
        private static ArrivalCutShift ResolveArrivalCutShift(
            Mission mission, IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices,
            ReaimMissionPlan? plan, IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts,
            in ArrivalHoldPlanner.ArrivalHoldResult hold, bool descentTrigger, IBodyInfo bodyInfo,
            double retimedForUT)
        {
            if (!plan.HasValue || bodyInfo == null)
                return null;
            string target = plan.Value.TargetBody;
            bool holdsForTheGround = hold.Applied && !hold.IsStationHold && !hold.IsJointHold && !hold.IsConfigHold
                && hold.AlignPeriodSeconds == bodyInfo.RotationPeriod(target);
            ArrivalCutShift shift = GhostPlaybackLogic.DecideArrivalCutShift(
                cuts, plan.Value.RecordedArrivalUT, target, descentTrigger, holdsForTheGround, committed,
                memberIndices, bodyInfo.ReferenceBodyName, out double removed, out string reason, retimedForUT);
            if (removed > 0.0 && !SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{mission.Name}' target parking orbit cut by " +
                    removed.ToString("F1", CultureInfo.InvariantCulture) + "s: recorded samples before it " +
                    (reason == null
                        ? "shifted to stay on their orbit from arrival="
                            + shift.StartUT.ToString("F1", CultureInfo.InvariantCulture)
                        : "drawn as before (" + reason + ")"));
            return shift;
        }

        /// <summary>
        /// The departure turn's unit decision (OrbitDepartureTurn.DecideEligibility, plan
        /// plan-reaim-departure-restitch.md section 6) stamped on <paramref name="plan"/>, with one
        /// Info line per build naming the first failing reason. Pure apart from the log.
        /// </summary>
        private static ReaimMissionPlan StampDepartureTurn(
            Mission mission, RecordingTree tree, MissionTrip trip, IReadOnlyList<Recording> committed, List<int> memberIndices,
            in ConstraintExtraction extraction, IBodyInfo bodyInfo, ReaimMissionPlan plan, int transferMemberIndex,
            double spanStartUT, double spanEndUT, double phaseAnchorUT, int fallMembers,
            ReaimWindowPlanner.ReaimWindowSchedule? schedule, bool launchHoldEngaged)
        {
            plan = DecideDepartureTurn(
                mission, tree, trip, committed, memberIndices, extraction, bodyInfo, plan, transferMemberIndex,
                spanStartUT, spanEndUT, fallMembers, schedule,
                out Parsek.Reaim.OrbitDepartureTurn.EligibilityInputs inputs, out string detail);
            plan.DepartureTurnNoRoomBeforeFirst = plan.DepartureTurnEligible && !TurnsInPlace(plan)
                && !Parsek.Reaim.OrbitDepartureTurn.FirstCopyHasRoom(phaseAnchorUT, spanEndUT, inputs.LaunchDaySeconds);
            plan.DepartureTurnLaunchOffsetSeconds = launchHoldEngaged ? phaseAnchorUT - spanStartUT : double.NaN;
            plan.DepartureTurnHoldUT = double.NaN;
            string noWait = null;
            if ((plan.DepartureTurnEligible && !TurnsInPlace(plan)) || launchHoldEngaged)
                plan.DepartureTurnHoldUT = Parsek.Reaim.OrbitDepartureTurn.LaunchHoldUT(inputs, out noWait);
            string wait = !double.IsNaN(plan.DepartureTurnHoldUT)
                ? ", waits " + (plan.RecordedSoiExitUT - plan.DepartureTurnHoldUT)
                    .ToString("F1", CultureInfo.InvariantCulture) + "s before the exit"
                : launchHoldEngaged ? $", waits on the exit reason={Parsek.Reaim.OrbitDepartureTurn.ReasonNoCoastBeforeExit}" +
                    (noWait != null ? $" at={noWait}" : "")
                : "";
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{mission.Name}' departure turn " +
                    (plan.DepartureTurnEligible
                        ? $"ELIGIBLE ({plan.LaunchBody}->{plan.TargetBody})" +
                          (plan.DepartureTurnNoRoomBeforeFirst
                              ? $", window 0 keeps today's departure reason={Parsek.Reaim.OrbitDepartureTurn.ReasonNoRoomBeforeFirst}"
                              : "") +
                          ", launch pieces=" +
                          plan.LaunchPieces.TurnedIds.Length.ToString(CultureInfo.InvariantCulture) +
                          (plan.LaunchPieces.TurnedIds.Length > 0
                              ? $" [{string.Join(",", plan.LaunchPieces.TurnedIds)}]" : "") +
                          wait + (TurnsInPlace(plan) ? ", turns where it stands" : "") + $" switch={(Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn ? "on" : "off")}"
                        : $"not eligible reason={plan.DepartureTurnDecline}" +
                          (detail != null ? $" at={detail}" : "") +
                          $" ({plan.LaunchBody}->{plan.TargetBody}): today's departure look" + wait));
            return plan;
        }

        /// <summary>
        /// Whether the unit's departures may turn, and the launch pieces that turn with them, on
        /// <paramref name="plan"/>. Reads recorded data only, so it can be asked before the clock is
        /// settled (<see cref="TryFlyTrueWindows"/>). Pure.
        /// </summary>
        private static ReaimMissionPlan DecideDepartureTurn(
            Mission mission, RecordingTree tree, MissionTrip trip, IReadOnlyList<Recording> committed, List<int> memberIndices,
            in ConstraintExtraction extraction, IBodyInfo bodyInfo, ReaimMissionPlan plan, int transferMemberIndex,
            double spanStartUT, double spanEndUT, int fallMembers, ReaimWindowPlanner.ReaimWindowSchedule? schedule,
            out Parsek.Reaim.OrbitDepartureTurn.EligibilityInputs inputs, out string detail)
        {
            var members = new List<Recording>(memberIndices.Count);
            for (int m = 0; m < memberIndices.Count; m++)
                if (memberIndices[m] >= 0 && memberIndices[m] < committed.Count && committed[memberIndices[m]] != null)
                    members.Add(committed[memberIndices[m]]);
            List<Recording> riders = CollectLoopRiders(committed, memberIndices, tree);
            bool falls = fallMembers > 0;
            for (int r = 0; r < riders.Count && !falls; r++)
                falls = GhostPlaybackLogic.HasPredictedDataPast(riders[r], spanEndUT + LoopTiming.BoundaryEpsilon);
            bool station = trip != null && trip.StartFocus.IsSet;
            for (int c = 0; extraction.Constraints != null && c < extraction.Constraints.Count && !station; c++)
                station = extraction.Constraints[c].Kind == ConstraintKind.VesselOrbital
                    && string.Equals(extraction.Constraints[c].BodyName, plan.LaunchBody, StringComparison.Ordinal);
            // The set the playback's loop turn-back reads (GhostPlaybackLogic.CollectLoopReplayedSet).
            var coupled = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording r in members)
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled);
            foreach (Recording r in riders)
                if (Parsek.Reaim.OrbitArrivalTurn.RidesUnitClock(r, memberIndices))
                    GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled);
            inputs = new Parsek.Reaim.OrbitDepartureTurn.EligibilityInputs
            {
                LaunchBody = plan.LaunchBody,
                MissionLaunchBody = extraction.LaunchBodyName,
                CommonAncestor = plan.CommonAncestor,
                RecordedSoiExitUT = plan.RecordedSoiExitUT,
                RecordedArrivalUT = plan.RecordedArrivalUT,
                SpanStartUT = spanStartUT,
                DepartedFromHeliocentricPark = plan.DepartedFromHeliocentricPark,
                LaunchDaySeconds = bodyInfo.RotationPeriod(plan.LaunchBody),
                HasLaunchStation = station,
                LaunchOrbitOnly = !coupled.Contains(plan.LaunchBody ?? ""),
                KeepsFirstLeg = plan.KeptLeg != null,
                FallsPastSpan = falls,
                TransferMember = transferMemberIndex >= 0 && transferMemberIndex < committed.Count
                    ? committed[transferMemberIndex] : null,
                Members = members,
                LoopRiders = riders,
                MemberIndices = memberIndices,
                BranchPoints = tree.BranchPoints,
                ReferenceBodyOf = b => bodyInfo.ReferenceBodyName(b),
            };
            plan.DepartureTurnDecline = Parsek.Reaim.OrbitDepartureTurn.DecideEligibility(inputs, out detail);
            if (plan.DepartureTurnDecline == null)
            {
                ReaimMissionPlan p = plan;
                LaterPieceSet arrival = plan.LaterPieces;
                plan.LaunchPieces = Parsek.Reaim.OrbitDepartureTurn.IdentifyLaunchPieces(
                    inputs, committed,
                    r => schedule.HasValue && Parsek.Reaim.ReaimMemberKey.Compute(
                        r.RecordingId, r.OrbitSegments, p, schedule.Value).Eligible,
                    id => (arrival != null && Array.IndexOf(arrival.TurnedIds, id) >= 0)
                        || (p.LandingTurnRiderIds != null && Array.IndexOf(p.LandingTurnRiderIds, id) >= 0));
                plan.DepartureTurnDecline = plan.LaunchPieces.Decline;
                detail = plan.LaunchPieces.DeclinedPieceId;
            }
            plan.DepartureTurnEligible = plan.DepartureTurnDecline == null;
            plan.DepartureTurnInPlace = plan.DepartureTurnEligible && inputs.LaunchOrbitOnly;
            if (schedule.HasValue && schedule.Value.MoonLaunch != null)
                StampMoonTurn(mission.Name, inputs, committed, schedule.Value, coupled, ref plan);
            return plan;
        }

        /// <summary>
        /// Settles the launch side of the clock: where the unit waits its early launches out
        /// (<see cref="Parsek.Reaim.OrbitDepartureTurn.LaunchHoldUT"/>, the exit when it has no orbit to
        /// wait on), and switches the launch hold on for a pad-snapped unit whose launches may turn
        /// (plan-reaim-departure-restitch.md section 3, trap 2): the snap left it off because a whole
        /// number of launch-planet days needs no early launch, but a turned window does. Runs after
        /// every hold-room check, which must read the hold as the snap left it: counting a launch day
        /// there would cost a tight unit its arrival hold. Returns true when the unit is pad-snapped,
        /// so a window with no turn launches at its nominal start exactly
        /// (<see cref="GhostPlaybackLogic.ArrivalTurnSource.UnturnedLaunchIsAligned"/>). Changes
        /// nothing for a unit that neither holds nor may turn, or while the switch is off. A unit that turns
        /// where it stands needs no hold, but one an older loop's clock already holds waits before the exit
        /// like any other: at the exit the Sun leg is drawn. Pure.
        /// </summary>
        private static bool EngageDepartureTurnClock(
            ReaimMissionPlan? reaimPlan, IBodyInfo bodyInfo,
            ref bool launchHoldEngaged, ref double launchHoldRotationPeriod, ref double launchHoldSoiExitUT)
        {
            if (!Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn || !reaimPlan.HasValue
                || !(launchHoldEngaged || reaimPlan.Value.DepartureTurnEligible)
                || (TurnsInPlace(reaimPlan.Value) && !launchHoldEngaged))
                return false;
            ReaimMissionPlan plan = reaimPlan.Value;
            launchHoldSoiExitUT = double.IsNaN(plan.DepartureTurnHoldUT)
                ? plan.RecordedSoiExitUT : plan.DepartureTurnHoldUT;
            if (launchHoldEngaged)
                return false;
            launchHoldEngaged = true;
            launchHoldRotationPeriod = bodyInfo.RotationPeriod(plan.LaunchBody);
            return true;
        }

        // The end UT of each loiter cut, the form the landing-rider rule reads (null: no cut).
        private static double[] LoiterCutEndUTs(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts)
        {
            if (cuts == null || cuts.Count == 0)
                return null;
            var ends = new double[cuts.Count];
            for (int c = 0; c < cuts.Count; c++)
                ends[c] = cuts[c].EndUT;
            return ends;
        }

        /// <summary>
        /// The landing room reserve of a re-aim unit (W1 landings PR M, owner ruling 2026-12-19;
        /// <see cref="ReaimWindowPlanner.ReserveLandingHoldRoom"/>). Applies only when the
        /// destination takes the single-period rotation hold
        /// (<see cref="ArrivalHoldPlanner.TakesLandingRotationHold"/>); orbit-only, station, joint,
        /// moon configuration and Drop arrivals keep today's cadence untouched. When the reserve
        /// raises the cadence it writes the reserved cadence into the schedule, re-runs pad alignment
        /// (which declines, the cadence no longer being the synodic period, so the launch hold
        /// engages after it) and hands back today's unreserved cadence and phase anchor; otherwise
        /// it changes nothing and leaves both NaN. One Info line when a cadence is raised, one when
        /// no multiple up to the bound fits (today's cadence and look kept). Pure apart from the log.
        /// </summary>
        /// <summary>
        /// The window turn source of a landing-turn unit (W1 landings PR E1), and of a departure-turn
        /// unit while <see cref="Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn"/>: the transfer
        /// member's id, recorded segments and re-aim cache key, answering each window's angle from
        /// that window's ONE cached entry (<see cref="Parsek.Reaim.ReaimPlaybackResolver.TryGetWindowDecision"/>,
        /// the entry the flight render and the map draw the turned arrival from), so the drawn turn
        /// and the clock's extra wait never disagree. A declined, faithful or failed window answers
        /// 0 (today's hold, today's launch). Each end answers only for a unit that turns it: a
        /// launch-only unit's arrival answer stays 0, because an orbit arrival is turned in the
        /// drawing and its clock waits for nothing. Null for every other unit, so its clock is
        /// byte-identical. Pure apart from the resolver's cache.
        /// </summary>
        internal static GhostPlaybackLogic.ArrivalTurnSource BuildWindowTurnSource(
            IReadOnlyList<Recording> committed,
            int transferMemberIndex,
            ReaimMissionPlan? reaimPlan,
            ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
            Dictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys,
            bool unturnedLaunchIsAligned = false)
        {
            if (!reaimPlan.HasValue || !reaimSchedule.HasValue)
                return null;
            bool landing = Parsek.Reaim.ReaimPlaybackResolver.ShouldSolveLandingTurn(reaimPlan.Value);
            bool launch = Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn && reaimPlan.Value.DepartureTurnEligible
                && !TurnsInPlace(reaimPlan.Value);
            if (!landing && !launch)
                return null;
            Func<long, Parsek.Reaim.ReaimPlaybackResolver.WindowDecision> Decision = WindowDecisionOf(
                committed, transferMemberIndex, reaimPlan, reaimSchedule, reaimMemberKeys,
                out Parsek.Reaim.ReaimMemberKey key);
            if (Decision == null)
                return null;
            ReaimMissionPlan plan = reaimPlan.Value;
            string memberId = committed[transferMemberIndex].RecordingId;
            IReadOnlyList<OrbitSegment> segments = committed[transferMemberIndex].OrbitSegments;
            return new GhostPlaybackLogic.ArrivalTurnSource(memberId, segments, key,
                landing ? LandingTurnAnswer(plan.LandingHold, Decision) : null,
                targetBody: landing ? plan.TargetBody : null,
                turnedRiderIds: landing ? plan.LandingTurnRiderIds : null,
                launchTurnDegreesForWindow: launch
                    ? window => Decision(window).DepartureTurnDeg : (Func<long, double>)null,
                unturnedLaunchIsAligned: unturnedLaunchIsAligned,
                arrivesLaterSecondsForWindow: landing
                    ? window => Decision(window).ArrivesLaterSeconds : (Func<long, double>)null);
        }

        /// <summary>The transfer member's window decisions, a default one for a window that is not re-aimed;
        /// null (no such unit) without a re-aim plan or an eligible transfer member.</summary>
        private static Func<long, Parsek.Reaim.ReaimPlaybackResolver.WindowDecision> WindowDecisionOf(
            IReadOnlyList<Recording> committed, int transferMemberIndex,
            ReaimMissionPlan? reaimPlan, ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
            Dictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys, out Parsek.Reaim.ReaimMemberKey memberKey)
        {
            memberKey = default(Parsek.Reaim.ReaimMemberKey);
            if (!reaimPlan.HasValue || !reaimSchedule.HasValue
                || committed == null || transferMemberIndex < 0 || transferMemberIndex >= committed.Count)
                return null;
            Recording tm = committed[transferMemberIndex];
            if (tm == null || string.IsNullOrEmpty(tm.RecordingId) || reaimMemberKeys == null
                || !reaimMemberKeys.TryGetValue(tm.RecordingId, out Parsek.Reaim.ReaimMemberKey key)
                || !key.Eligible)
                return null;
            memberKey = key;
            IReadOnlyList<OrbitSegment> segments = tm.OrbitSegments;
            ReaimMissionPlan plan = reaimPlan.Value;
            ReaimWindowPlanner.ReaimWindowSchedule schedule = reaimSchedule.Value;
            return window => Parsek.Reaim.ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                        key, segments, plan, schedule, window,
                        out Parsek.Reaim.ReaimPlaybackResolver.WindowDecision decision)
                    && decision.Reaimed
                    ? decision
                    : default(Parsek.Reaim.ReaimPlaybackResolver.WindowDecision);
        }

        /// <summary>
        /// The turn each window of a flight that ends in orbit round its target gave that orbit, for the
        /// unit's shift clocks (todo REAIM-MAP-LEG-TURN-LEFTOVERS): null for a window that did not turn,
        /// and null altogether on every other unit. A landing waits its turn out on the clock instead.
        /// </summary>
        private static Func<long, LaunchSideTurn> ArrivalOrbitTurnOf(
            IReadOnlyList<Recording> committed, int transferMemberIndex,
            ReaimMissionPlan? reaimPlan, ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
            Dictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys, IBodyInfo bodyInfo)
        {
            if (!reaimPlan.HasValue || !reaimPlan.Value.OrbitArrivalTurnEligible)
                return null;
            var decisionOf = WindowDecisionOf(
                committed, transferMemberIndex, reaimPlan, reaimSchedule, reaimMemberKeys, out _);
            if (decisionOf == null)
                return null;
            ReaimMissionPlan plan = reaimPlan.Value;
            double day = bodyInfo.RotationPeriod(plan.TargetBody);
            if (double.IsNaN(day) || double.IsInfinity(day) || day == 0.0)
                return null;
            return window =>
            {
                Parsek.Reaim.ReaimPlaybackResolver.WindowDecision decision = decisionOf(window);
                string target = Parsek.Reaim.ReaimPlaybackResolver.LandingTurnSectionsBody(
                    plan, decision.OrbitArrivalTurnDeg, decision.CaptureShiftSeconds);
                return target == null ? null : LaunchSideTurn.AtArrival(
                    decision.OrbitArrivalTurnDeg, plan.RecordedArrivalUT, target, day);
            };
        }

        /// <summary>
        /// The per-window capture shift source of an engaged PARKING-path descent unit (W1 landings
        /// PR A3, todo REAIM-PARKING-CAPTURE-SHIFT-PER-WINDOW, review R4): on that path the resolver
        /// moves the capture conics by each window's own shift (0 when the window falls back
        /// faithful), so the trigger reads that window's resolver entry instead of the one
        /// geometric value <paramref name="buildShiftSeconds"/>. Null (the build value, today's
        /// clock) on the direct path, where PR A's fence owns the shift, and for every unit with no
        /// engaged descent, no re-aim plan or no transfer member key. An ineligible transfer member
        /// is never re-aimed, so every window answers faithful. Pure apart from the resolver's cache.
        /// </summary>
        internal static GhostPlaybackLogic.DescentCaptureShiftSource BuildDescentCaptureShiftSource(
            string missionName,
            IReadOnlyList<Recording> committed,
            int transferMemberIndex,
            int[] descentMemberIndices,
            double buildShiftSeconds,
            ReaimMissionPlan? reaimPlan,
            ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
            Dictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys)
        {
            if (!reaimPlan.HasValue || !reaimSchedule.HasValue
                || descentMemberIndices == null || descentMemberIndices.Length == 0
                || double.IsNaN(buildShiftSeconds))
                return null;
            if (ReaimSegmentAssembler.DepartsFromLaunchBodyCenter(reaimPlan.Value.DepartedFromHeliocentricPark))
                return null;
            if (committed == null || transferMemberIndex < 0 || transferMemberIndex >= committed.Count)
                return null;
            Recording tm = committed[transferMemberIndex];
            if (tm == null || string.IsNullOrEmpty(tm.RecordingId) || reaimMemberKeys == null
                || !reaimMemberKeys.TryGetValue(tm.RecordingId, out Parsek.Reaim.ReaimMemberKey key))
                return null;
            IReadOnlyList<OrbitSegment> segments = tm.OrbitSegments;
            ReaimMissionPlan plan = reaimPlan.Value;
            ReaimWindowPlanner.ReaimWindowSchedule schedule = reaimSchedule.Value;
            if (!SuppressLogging)
                ParsekLog.Verbose("ReaimDescent",
                    $"MissionLoopUnit: mission='{missionName}' descent trigger reads each window's applied " +
                    $"capture shift path=parking member={tm.RecordingId} eligible={key.Eligible} " +
                    $"buildShift={buildShiftSeconds.ToString("R", CultureInfo.InvariantCulture)}s " +
                    "(a faithful window times its descent off the unshifted conic)");
            return new GhostPlaybackLogic.DescentCaptureShiftSource(tm.RecordingId, buildShiftSeconds,
                window =>
                {
                    var shift = default(GhostPlaybackLogic.DescentWindowShift);
                    if (Parsek.Reaim.ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                            key, segments, plan, schedule, window,
                            out Parsek.Reaim.ReaimPlaybackResolver.WindowDecision decision)
                        && decision.Reaimed)
                    {
                        shift.Reaimed = true;
                        shift.Seconds = decision.CaptureShiftSeconds;
                    }
                    return shift;
                });
        }

        /// <summary>
        /// The floor of a re-aimed loop's first departure. A loop switched on since todo
        /// REAIM-PAD-ALIGNED-WINDOWS-DRIFT (<see cref="Mission.LoopFliesTrueWindows"/>) never has a first
        /// copy already on its way when it is switched on: its launch, not only its departure, stands at
        /// or after <paramref name="referenceUT"/>, the later of the switch-on and the flight's own end
        /// (<see cref="ReaimWindowPlanner.DepartureNotBeforeUT"/>). An older loop has that copy under way
        /// or behind it, and a supply route has announced its launch: both keep the floor they were timed
        /// with, <paramref name="referenceUT"/> itself. A launch side that turns where it stands never
        /// leaves early, so it needs no day of room. Pure.
        /// </summary>
        private static double FirstDepartureNotBeforeUT(
            Mission mission, in ReaimMissionPlan plan, IBodyInfo bodyInfo,
            List<GhostPlaybackLogic.LoopCut> cuts, double spanStartUT, double span, double referenceUT)
        {
            if (!mission.LoopFliesTrueWindows)
                return referenceUT;
            double departure = cuts != null && cuts.Count > 0 && GhostPlaybackLogic.TotalCutLength(cuts) < span
                ? GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, cuts)
                : plan.RecordedDepartureUT;
            return ReaimWindowPlanner.DepartureNotBeforeUT(
                referenceUT, departure - spanStartUT,
                TurnsInPlace(plan) ? 0.0 : bodyInfo.RotationPeriod(plan.LaunchBody));
        }

        /// <summary>
        /// A loop switched on since todo REAIM-PAD-ALIGNED-WINDOWS-DRIFT
        /// (<see cref="Mission.LoopFliesTrueWindows"/>) leaves at the true transfer windows instead of
        /// the pad snap's whole-day ones, which drift further off each time. Only where that costs
        /// nothing seen: the unit's departures may turn, so its later launches already come up to a
        /// launch-planet day early and wait beside the planet
        /// (<see cref="Parsek.Reaim.OrbitDepartureTurn.DecideEligibility"/>), and its window has room for
        /// that day beside the arrival's own wait. Every other pad-snapped unit keeps the snap, bit for
        /// bit. One Info line per build says which: written here for the true windows, handed back in
        /// <paramref name="keepsLine"/> for the snap, because the landing room reserve that follows may
        /// still move the unit to every Nth window, which does not drift. Pure apart from the log.
        /// </summary>
        private static void TryFlyTrueWindows(
            Mission mission, RecordingTree tree, MissionTrip trip, IReadOnlyList<Recording> committed, List<int> memberIndices,
            in ConstraintExtraction extraction, IBodyInfo bodyInfo, ReaimMissionPlan plan, int transferMemberIndex,
            double spanStartUT, double spanEndUT, int fallMembers,
            List<GhostPlaybackLogic.LoopCut> launchSideCuts, IReadOnlyList<GhostPlaybackLogic.LoopCut> appliedCuts,
            double span, double launchRotationPeriod,
            ref ReaimWindowPlanner.ReaimWindowSchedule sched, ref ReaimWindowPlanner.PadAlignResult pad,
            ref double phaseAnchorUT, out string keepsLine, bool roomToWaitAtTarget)
        {
            keepsLine = null;
            if (!pad.Applied)
                return; // on the launch hold already, whose windows are true
            string keep = !mission.LoopFliesTrueWindows ? "not-asked"
                : !Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn ? "departure-turn-off"
                : DecideDepartureTurn(
                    mission, tree, trip, committed, memberIndices, extraction, bodyInfo, plan, transferMemberIndex,
                    spanStartUT, spanEndUT, fallMembers, sched, out _, out _).DepartureTurnDecline;
            double trueSpacing = sched.SynodicPeriodSeconds, needs = double.NaN;
            if (keep == null)
            {
                DestinationConstraintExtractor.DestinationConstraintSet dest =
                    DestinationConstraintExtractor.ExtractDestinationConstraints(
                        extraction.Constraints, plan.TargetBody, bodyInfo);
                bool waitsThere = (roomToWaitAtTarget && dest.HasLandingRotation) || dest.HasStation || dest.ConstrainedMoonCount > 0;
                needs = SpanWithDestinationLoiterWhole(span, launchSideCuts, appliedCuts) + Math.Abs(launchRotationPeriod)
                    + (waitsThere ? Math.Abs(bodyInfo.RotationPeriod(plan.TargetBody)) : 0.0);
                if (!(needs <= trueSpacing))
                    keep = "no-room";
            }
            var ic = CultureInfo.InvariantCulture;
            string head = $"MissionLoopUnit: mission='{mission.Name}' {plan.LaunchBody}->{plan.TargetBody} ";
            string drift = (pad.CadenceSeconds - trueSpacing).ToString("F1", ic);
            if (keep != null)
            {
                keepsLine = head + $"keeps whole-day windows reason={keep}: they drift {drift}s a window"
                    + (keep == "no-room" ? $" needs={needs.ToString("F0", ic)}s window={trueSpacing.ToString("F0", ic)}s" : "");
                return;
            }
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    head + $"flies the TRUE WINDOWS: every {trueSpacing.ToString("R", ic)}s (whole days would drift {drift}s a window), " +
                    $"first launch moved {pad.DeltaSeconds.ToString("F1", ic)}s to line up with the pad");
            pad = ReaimWindowPlanner.KeepTrueWindows(pad, trueSpacing);
            phaseAnchorUT = pad.PhaseAnchorUT;
            sched.FirstDepartureUT = pad.FirstDepartureUT;
        }

        // The span with the destination loiter whole: only the launch-side cuts, and only when the
        // unit's cuts apply at all.
        private static double SpanWithDestinationLoiterWhole(
            double span, List<GhostPlaybackLogic.LoopCut> launchSideCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> appliedCuts)
        {
            if (appliedCuts == null || appliedCuts.Count == 0)
                return span;
            double launchCut = GhostPlaybackLogic.TotalCutLength(launchSideCuts);
            return launchCut > 0.0 && launchCut < span ? span - launchCut : span;
        }

        private static void TryReserveLandingHoldRoom(
            string missionName,
            ConstraintExtraction extraction,
            ReaimMissionPlan plan,
            TransitedBodyRotationMode mode,
            IBodyInfo bodyInfo,
            List<GhostPlaybackLogic.LoopCut> launchSideCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> appliedCuts,
            double span,
            double spanStartUT,
            double referenceUT,
            double launchRotationPeriod,
            ref ReaimWindowPlanner.ReaimWindowSchedule sched,
            ref ReaimWindowPlanner.PadAlignResult pad,
            ref double phaseAnchorUT,
            ref double effectiveCadence,
            ref double effectiveOverlapCadence,
            ref double unreservedCadenceSeconds,
            ref double unreservedPhaseAnchorUT)
        {
            DestinationConstraintExtractor.DestinationConstraintSet destSet =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    extraction.Constraints, plan.TargetBody, bodyInfo);
            if (!ArrivalHoldPlanner.TakesLandingRotationHold(destSet, mode))
                return;
            double targetDay = bodyInfo.RotationPeriod(plan.TargetBody);

            double compressedWhole = SpanWithDestinationLoiterWhole(span, launchSideCuts, appliedCuts);
            bool soiExitValid = !double.IsNaN(plan.RecordedSoiExitUT)
                && !double.IsInfinity(plan.RecordedSoiExitUT)
                && plan.RecordedSoiExitUT > spanStartUT
                && plan.RecordedSoiExitUT < plan.RecordedArrivalUT;
            bool launchHoldPossible = plan.Supported && soiExitValid && !TurnsInPlace(plan);
            double baseCadence = pad.Applied ? pad.CadenceSeconds : effectiveCadence;
            double baseAnchor = pad.Applied ? pad.PhaseAnchorUT : phaseAnchorUT;

            ReaimWindowPlanner.CadenceReserve reserve = ReaimWindowPlanner.ReserveLandingHoldRoom(
                baseCadence, sched.SynodicPeriodSeconds, !pad.Applied && launchHoldPossible,
                compressedWhole, targetDay, launchRotationPeriod, launchHoldPossible);
            var ic = CultureInfo.InvariantCulture;
            if (!reserve.Needed)
                return;
            if (!reserve.Applied)
            {
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim",
                        $"MissionLoopUnit: mission='{missionName}' landing cadence reserve declined " +
                        $"reason={reserve.Reason ?? "?"} dest={plan.TargetBody} " +
                        $"needs={reserve.RequiredSeconds.ToString("R", ic)}s " +
                        $"cadence={baseCadence.ToString("R", ic)}s " +
                        $"synodic={sched.SynodicPeriodSeconds.ToString("R", ic)}s " +
                        $"maxMultiple={ReaimWindowPlanner.MaxReservedCadenceMultiple.ToString(ic)} " +
                        "(today's cadence kept: the hold is clamped on the windows it does not fit)");
                return;
            }

            unreservedCadenceSeconds = baseCadence;
            unreservedPhaseAnchorUT = baseAnchor;
            sched.CadenceSeconds = reserve.CadenceSeconds;
            effectiveCadence = Math.Max(span, reserve.CadenceSeconds);
            effectiveOverlapCadence = effectiveCadence;
            pad = TurnsInPlace(plan) ? default(ReaimWindowPlanner.PadAlignResult) : ReaimWindowPlanner.PadAlignLaunch(
                phaseAnchorUT, effectiveCadence,
                sched.FirstDepartureUT, sched.SynodicPeriodSeconds,
                spanStartUT, launchRotationPeriod, referenceUT);
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' landing cadence RESERVED " +
                    $"dest={plan.TargetBody} every {reserve.Multiple.ToString(ic)} windows " +
                    $"(was {reserve.BaseMultiple.ToString(ic)}): " +
                    $"needs={reserve.RequiredSeconds.ToString("R", ic)}s " +
                    $"(compressedSpan={compressedWhole.ToString("R", ic)}s " +
                    $"Ttarget={targetDay.ToString("R", ic)}s " +
                    $"Tlaunch={(launchHoldPossible ? Math.Abs(launchRotationPeriod) : 0.0).ToString("R", ic)}s) " +
                    $"cadence {baseCadence.ToString("R", ic)}->{effectiveCadence.ToString("R", ic)}s " +
                    $"unreservedAnchor={baseAnchor.ToString("R", ic)} " +
                    $"padAlign={(pad.Applied ? "applied" : "declined")}");
        }

        /// <summary>
        /// Undoes the landing room reserve of <see cref="TryReserveLandingHoldRoom"/> for a unit
        /// whose final arrival hold is not applied: the reserve exists only to fit that hold, so
        /// without it the unit flies today's clock. Restores the schedule, cadence and anchor
        /// from before the reserve, re-applies today's pad alignment, re-derives the launch hold
        /// from it (engaged only when pad alignment declined and the launch side allows one, as
        /// the build does) and clears the unreserved clock. One Info line. Pure apart from the log.
        /// </summary>
        internal static void UndoLandingCadenceReserve(
            string missionName,
            string targetBody,
            ReaimWindowPlanner.ReaimWindowSchedule preReserveSched,
            ReaimWindowPlanner.PadAlignResult preReservePad,
            double preReserveAnchorUT,
            double preReserveCadence,
            bool launchHoldPossible,
            double launchRotationPeriod,
            double recordedSoiExitUT,
            ref ReaimWindowPlanner.ReaimWindowSchedule sched,
            ref double phaseAnchorUT,
            ref double effectiveCadence,
            ref double effectiveOverlapCadence,
            ref bool launchHoldEngaged,
            ref double launchHoldRotationPeriod,
            ref double launchHoldSoiExitUT,
            ref double unreservedCadenceSeconds,
            ref double unreservedPhaseAnchorUT)
        {
            double reservedCadence = effectiveCadence;
            sched = preReserveSched;
            phaseAnchorUT = preReserveAnchorUT;
            effectiveCadence = preReserveCadence;
            if (preReservePad.Applied)
            {
                phaseAnchorUT = preReservePad.PhaseAnchorUT;
                effectiveCadence = preReservePad.CadenceSeconds;
                sched.FirstDepartureUT = preReservePad.FirstDepartureUT;
                sched.SynodicPeriodSeconds = preReservePad.SynodicPeriodSeconds;
                sched.CadenceSeconds = preReservePad.CadenceSeconds;
            }
            effectiveOverlapCadence = effectiveCadence;
            launchHoldEngaged = !preReservePad.Applied && launchHoldPossible;
            launchHoldRotationPeriod = launchHoldEngaged ? launchRotationPeriod : double.NaN;
            launchHoldSoiExitUT = launchHoldEngaged ? recordedSoiExitUT : double.NaN;
            unreservedCadenceSeconds = double.NaN;
            unreservedPhaseAnchorUT = double.NaN;
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' landing cadence reserve UNDONE " +
                    $"reason=no-arrival-hold dest={targetBody} " +
                    $"cadence {reservedCadence.ToString("R", ic)}->{effectiveCadence.ToString("R", ic)}s " +
                    $"phaseAnchor={phaseAnchorUT.ToString("R", ic)} " +
                    $"padAlign={(preReservePad.Applied ? "applied" : "declined")} " +
                    $"launchHold={(launchHoldEngaged ? "engaged" : "off")} " +
                    "(the arrival hold refuses this landing, so today's clock and look are kept)");
            }
        }

        /// <summary>
        /// The re-aim cache token of every member of a re-aim unit, keyed by recording id
        /// (<see cref="ReaimMemberKey"/>: the eligibility walk, then the plan digest of an eligible
        /// member), or null when the unit does not re-aim. Computed once per unit build; every reader
        /// of the unit looks its member's token up instead of hashing the segments per read. Pure.
        /// </summary>
        internal static Dictionary<string, ReaimMemberKey> BuildReaimMemberKeys(
            IReadOnlyList<Recording> committed, int[] memberIndices,
            ReaimMissionPlan? reaimPlan, ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule)
        {
            if (!reaimPlan.HasValue || !reaimSchedule.HasValue || committed == null || memberIndices == null)
                return null;
            var keys = new Dictionary<string, ReaimMemberKey>(StringComparer.Ordinal);
            int eligible = 0;
            for (int i = 0; i < memberIndices.Length; i++)
            {
                int idx = memberIndices[i];
                if (idx < 0 || idx >= committed.Count)
                    continue;
                Recording rec = committed[idx];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || keys.ContainsKey(rec.RecordingId))
                    continue;
                ReaimMemberKey key = ReaimMemberKey.Compute(
                    rec.RecordingId, rec.OrbitSegments, reaimPlan.Value, reaimSchedule.Value);
                keys[rec.RecordingId] = key;
                if (key.Eligible)
                    eligible++;
            }
            if (!SuppressLogging)
                ParsekLog.Verbose("Mission",
                    "MissionLoopUnit: re-aim member keys computed: members=" +
                    keys.Count.ToString(CultureInfo.InvariantCulture) + " eligible=" +
                    eligible.ToString(CultureInfo.InvariantCulture));
            return keys;
        }

        /// <summary>
        /// The per-member hidden part sets of a route-owned backing mission
        /// (<see cref="Mission.RouteHiddenPartPidsByRecordingId"/>), keyed by committed index
        /// and kept only for the unit's own members. Null when the mission hides nothing.
        /// Pure.
        /// </summary>
        internal static Dictionary<int, HashSet<uint>> ResolveMemberHiddenPartPids(
            Mission mission, Dictionary<string, int> indexById, int[] memberIndices)
        {
            if (mission?.RouteHiddenPartPidsByRecordingId == null
                || mission.RouteHiddenPartPidsByRecordingId.Count == 0
                || indexById == null || memberIndices == null)
                return null;
            var members = new HashSet<int>(memberIndices);
            Dictionary<int, HashSet<uint>> result = null;
            foreach (var kv in mission.RouteHiddenPartPidsByRecordingId)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null || kv.Value.Count == 0)
                    continue;
                if (!indexById.TryGetValue(kv.Key, out int idx) || !members.Contains(idx))
                    continue;
                if (result == null)
                    result = new Dictionary<int, HashSet<uint>>();
                result[idx] = kv.Value;
            }
            return result;
        }

        /// <summary>
        /// What an extraction did with a station (the step-1 diagnostic's <c>constraint=</c>
        /// token): <c>emitted</c> (a VesselOrbital constraint, its anchor pid out),
        /// <c>rejected</c> (the rendezvous failed closed, Support UnsupportedRendezvous) or
        /// <c>none</c>. Pure.
        /// </summary>
        internal static string ClassifyStationConstraintState(
            ConstraintExtraction extraction, out uint stationPid)
        {
            stationPid = 0;
            if (extraction.Constraints != null)
            {
                for (int i = 0; i < extraction.Constraints.Count; i++)
                {
                    if (extraction.Constraints[i].Kind == ConstraintKind.VesselOrbital)
                    {
                        stationPid = extraction.Constraints[i].AnchorVesselPid;
                        return "emitted";
                    }
                }
            }
            return extraction.Support == Support.UnsupportedRendezvous ? "rejected" : "none";
        }

        /// <summary>
        /// The step-1 station meeting measurement (todo LOOPED-DOCK-LIVE-STATION, lane LSD-0): one
        /// Verbose line per unit build for a mission that meets a station outside the mission.
        /// Read-only and silent under <see cref="SuppressLogging"/> (no live read either), and a
        /// body seam without the station geometry reads (every test fake) skips it, so the unit is
        /// byte-identical with or without it.
        /// </summary>
        private static void LogStationMeeting(
            Mission mission,
            RecordingTree tree,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo,
            string stationConstraintState,
            uint emittedStationPid,
            bool phaseLocked,
            double phaseAnchorUT,
            double spanStartUT,
            MissionRelaunchSchedule relaunchSchedule,
            in StationLockResult stationLock,
            MissionTrip readTrip,
            MissionTrip trip)
        {
            if (SuppressLogging)
                return;
            var source = bodyInfo as IStationGeometrySource;
            if (source == null)
                return;
            try
            {
                // The lock already read the live station in this build: report its reading
                // instead of reading again. A build that ran no extraction measures as in step 1.
                string line = stationLock.State != StationLockState.NotEvaluated
                    ? StationMeetingDiagnostic.MeasureFromLock(
                        mission.Name, tree, stationLock, stationConstraintState, phaseLocked,
                        phaseAnchorUT, spanStartUT, relaunchSchedule)
                    : StationMeetingDiagnostic.Measure(
                        mission.Name, tree, memberWindowByIndex, committed, stationConstraintState,
                        emittedStationPid, phaseLocked, phaseAnchorUT, spanStartUT, relaunchSchedule,
                        source, trip?.DestinationFocus ?? StationLockFocus.None);
                if (line != null)
                    ParsekLog.Verbose(StationMeetingDiagnostic.Tag, line);
                TripTiming.Log(mission, readTrip);
            }
            catch (Exception ex)
            {
                // A diagnostic must never fail a unit build.
                ParsekLog.Verbose(StationMeetingDiagnostic.Tag,
                    $"StationMeeting: mission='{mission.Name}' tree={tree.Id} measurement failed: " +
                    ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Whether a mission's build may take the lone-station schedule
        /// (<see cref="MissionPeriodicity.TryBuildLoneStationSchedule"/>): its only constraint is
        /// a locked station and it is not a supply route's backing mission. A route keeps the
        /// station-period cadence (its route cursors count that clock) until the route ladder
        /// (docs/dev/plans/plan-route-destination-lock.md step 2b) gives it the schedule. Pure.
        /// </summary>
        internal static bool ShouldBuildLoneStationSchedule(
            Mission mission, IReadOnlyList<PhaseConstraint> constraints)
        {
            if (mission == null || StationLoopCancel.IsRouteBackingMissionId(mission.Id))
                return false;
            return MissionPeriodicity.IsLoneStationConstraint(constraints);
        }

        /// <summary>
        /// <see cref="ShouldBuildLoneStationSchedule"/> for this build, logging the route skip
        /// (<see cref="LogLoneStationRouteSkip"/>) when a supply route's backing mission has the
        /// lone station shape.
        /// </summary>
        private static bool DecideLoneStationSchedule(
            Mission mission, RecordingTree tree, in StationLockResult stationLock,
            IReadOnlyList<PhaseConstraint> constraints)
        {
            bool loneStation = ShouldBuildLoneStationSchedule(mission, constraints);
            if (!loneStation && MissionPeriodicity.IsLoneStationConstraint(constraints))
                LogLoneStationRouteSkip(mission, tree, stationLock);
            return loneStation;
        }

        /// <summary>
        /// True when <see cref="MissionPeriodicity.Solve"/> asks for a phase lock and gave a
        /// usable next window and period (the Solve gate of the mission unit build). Pure.
        /// </summary>
        internal static bool SolveLocksPhase(in PeriodicitySolution solution)
            => solution.ShouldPhaseLock
                && !double.IsNaN(solution.NextWindowUT)
                && !double.IsNaN(solution.P) && solution.P > 0.0;

        /// <summary>
        /// The <c>LB:</c> signature token of a route's backing mission (lock plan 4.6 item 5):
        /// <see cref="StationLadder.BaseToken"/> of its chain base (<c>-</c> with none) and
        /// <c>?</c> while the base is deferred. A chain built without a usable clock is marked
        /// (<c>~</c>), so the unit is built again once there is one. Pure.
        /// </summary>
        internal static string LadderBaseSignatureToken(Mission m)
        {
            if (m == null)
                return "-";
            if (m.RouteLadderBaseDeferred)
                return "?";
            StationLadderBase b = m.RouteLadderBase;
            string token = b.Set ? StationLadder.BaseToken(b.Cycle) : "-";
            return (b.Set || m.RouteLadderNextSet) && double.IsNaN(m.RouteLadderBuildUT) ? token + "~" : token;
        }

        /// <summary>
        /// The station ladder of a supply route between two orbiting stations (lock plan 4.1 and
        /// 4.6): on a copy of the focused extraction, marks the destination and appends the
        /// start station (<see cref="StationLadder.TryApplyLadderRoles"/>), then builds the
        /// ladder schedule from the route's chain base (<see cref="Mission.RouteLadderBase"/>),
        /// the commitment the last build of this session published or else the route's
        /// announced launch (<see cref="Mission.RouteLadderNext"/>), and the mission id as its
        /// tag. On success the unit runs that schedule: its first launch is the phase anchor and
        /// the cadence is the spacing (at least the span). False, with one rate-limited Verbose
        /// line naming why, leaves every output untouched (the destination lock alone, today's
        /// shape). A route whose cursors need a base that cannot be derived yet
        /// (<see cref="Mission.RouteLadderBaseDeferred"/>) is not put on the ladder this build.
        /// Only a route-focused unit (<paramref name="destinationLocked"/>) whose start station
        /// was read (<paramref name="originRead"/>) is tried; any other unit returns false at
        /// once, with no line. <paramref name="laterDockLock"/> is the reading of the dock the run
        /// flies on to from its destination, when the ladder times one.
        /// </summary>
        private static bool TryApplyStationLadder(
            bool destinationLocked, bool originRead, Mission mission, MissionTrip trip, RecordingTree tree,
            ConstraintExtraction extraction,
            in StationLockResult originLock, in StationLockResult stationLock,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices,
            double spanStartUT, double spanEndUT, double referenceUT, IBodyInfo bodyInfo,
            double cadence, double span, TransitedBodyRotationMode transitedBodyRotationMode,
            ref MissionRelaunchSchedule relaunchSchedule, ref double phaseAnchorUT,
            ref double effectiveCadence, ref double effectiveOverlapCadence, out StationLockResult laterDockLock)
        {
            laterDockLock = default;
            if (!destinationLocked || !originRead)
                return false;
            var ic = CultureInfo.InvariantCulture;
            string reason;
            if (mission.RouteLadderBaseDeferred)
            {
                reason = "base deferred (no usable UT for the route's cursors yet)";
            }
            else
            {
                ConstraintExtraction ladderExtraction = extraction;
                ladderExtraction.Constraints = extraction.Constraints != null
                    ? new List<PhaseConstraint>(extraction.Constraints)
                    : null;
                if (StationLadder.TryApplyLadderRoles(ref ladderExtraction, originLock, out reason))
                {
                    // A round trip: the start station is strict at the return dock too (R-3).
                    StationLockResult returnLock = StationOriginLock.ReadReturn(
                        trip, tree, MissionMemberWindows.ComputeTimingMemberWindows(memberWindowByIndex, committed),
                        committed, bodyInfo as IStationGeometrySource);
                    bool returnStrict = StationLadder.TryAppendReturnConstraint(ref ladderExtraction, returnLock);
                    bool fliesOn = AppendNextStation(mission, trip, tree, memberWindowByIndex, committed, bodyInfo,
                        ref ladderExtraction, out StationLockResult nextLock);
                    bool waitsAfterDock = mission.RouteGoesBack || fliesOn;
                    // The coast rung 2 changes the laps of: the ship's last whole-lap coast before
                    // the destination dock. Read on the docking ship's own line (the unit's owner can
                    // be the start station's piece the undock left behind) and with the
                    // destination-only extraction (the start station's undock would close the guard
                    // at once).
                    int carrierIndex = FindMemberIndex(
                        committed, memberIndices, stationLock.HaveDock ? stationLock.Dock.Carrier : null);
                    double minSpacing = cadence;
                    IReadOnlyList<StationCommittedLaunch> pins = StationLaunchCommitment.For(mission.Id, minSpacing);
                    string pinSource = pins != null ? "session" : "none";
                    if (pins == null && mission.RouteLadderNextSet)
                    {
                        pins = new[] { mission.RouteLadderNext };
                        pinSource = "route";
                    }
                    StationLadderCoast coast = ChooseLadderCoast(
                        StationLadder.DirectHopLapsEnabled,
                        StationLadderCoast.From(
                            BuildPhasingKnobInput(
                                committed, memberIndices, carrierIndex,
                                extraction, spanStartUT, spanEndUT, bodyInfo, mission.Name),
                            originLock.Candidate.UT),
                        committed, memberIndices, carrierIndex, tree, extraction,
                        ladderExtraction.Constraints, originLock.Candidate.UT, spanStartUT, spanEndUT,
                        bodyInfo, mission.Id,
                        StationLadder.RunningCoastLapSeconds(mission.RouteLadderBase, pins));
                    // A run back to the start station, or on to one more, also waits after its first
                    // dock: docked, and on the leg that follows.
                    StationLadderStay stay = LadderStayOf(mission, waitsAfterDock, spanStartUT, spanEndUT);
                    string noCoastBack = "not asked";
                    StationLadderCoast coastBack = waitsAfterDock && stationLock.HaveMeeting
                        ? ReadCoastBack(committed, memberIndices, tree, fliesOn ? nextLock : returnLock, stationLock.Meeting,
                            spanStartUT, spanEndUT, bodyInfo, out noCoastBack)
                        : null;
                    CirclingRefusal noCircling = CirclingRefusal.None;
                    CirclingDeparture circling = StationLadder.CirclingEnabled
                        ? ReadCirclingDeparture(committed, memberIndices, carrierIndex, tree, extraction,
                            ladderExtraction.Constraints, originLock.Candidate.UT, stationLock, spanStartUT, spanEndUT, bodyInfo, out noCircling)
                        : null;
                    CirclingRefusal noCirclingBack = CirclingRefusal.None;
                    CirclingDeparture circlingBack = StationLadder.CirclingEnabled && waitsAfterDock && stationLock.HaveMeeting
                        ? ReadCirclingBack(committed, memberIndices, tree, fliesOn ? nextLock : returnLock, stationLock.Meeting,
                            spanStartUT, spanEndUT, bodyInfo, out noCirclingBack)
                        : null;
                    if (MissionPeriodicity.TryBuildRelaunchSchedule(
                            ladderExtraction.Constraints, ladderExtraction.Support, ladderExtraction.UT0,
                            referenceUT, bodyInfo, out MissionRelaunchSchedule sched, minSpacing,
                            ladderExtraction.LaunchBodyName, transitedBodyRotationMode, null, pins, false,
                            mission.RouteLadderBase, mission.Id, coast, mission.RouteLadderBuildUT,
                            stay, coastBack, ladderCircling: circling, ladderCirclingBack: circlingBack)
                        && sched.IsStationLadder)
                    {
                        // Without a clock a launch let go may have been re-derived in the past: the
                        // next build must not take that one for a launch that flew.
                        if (!double.IsNaN(mission.RouteLadderBuildUT))
                            StationLaunchCommitment.Publish(mission.Id, minSpacing, sched.ResolvedStationLaunches);
                        relaunchSchedule = sched;
                        laterDockLock = fliesOn ? nextLock : returnStrict ? returnLock : default;
                        // No launch that meets the next station found yet: the unit parks like a
                        // station-locked one with none.
                        phaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                        effectiveCadence = double.IsNaN(sched.MinIntervalSeconds)
                            ? Math.Max(span, cadence)
                            : Math.Max(span, sched.MinIntervalSeconds);
                        effectiveOverlapCadence = effectiveCadence;
                        if (!SuppressLogging)
                            ParsekLog.InfoRateLimited("Mission", "station-ladder-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} station ladder: " +
                                $"base=[{mission.RouteLadderBase}] pins={pinSource} " +
                                $"firstCycle={sched.LadderFirstCycle.ToString(ic)} " +
                                $"firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                                $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s " +
                                $"cadence={effectiveCadence.ToString("F2", ic)}s " +
                                $"kept={sched.CommittedLaunchesKept.ToString(ic)} " +
                                $"coast=[{(coast != null ? coast.ToString() : "none")}] " +
                                (StationLadder.CirclingEnabled ? $"circling=[{circling?.ToString() ?? "none: " + noCircling}] " : "") +
                                $"return={(returnStrict ? "strict" : returnLock.State == StationLockState.NotEvaluated ? "none" : returnLock.State + " (" + returnLock.Reason + ")")}" +
                                (fliesOn ? $" next={nextLock.State} ({nextLock.Reason})" : "") +
                                (waitsAfterDock
                                    ? $" stay=[{(stay.IsSet ? stay.ToString() : "none")}] " +
                                      $"coastBack=[{(coastBack != null ? coastBack.ToString() : "none: " + noCoastBack)}]" +
                                      (StationLadder.CirclingEnabled ? $" circlingBack=[{circlingBack?.ToString() ?? "none: " + noCirclingBack}]" : "")
                                    : ""),
                                60.0);
                        return true;
                    }
                    reason = "the ladder schedule did not build";
                }
            }
            if (!SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "station-ladder-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} no station ladder: {reason}",
                    10.0);
            return false;
        }

        /// <summary>
        /// The coast rung 2 changes the laps of. The recorded whole-lap coast
        /// (<paramref name="wholeLap"/>, step 4) as it is while <paramref name="directHopLaps"/>
        /// is off or when its laps change the arrival; otherwise the direct hop's coast under one
        /// lap (<see cref="StationLadderCoast.FromDirect"/>), read on the docking ship's own line
        /// up to the meeting with the destination, or the whole-lap coast again when there is
        /// none, with one line naming why. "Its laps change the arrival" is read from the live
        /// stations at every build, so a coast near that limit could come and go: while a launch
        /// with changed laps is under way or announced (<paramref name="runningLapSeconds"/>,
        /// <see cref="StationLadder.RunningCoastLapSeconds"/>) its coast is kept, whatever the
        /// reading says. Pure apart from that line.
        /// </summary>
        internal static StationLadderCoast ChooseLadderCoast(
            bool directHopLaps, StationLadderCoast wholeLap,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, int carrierIndex,
            RecordingTree tree, ConstraintExtraction extraction, IReadOnlyList<PhaseConstraint> ladderConstraints,
            double undockUT, double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, string missionId,
            double runningLapSeconds = 0.0)
        {
            if (!directHopLaps
                || (wholeLap != null && StationLadder.IsSameCoastLap(wholeLap.PeriodSeconds, runningLapSeconds)))
                return wholeLap;
            // A build with no ladder set gives an all-zero station, which the finder refuses.
            PhaseConstraint origin = default(PhaseConstraint), destination = default(PhaseConstraint);
            for (int i = (ladderConstraints?.Count ?? 0) - 1; i >= 0; i--)
            {
                if (ladderConstraints[i].Role == StationRole.Origin)
                    origin = ladderConstraints[i];
                else if (ladderConstraints[i].Role == StationRole.Destination)
                    destination = ladderConstraints[i];
            }
            double tolerance = MissionPeriodicity.ToleranceSecondsFor(destination, null);
            bool wholeLapHelps = wholeLap != null && StationLadder.LapsMoveTheArrival(
                wholeLap.PeriodSeconds, destination.PeriodSeconds, tolerance);
            if (wholeLapHelps && !(runningLapSeconds > 0.0))
                return wholeLap;

            List<OrbitSegment> segments = GatherSelfLineSegments(
                committed, memberIndices, carrierIndex, out _, out HashSet<string> shipRecordingIds);
            // The launch grid counts from UT0 and the clock from the span start (rule 5 of
            // BuildPhasingKnobInput): apart, no lap count can be scored.
            bool originsAgree = Math.Abs(extraction.UT0 - spanStartUT) <= 1.0;
            string body = string.IsNullOrEmpty(origin.BodyName) || origin.BodyName == destination.BodyName
                ? destination.BodyName : null;
            var query = new DirectCoastQuery
            {
                Segments = segments,
                UndockUT = originsAgree ? Math.Max(undockUT, spanStartUT) : double.NaN,
                MeetingUT = ComputeCoastGuardUT(segments, extraction, spanEndUT, out _),
                DockEventUTs = CollectDockEventUTs(tree, shipRecordingIds),
                StationBody = body,
                Limits = bodyInfo is IBodyOrbitLimitsSource source
                    && source.TryGetOrbitLimits(body, out BodyOrbitLimits limits) ? limits : (BodyOrbitLimits?)null,
                OriginPeriodSeconds = origin.PeriodSeconds,
                OriginToleranceSeconds = MissionPeriodicity.ToleranceSecondsFor(origin, null),
                DestinationPeriodSeconds = destination.PeriodSeconds,
                DestinationToleranceSeconds = tolerance,
                SpanSeconds = spanEndUT - spanStartUT,
                RunningLapSeconds = runningLapSeconds > 0.0 ? runningLapSeconds : 0.0,
            };
            StationLadderCoast direct = StationLadderCoast.FromDirect(query, out DirectCoastRefusal refusal, out string detail);
            if (wholeLapHelps && (direct == null || !StationLadder.IsSameCoastLap(direct.PeriodSeconds, runningLapSeconds)))
                return wholeLap;
            // A save written before the route kept a launch's coast lap has its lap count alone.
            if (direct == null && wholeLap == null && double.IsNaN(runningLapSeconds))
            {
                query.RunningLapSeconds = double.NaN;
                direct = StationLadderCoast.FromDirect(query, out refusal, out detail);
            }
            if (direct == null && !SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "station-ladder-direct|" + missionId + "|" + refusal,
                    $"MissionLoopUnit: mission={missionId} direct coast refused: {refusal}" +
                    (detail.Length > 0 ? $" ({detail})" : ""), 60.0);
            return direct ?? wholeLap;
        }

        // The instants the ship docks or undocks: the tree's Dock and Undock branch points that
        // name one of its recordings.
        private static List<double> CollectDockEventUTs(RecordingTree tree, HashSet<string> shipRecordingIds)
        {
            var uts = new List<double>();
            for (int i = 0; i < (tree?.BranchPoints?.Count ?? 0); i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || (bp.Type != BranchPointType.Dock && bp.Type != BranchPointType.Undock))
                    continue;
                if (shipRecordingIds.Overlaps(bp.ParentRecordingIds) || shipRecordingIds.Overlaps(bp.ChildRecordingIds))
                    uts.Add(bp.UT);
            }
            return uts;
        }

        // The committed index of `rec` when it is a unit member, else -1.
        private static int FindMemberIndex(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, Recording rec)
        {
            if (rec == null || committed == null || memberIndices == null)
                return -1;
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int idx = memberIndices[m];
                if (idx >= 0 && idx < committed.Count && ReferenceEquals(committed[idx], rec))
                    return idx;
            }
            return -1;
        }

        /// <summary>
        /// One Info line when a looped mission's launches are timed to its one station alone
        /// (owner ruling Q6): the station, its period and bias, the relaunch spacing and the
        /// first launch. The unit is cached by its signature, but every rebuild (a changed
        /// signature, a station re-read) prints it again, so the line is rate-limited per mission
        /// and station.
        /// </summary>
        private static void LogLoneStationSchedule(
            Mission mission, RecordingTree tree, in StationLockResult stationLock,
            IReadOnlyList<PhaseConstraint> constraints, MissionRelaunchSchedule sched)
        {
            if (SuppressLogging || sched == null || !sched.IsLoneStation
                || constraints == null || constraints.Count != 1)
                return;
            PhaseConstraint station = constraints[0];
            var ic = CultureInfo.InvariantCulture;
            string pid = station.AnchorVesselPid.ToString(ic);
            double leftover = sched.TryGetStationLeftoverSeconds(0, out double lo) ? lo : double.NaN;
            ParsekLog.InfoRateLimited("Mission", "lone-station-schedule|" + mission.Id + "|" + pid,
                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} lone station schedule: " +
                $"station={pid} period={station.PeriodSeconds.ToString("F2", ic)}s " +
                $"bias={station.LivePhaseBiasSeconds.ToString("F2", ic)}s " +
                $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s " +
                $"firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} leftover={leftover.ToString("F2", ic)}s " +
                $"source={(stationLock.HaveCandidate && stationLock.Candidate.Origin == StationMeetingOrigin.DockBranchPoint ? "dock" : "relative")}",
                60.0);
        }

        /// <summary>
        /// One Verbose line when a supply route's backing mission has a lone locked station and
        /// keeps the station-period cadence (the lone-station schedule is for missions that are
        /// not routes until the route ladder). Rate-limited per mission.
        /// </summary>
        private static void LogLoneStationRouteSkip(
            Mission mission, RecordingTree tree, in StationLockResult stationLock)
        {
            if (SuppressLogging || mission == null)
                return;
            ParsekLog.VerboseRateLimited("Mission", "lone-station-route|" + mission.Id,
                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} lone station " +
                $"{(stationLock.HaveCandidate ? stationLock.Candidate.StationPid.ToString(CultureInfo.InvariantCulture) : "-")}: " +
                "a supply route keeps the station-period cadence (no lone station schedule before the route ladder)",
                60.0);
        }

        /// <summary>
        /// One Info line per route destination lock decision (todo ROUTES-FINISH-1-0-6 C3): the
        /// focus, whether the extraction took it (a cross-parent route does not), the anchors and
        /// docks of other stations it ignored, and the lock's state, source and meeting. The build
        /// runs every frame, so the line is rate-limited per mission and decision: a changed
        /// state, station or source prints at once.
        /// </summary>
        private static void LogRouteDestinationLock(
            Mission mission, RecordingTree tree, in StationLockFocus focus,
            in ConstraintExtraction extraction, in StationLockResult stationLock)
        {
            if (SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            string source = !stationLock.HaveCandidate
                ? "-"
                : stationLock.Candidate.Origin == StationMeetingOrigin.RelativeSection ? "relative" : "dock";
            string decision = stationLock.State.ToString() + "|" + source + "|" +
                (stationLock.HaveCandidate ? stationLock.Candidate.StationPid.ToString(ic) : "-") + "|" +
                (extraction.RendezvousFocusApplied ? "focused" : "unfocused");
            ParsekLog.InfoRateLimited("Mission", "route-destination-lock|" + mission.Id + "|" + decision,
                $"Route destination lock: mission='{mission.Name}' tree={tree?.Id ?? "?"} focus {focus.Describe()}" +
                (extraction.RendezvousFocusApplied
                    ? ""
                    : " (not applied: cross-parent, today's extraction and lock)") +
                $" ignoredAnchors={extraction.RendezvousFocusIgnoredAnchors.ToString(ic)}" +
                $" unresolvedAnchors={extraction.RendezvousFocusUnresolvedAnchors.ToString(ic)}" +
                $" ignoredDocks={stationLock.IgnoredDockCount.ToString(ic)}" +
                $" lock={stationLock.State} source={source}" +
                $" bp={(stationLock.HaveCandidate ? stationLock.Candidate.BranchPointId ?? "-" : "-")}" +
                $" meetingUT={(stationLock.HaveCandidate ? stationLock.Candidate.UT.ToString("F2", ic) : "n/a")}" +
                (string.IsNullOrEmpty(stationLock.Reason) ? "" : $" reason='{stationLock.Reason}'"),
                60.0);
        }

        /// <summary>
        /// One loop-unit member's re-aim classify verdict, held between the classify pass and the
        /// log pass in <see cref="ApplyReaim"/>. <c>Ordinal</c> is the <c>member#N</c> the log
        /// lines use (members with no orbit segments are skipped and keep their ordinal gap).
        /// </summary>
        private sealed class ReaimMemberVerdict
        {
            public int Ordinal;
            public Recording Recording;
            public List<OrbitSegment> Segments;
            public ReaimMissionPlan Plan;
        }

        /// <summary>
        /// Re-aim (cross-parent interplanetary) — phase extract of the
        /// <c>if (!phaseLocked)</c> body in <see cref="TryBuildMissionUnit"/>. The faithful path
        /// reports cross-parent targets UnsupportedCrossParent (their faithful celestial geometry
        /// recurs on the order of ~1000 Kerbin years - useless for logistics), so phaseLocked stays
        /// false. When that happens, try the re-aim model: classify the recorded SOI chain as a
        /// single-hop interplanetary transfer and, if eligible, REPLACE the recorded heliocentric
        /// geometry with a per-window re-aimed transfer that relaunches every SYNODIC window (~2
        /// Kerbin years for Kerbin->Duna). The classifier + planner both fail closed: a same-parent
        /// target, a missing heliocentric leg, a multi-hop chain, or degenerate geometry all leave
        /// the mission on today's faithful path (the raw cadence above), never half-applied. Only the
        /// per-window transfer ORIENTATION varies between windows; the Hohmann tof (hence the
        /// recorded span) is constant. Single contiguous block, no internal reordering; mutates
        /// anchor / cadence / schedule / plan / hold / launch-hold / descent-trigger state via
        /// <c>ref</c>.
        /// </summary>
        private static void ApplyReaim(
            Mission mission,
            MissionStructure structure,
            IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo,
            List<int> memberIndices,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful,
            bool keepFirstLeg,
            bool roomToWaitAtTarget,
            double spanStartUT,
            double spanEndUT,
            double referenceUT,
            ConstraintExtraction extraction,
            double span,
            RecordingTree tree,
            MissionTrip trip,
            int fallMembers,
            ref double phaseAnchorUT,
            ref double effectiveCadence,
            ref double effectiveOverlapCadence,
            ref MissionRelaunchSchedule relaunchSchedule,
            ref ReaimMissionPlan? reaimPlan,
            ref ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
            ref IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            ref ArrivalHoldPlanner.ArrivalHoldResult arrivalHold, ref double retimedForUT,
            ref bool launchHoldEngaged,
            ref double launchHoldRotationPeriod,
            ref double launchHoldSoiExitUT,
            ref int[] descentMemberIndices,
            ref double descentRecordedDeorbitUT,
            ref double descentEndUT,
            ref double descentRotationPeriod,
            ref double descentLoiterPeriod,
            ref double descentCaptureShift,
            ref double descentParkingConicEndUT,
            ref int transferMemberIndex,
            ref double descentFirstDeorbitLegStartUT,
            ref string transferMemberRecordingId,
            ref double unreservedCadenceSeconds,
            ref double unreservedPhaseAnchorUT)
        {
            // Classify across ALL members' segments (the mission's combined SOI chain): a real
            // interplanetary mission is usually a CHAIN (launch leg / transfer leg / arrival
            // leg / debris as separate recordings), so the heliocentric transfer lives in a
            // non-owner member. The per-window substitution then re-aims ONLY each member's
            // heliocentric leg(s) (ReaimPlaybackResolver / ReaimSegmentAssembler.
            // ReplaceHeliocentricLeg) and leaves body-relative legs faithful, so classifying
            // across the whole chain and substituting per-member is consistent (no half-apply).
            // Classify PER-MEMBER, not the flattened multi-member gather. A member parked in orbit
            // DURING the transfer (a station, a tug, a jettisoned stage left in LKO) interleaves
            // its orbit segments with the transfer member's heliocentric coast in the flattened
            // startUT-sorted list. That broke both algorithms in playtest: the classifier's
            // backward walk from the target SOI coast hit an interleaved launch-body segment and
            // stopped (transfer = the last coast only -> a too-short tof -> a bogus re-aimed
            // geometry), and the loiter compressor cut the interleaved launch-body loiter whose UT
            // range OVERLAPS the transfer (excising the transfer itself). The transfer is ONE
            // member's continuous heliocentric arc, so classify each member's own segments; the
            // member that yields a supported plan is the re-aim source and ITS segments drive the
            // loiter cuts (only its parking is compressed, never another member's overlapping
            // loiter). Members with no heliocentric leg (the parked station) classify as
            // unsupported and loop faithfully alongside.
            ReaimMissionPlan plan = ReaimMissionPlan.Unsupported(null, "no member yields a re-aim transfer");
            List<OrbitSegment> transferSegments = null;
            int supportedMemberIndex = -1;
            int gatheredCount = 0;
            // The per-member verdicts, held until every member is classified. The LOG lines are
            // emitted in a second pass (same order, same gate, same text) because the split-sibling
            // annotation below is a statement about the member's SIBLINGS - it cannot be written
            // while the siblings are still unclassified. Nothing else about pass 1 changed.
            //
            // The gate is read ONCE and the list stays null when logging is off, so a suppressed
            // build allocates nothing here and pins no member's segment list alive past its own
            // iteration - the diagnostic really is skipped entirely, not merely unprinted.
            bool diagEnabled = !SuppressLogging;
            List<ReaimMemberVerdict> memberVerdicts =
                diagEnabled ? new List<ReaimMemberVerdict>() : null;
            for (int mi = 0; mi < memberIndices.Count; mi++)
            {
                int midx = memberIndices[mi];
                if (midx < 0 || midx >= committed.Count)
                    continue;
                Recording mrec = committed[midx];
                if (mrec == null || mrec.OrbitSegments == null || mrec.OrbitSegments.Count == 0)
                    continue;
                gatheredCount += mrec.OrbitSegments.Count;
                var msegs = new List<OrbitSegment>(mrec.OrbitSegments);
                msegs.Sort((a, b) => a.startUT.CompareTo(b.startUT));
                ReaimMissionPlan mp = ReaimClassifier.Classify(msegs, bodyInfo, keepFirstLeg);
                if (diagEnabled)
                    memberVerdicts.Add(new ReaimMemberVerdict
                    {
                        Ordinal = mi,
                        Recording = mrec,
                        Segments = msegs,
                        Plan = mp
                    });
                if (mp.Supported && transferSegments == null)
                {
                    plan = mp;
                    transferSegments = msegs;
                    // The destination transfer member's committed index: the member whose OWN segments
                    // classified Supported. Held LOCALLY here and published to the ref only in the
                    // ENGAGED branch below - a forced-faithful unit must carry the classifier-decline
                    // sentinel (-1) so nothing downstream can mistake it for a re-aim-shaped unit
                    // (review finding, flight-arrival lane).
                    supportedMemberIndex = midx;
                    // keep scanning only to finish the gatheredCount tally for the diagnostic
                }
            }

            // REAIM-CLASSIFIER-FRAGILE-TO-MEMBER-SPLITS, cheap interim: a load-time split spreads
            // one transfer across two chain-group siblings, and then every member declines with the
            // missing-heliocentric-leg reason - indistinguishable from a mission that never recorded
            // a transfer. Annotate the decline when the chain group (the CopySplitIdentityFields
            // marker: same ChainId + launch guid) classifies Supported as a WHOLE while no single
            // member does. DIAGNOSTIC ONLY: `plan` is not touched and the union plan the diagnostic
            // computes is discarded inside it, so no classification outcome moves. Skipped entirely
            // when logging is off - the clauses have no consumer but the log lines.
            ReaimSplitSiblingDiag.Diagnosis splitDiag = null;
            if (diagEnabled)
            {
                var facts = new List<ReaimSplitSiblingDiag.MemberFacts>(memberVerdicts.Count);
                for (int i = 0; i < memberVerdicts.Count; i++)
                {
                    ReaimMemberVerdict v = memberVerdicts[i];
                    facts.Add(ReaimSplitSiblingDiag.BuildFacts(
                        v.Ordinal, v.Recording.ChainId, v.Recording.RecordedVesselGuid,
                        v.Segments, v.Plan));
                }
                splitDiag = ReaimSplitSiblingDiag.Diagnose(facts, bodyInfo);

                // Pass 2: per-member classify verdict. The classifier returns a per-member reason
                // but the gather kept only the chosen-supported member's details, so a "why
                // transferMemberSegs=0" diagnosis had to be reverse-engineered from the recording.
                // Log each member's verdict (member count is bounded) so the decline reason is
                // visible in KSP.log directly. The split-sibling clause is appended OUTSIDE the
                // quoted reason: the classifier did not say it, this builder did.
                for (int i = 0; i < memberVerdicts.Count; i++)
                {
                    ReaimMemberVerdict v = memberVerdicts[i];
                    ReaimMissionPlan mp = v.Plan;
                    List<OrbitSegment> msegs = v.Segments;
                    ParsekLog.Verbose("ReaimDiag",
                        $"mission='{mission.Name}' member#{v.Ordinal} segs={msegs.Count} " +
                        $"startBody={(msegs.Count > 0 ? msegs[0].bodyName : "none")} " +
                        $"supported={mp.Supported}" +
                        (mp.Supported
                            ? $" target={mp.TargetBody} parking={mp.DepartedFromHeliocentricPark}"
                            : $" reason='{mp.Reason}'") +
                        (splitDiag.ClauseFor(i) ?? string.Empty));
                }
            }

            if (!plan.Supported && TryReadCutTransfer(committed, memberIndices, bodyInfo, keepFirstLeg,
                    out ReaimMissionPlan cutPlan, out List<OrbitSegment> cutSegments, out int cutMemberIndex))
            {
                plan = cutPlan;
                transferSegments = cutSegments;
                supportedMemberIndex = cutMemberIndex;
                LogCutTransfer(mission, committed, plan, supportedMemberIndex);
            }

            // A flight that starts at a moon (todo REAIM-MOON-LAUNCH): the classifier refuses one whose
            // whole flight is a single recording, and aims one cut at the planet without knowing the
            // moon has to be in place.
            List<GhostPlaybackLogic.LoopCut> moonCuts = null;
            ReaimWindowPlanner.ReaimWindowSchedule? moonSchedule = forceFaithful
                ? null
                : ResolveMoonLaunch(
                    mission, committed, memberIndices, bodyInfo, extraction,
                    spanStartUT, spanEndUT, referenceUT,
                    ref plan, ref transferSegments, ref supportedMemberIndex, out moonCuts);

            // Diagnostic: dump the transfer member's segments + the classifier's transfer
            // measurement so a save reload reveals the recorded structure (which segment is the
            // transfer, where any loiter is, what the loiter detector + classifier see). Verbose,
            // one-shot per build.
            LogReaimDiagDump(mission, plan, transferSegments, gatheredCount, bodyInfo);

            // The per-member classify loop above runs UNCONDITIONALLY (also when the player forces
            // faithful playback), so the ReaimDiag verdicts still prove the member IS re-aim
            // supported - the forced-faithful line below is then the only difference from an
            // auto-engaged build.
            if (plan.Supported && !forceFaithful)
            {
                // Publish the transfer-member identity ONLY on the engaged path (see the
                // classify-loop comment: forced-faithful keeps the decline sentinel).
                transferMemberIndex = supportedMemberIndex;
                // Congruent-window schedule: the windows are RecordedDepartureUT + k*synodic
                // (the bodies' relative configuration recurs every synodic period), and each
                // window re-solves the transfer for the target's actual position using the
                // RECORDED tof - so the transfer stays congruent to the recorded one and fits
                // the recorded span exactly. Needs only the two solar orbital periods.
                double pOrigin = bodyInfo.OrbitPeriod(plan.LaunchBody);
                double pTarget = bodyInfo.OrbitPeriod(plan.TargetBody);

                List<GhostPlaybackLogic.LoopCut> cuts = moonSchedule.HasValue
                    ? moonCuts
                    : OutsideTheStay(
                        ReaimLoiterCompressor.ComputeCuts(transferSegments, bodyInfo.GravParameter), plan.KeptLeg);
                ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                    pOrigin, pTarget, plan.RecordedDepartureUT, plan.RecordedTransferTofSeconds,
                    spanStartUT, spanEndUT,
                    FirstDepartureNotBeforeUT(mission, plan, bodyInfo, cuts, spanStartUT, span, referenceUT));

                // A loop on the true windows whose launch turns where it stands has nothing to line up with
                // the planet's spin: no day of room before its first launch, no pad snap, no early launch. An
                // older loop keeps its clock and takes the turn alone (StampDepartureTurn).
                if (sched.Valid && !moonSchedule.HasValue && mission.LoopFliesTrueWindows
                    && Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn)
                {
                    plan.DepartureTurnInPlace = DecideDepartureTurn(
                        mission, tree, trip, committed, memberIndices, extraction, bodyInfo, plan, supportedMemberIndex,
                        spanStartUT, spanEndUT, fallMembers, sched, out _, out _).DepartureTurnInPlace;
                    if (TurnsInPlace(plan))
                        sched = ReaimWindowPlanner.Plan(
                            pOrigin, pTarget, plan.RecordedDepartureUT, plan.RecordedTransferTofSeconds,
                            spanStartUT, spanEndUT,
                            FirstDepartureNotBeforeUT(mission, plan, bodyInfo, cuts, spanStartUT, span, referenceUT));
                }

                if (sched.Valid)
                {
                    reaimPlan = plan;
                    reaimSchedule = sched;
                    // The synodic period dwarfs the recorded span, so the cadence is synodic and
                    // the mission is single-instance per window (overlap cadence >= span => never
                    // overlaps). The faithful zero-drift schedule does not apply to re-aim.
                    phaseAnchorUT = sched.PhaseAnchorUT;
                    effectiveCadence = Math.Max(span, sched.CadenceSeconds);
                    effectiveOverlapCadence = effectiveCadence;
                    relaunchSchedule = null;

                    // Loiter compression (docs/dev/plans/reaim-loiter-compression.md): the
                    // recorded mission usually parks for a year or more waiting for the transfer
                    // window. For a SUPPLY-ROUTE loop that loiter must not replay, so excise every
                    // repeated parking orbit down to ~1 revolution. The cuts feed the shared span
                    // clock (TryComputeSpanLoopUT remaps loopUT to skip them); the phase anchor
                    // shifts LATER by the cut excised before the transfer departure so the launch
                    // still lands ~1 orbit before the (unchanged, absolute) synodic window. Empty
                    // cuts (no compressible loiter) leave the clock byte-identical to faithful.
                    // M-MIS-2 P4 (destination-loiter pre-landing trim): partition the transfer
                    // member's loiter runs so a recorded DESTINATION parking loiter can be
                    // re-timed jointly with the arrival hold (DestinationLoiterTrim) instead of
                    // disabling alignment (the shipped ArrivalHoldPlanner refusal). The
                    // launch-side cuts (runs ending at/before the SOI entry) are built at
                    // keepRevs=1 - byte-identical to today's launch-parking compression - and
                    // `cuts` (the full keepRevs=1 set) remains the byte-identical fallback when
                    // P4 does not apply. Scoped to a destination loiter in the classified
                    // transfer member; a same-launch chain continuation that records the parking
                    // in a SEPARATE member is the documented follow-up (plan B1: gather across
                    // VesselLaunchIdentity.RecordingsShareLaunch members, the M4b pattern).
                    List<ReaimLoiterCompressor.LoiterRun> loiterRuns =
                        ReaimLoiterCompressor.DetectRuns(transferSegments, bodyInfo.GravParameter);
                    List<GhostPlaybackLogic.LoopCut> launchSideCuts =
                        OutsideTheStay(BuildLaunchSideKeepOneCuts(loiterRuns, plan.RecordedArrivalUT), plan.KeptLeg);
                    // Apply only when the cuts leave a POSITIVE compressed span. keepRevs >= 1
                    // already guarantees each cutLength < its run duration (so totalCut < span),
                    // but gate on it explicitly to match TryComputeSpanLoopUT's effectiveSpan
                    // check: that gate falls back to the identity remap when totalCut >= span, so
                    // applying the anchor shift here without the same gate would produce a
                    // shifted-but-uncompressed clock in the (unreachable) degenerate case.
                    // Diagnostic: dump each cut (cross-reference start with the seg# dump above to
                    // see which run was excised, and whether the transfer arc was wrongly cut).
                    LogReaimPerCutDump(cuts);

                    if (cuts.Count > 0 && GhostPlaybackLogic.TotalCutLength(cuts) < span)
                    {
                        double cutBeforeDeparture = plan.RecordedDepartureUT
                            - GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, cuts);
                        phaseAnchorUT = sched.PhaseAnchorUT + cutBeforeDeparture;
                        loiterCuts = cuts;
                    }

                    // A flight that starts at a moon (owner ruling 2026-12-22): its launch goes to the
                    // whole moon orbit nearest the window. Nothing in it is fixed to the planet's ground
                    // (MoonLaunchPlanner.DecideDecline), so the pad snap, the landing reserve and the
                    // launch hold below have nothing to align and stay off.
                    bool moonLaunchEngaged = moonSchedule.HasValue;
                    if (moonLaunchEngaged)
                    {
                        sched = moonSchedule.Value;
                        reaimSchedule = sched;
                        phaseAnchorUT = sched.PhaseAnchorUT; // carries the cuts already
                        effectiveCadence = sched.CadenceSeconds;
                        effectiveOverlapCadence = effectiveCadence;
                    }

                    // Launch-pad alignment (option 1, departure side). Snap the (now loiter-shifted)
                    // launch to the launch body's recorded rotation phase so the body-fixed ascent
                    // replays from the pad EXACTLY as recorded and feeds the recorded inertial parking
                    // orbit + escape with no seam (the atmo-exit -> circular-orbit misalignment the
                    // playtest flagged). Quantizes the cadence + the schedule's window spacing to the
                    // same sidereal day so EVERY relaunch stays aligned, and moves the departure offset
                    // by the same delta so the window-index <-> launch mapping the resolver uses is
                    // preserved. Identity for a non-rotating launch body.
                    double launchRotationPeriod = bodyInfo.RotationPeriod(plan.LaunchBody);
                    // A kept first leg launches on the exact best day: the early launch lines it up. A launch
                    // that turns where it stands has no pad.
                    ReaimWindowPlanner.PadAlignResult pad = moonLaunchEngaged || plan.KeptLeg != null || TurnsInPlace(plan)
                        ? default(ReaimWindowPlanner.PadAlignResult)
                        : ReaimWindowPlanner.PadAlignLaunch(
                            phaseAnchorUT, effectiveCadence,
                            sched.FirstDepartureUT, sched.SynodicPeriodSeconds,
                            spanStartUT, launchRotationPeriod, referenceUT);

                    TryFlyTrueWindows(
                        mission, tree, trip, committed, memberIndices, extraction, bodyInfo, plan, transferMemberIndex,
                        spanStartUT, spanEndUT, fallMembers, launchSideCuts, loiterCuts, span,
                        launchRotationPeriod, ref sched, ref pad, ref phaseAnchorUT, out string keepsWholeDays, roomToWaitAtTarget);

                    // Landing room reserve (W1 landings PR M, owner ruling 2026-12-19): a looped
                    // landing on the rotation hold whose whole wait (one target day, plus the
                    // launch-day term) does not fit today's cadence flies every k-th window
                    // instead, k the smallest that fits, so no flown window clamps its hold. Every
                    // other unit keeps today's cadence byte-identical. The unreserved clock (today's
                    // cadence and anchor) rides the unit so a supply route's cursors counted on it
                    // can be carried over (RouteOrchestrator.ReconcileCursorClock).
                    // Today's unit, kept so the reserve can be undone once the final arrival hold
                    // is known (UndoLandingCadenceReserve below).
                    ReaimWindowPlanner.ReaimWindowSchedule preReserveSched = sched;
                    ReaimWindowPlanner.PadAlignResult preReservePad = pad;
                    double preReserveAnchorUT = phaseAnchorUT;
                    double preReserveCadence = effectiveCadence;
                    if (!moonLaunchEngaged && roomToWaitAtTarget) TryReserveLandingHoldRoom(
                        mission.Name, extraction, plan, transitedBodyRotationMode, bodyInfo,
                        launchSideCuts, loiterCuts, span, spanStartUT, referenceUT,
                        launchRotationPeriod, ref sched, ref pad, ref phaseAnchorUT,
                        ref effectiveCadence, ref effectiveOverlapCadence,
                        ref unreservedCadenceSeconds, ref unreservedPhaseAnchorUT);
                    reaimSchedule = sched;
                    if (pad.Applied && keepsWholeDays != null && !SuppressLogging)
                        ParsekLog.Info("Reaim", keepsWholeDays);
                    if (pad.Applied)
                    {
                        phaseAnchorUT = pad.PhaseAnchorUT;
                        effectiveCadence = pad.CadenceSeconds;
                        effectiveOverlapCadence = effectiveCadence;
                        sched.FirstDepartureUT = pad.FirstDepartureUT;
                        sched.SynodicPeriodSeconds = pad.SynodicPeriodSeconds;
                        sched.CadenceSeconds = pad.CadenceSeconds;
                        reaimSchedule = sched; // re-store the pad-aligned schedule the resolver reads
                        if (!SuppressLogging)
                        {
                            var pic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' PAD-ALIGN launch to " +
                                $"{plan.LaunchBody} rotation: siderealDay={launchRotationPeriod.ToString("F1", pic)}s " +
                                $"launchShift={pad.DeltaSeconds.ToString("F1", pic)}s " +
                                $"phaseAnchor={phaseAnchorUT.ToString("R", pic)} " +
                                $"cadence={effectiveCadence.ToString("R", pic)} " +
                                $"(launch-recLaunch)/day=" +
                                $"{((phaseAnchorUT - spanStartUT) / launchRotationPeriod).ToString("F3", pic)}");
                        }
                    }

                    // Per-loop LAUNCH ALIGNMENT gate (docs/dev/design-reaim-launch-hold-seam.md 6.3):
                    // engage the borrow-at-launch / repay-at-SOI-exit shift that closes the
                    // launch->escape render seam ONLY when PadAlignLaunch declined (cadence != synodic,
                    // the span>=synodic regime PadAlignLaunch bails on). When pad.Applied (cadence ==
                    // synodic) the pad is already globally aligned, so it must stay off (no
                    // double-correction). plan.Supported (a re-aim mission with a recorded launch-body
                    // parking orbit preceding the heliocentric leg) is the body-fixed-launch-leg
                    // precondition: a member starting already in orbit or a chained continuation with no
                    // ascent never classifies Supported with a launch-body ParkingOrbit at spanStart, so
                    // it never engages a no-op shift. The SOI-exit boundary (plan.RecordedSoiExitUT, the
                    // launch-body->heliocentric handoff) must be finite and strictly inside the span
                    // before the arrival, since the delta_N repay coast hold is inserted there. T_sid is
                    // the same rotation period PadAlignLaunch consumed; a degenerate (non-rotating)
                    // period makes ComputePerLoopLaunchAdvanceSeconds return 0, so the gate ordering is
                    // safe either way.
                    bool soiExitValid = !double.IsNaN(plan.RecordedSoiExitUT)
                        && !double.IsInfinity(plan.RecordedSoiExitUT)
                        && plan.RecordedSoiExitUT > spanStartUT
                        && plan.RecordedSoiExitUT < plan.RecordedArrivalUT;
                    if (!pad.Applied && !moonLaunchEngaged && !TurnsInPlace(plan) && plan.Supported && soiExitValid)
                    {
                        launchHoldEngaged = true;
                        launchHoldRotationPeriod = launchRotationPeriod;
                        launchHoldSoiExitUT = plan.RecordedSoiExitUT;
                        if (!SuppressLogging)
                        {
                            var lic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' LAUNCH HOLD engaged to " +
                                $"{plan.LaunchBody} rotation (PadAlignLaunch declined -> per-loop launch advance / SOI-exit repay; " +
                                $"the boundary-overlap launch render closes the launch->escape seam on EVERY loop, including the " +
                                $"zero-slack loops the cap previously left open, via a secondary in-SOI ghost): " +
                                $"siderealDay={launchRotationPeriod.ToString("F1", lic)}s " +
                                $"soiExit={launchHoldSoiExitUT.ToString("R", lic)} " +
                                $"phaseAnchor={phaseAnchorUT.ToString("R", lic)} " +
                                $"cadence={effectiveCadence.ToString("R", lic)}");
                        }
                    }
                    else if (!pad.Applied && !moonLaunchEngaged && !TurnsInPlace(plan) && plan.Supported && !SuppressLogging)
                    {
                        var lic = CultureInfo.InvariantCulture;
                        ParsekLog.Verbose("Reaim",
                            $"MissionLoopUnit: mission='{mission.Name}' LAUNCH HOLD declined " +
                            $"(SOI-exit boundary invalid): soiExit={plan.RecordedSoiExitUT.ToString("R", lic)} " +
                            $"spanStart={spanStartUT.ToString("R", lic)} arrival={plan.RecordedArrivalUT.ToString("R", lic)} " +
                            "- staying on faithful in-SOI render (seam remains)");
                    }

                    if (!SuppressLogging)
                    {
                        var ric = CultureInfo.InvariantCulture;
                        double totalCut = GhostPlaybackLogic.TotalCutLength(loiterCuts);
                        double recordedSpan = spanEndUT - spanStartUT;
                        ParsekLog.Info("Reaim",
                            $"MissionLoopUnit: mission='{mission.Name}' ENGAGED re-aim " +
                            $"{plan.LaunchBody}->{plan.TargetBody} via {plan.CommonAncestor}; " +
                            $"{ReaimWindowPlanner.Describe(sched)} " +
                            $"phaseAnchor={phaseAnchorUT.ToString("R", ric)} " +
                            $"cadence={effectiveCadence.ToString("R", ric)} " +
                            $"loiterCuts={(loiterCuts?.Count ?? 0).ToString(ric)} " +
                            $"cutSeconds={totalCut.ToString("F0", ric)} " +
                            $"compressedSpan={(recordedSpan - totalCut).ToString("F0", ric)}" +
                            $"/{recordedSpan.ToString("F0", ric)}");
                    }

                    // DESCENT TRIGGER decision (docs/dev/plans/reaim-descent-trigger.md). Taken before the
                    // arrival hold below, because on the parking path the hold's whole-loiter retry
                    // applies only where this trigger does not time the landing; it reads recorded data
                    // only (no hold, no cadence, no cut), and the engagement follows the hold. A re-aim
                    // looped landing whose re-aimed transfer arrives EARLIER than recorded
                    // (captureShift < 0) shifts the destination parking/capture conics ~|captureShift|
                    // earlier (PR #1177) to meet the early transfer, opening a gap before the body-fixed
                    // descent - the icon used to sit frozen across it while the descent drew at the wrong
                    // rotation. Engage the trigger so the descent member's head detaches from the loop
                    // clock and re-anchors to the first rotation-aligned moment after the icon reaches the
                    // parking-orbit deorbit point. Gated DIRECTLY on the destination parking loiter run,
                    // NOT on the arrival-hold path: a landing whose recording extracts no destination
                    // ROTATION constraint still mis-renders, and that path then never fires (the live log
                    // showed zero ARRIVAL HOLD lines for the failing subject). captureShift is the
                    // build-time equivalent of the per-window resolver value (newArrival - recordedArrival
                    // ~= HohmannTof - recordedTof), ~constant across loops. Sentinels (-1 / NaN) keep every
                    // other unit byte-identical.
                    ReaimLoiterCompressor.LoiterRun descentRun = default(ReaimLoiterCompressor.LoiterRun);
                    bool foundDescentRun = false;
                    for (int dr = 0; dr < loiterRuns.Count; dr++)
                    {
                        ReaimLoiterCompressor.LoiterRun run = loiterRuns[dr];
                        // The destination parking loiter = the target-body run after arrival with the most
                        // recorded revolutions (the deorbit follows it). A launch-side depot run ends
                        // before arrival and is excluded.
                        if (run.BodyName == plan.TargetBody && run.EndUT > plan.RecordedArrivalUT
                            && run.WholeRevs >= 1
                            && !double.IsNaN(run.PeriodSeconds) && run.PeriodSeconds > 0.0
                            && (!foundDescentRun || run.WholeRevs > descentRun.WholeRevs))
                        {
                            descentRun = run;
                            foundDescentRun = true;
                        }
                    }
                    double descTrot = bodyInfo.RotationPeriod(plan.TargetBody);
                    double descGeomTof = TransferWindowMath.HohmannTransferTimeSeconds(
                        ReaimClassifier.HeliocentricSemiMajorAxis(plan.LaunchBody, plan.CommonAncestor, bodyInfo),
                        ReaimClassifier.HeliocentricSemiMajorAxis(plan.TargetBody, plan.CommonAncestor, bodyInfo),
                        bodyInfo.GravParameter(plan.CommonAncestor));
                    // The geometric shift is what the resolver applies to the capture conics on the
                    // heliocentric PARKING path only; a direct transfer departs from the launch body's
                    // centre and its conics are drawn at their recorded times (shift 0). The trigger
                    // keeps the geometric shift on the direct path only where the fence below keeps
                    // today's trigger (no hold that aligns this arrival, or no room for it).
                    double descGeomShift = double.IsNaN(descGeomTof)
                        ? double.NaN : descGeomTof - plan.RecordedTransferTofSeconds;
                    bool descDirectPath = ReaimSegmentAssembler.DepartsFromLaunchBodyCenter(
                        plan.DepartedFromHeliocentricPark);
                    double descCaptureShift = descGeomShift;

                    // SEAM = the transfer member's last (max-endUT) non-predicted target-body OrbitSegment
                    // end. This is where the in-orbit capture/parking/deorbit-transition conics end and the
                    // separate body-fixed approach members begin; it is the descent clip's re-anchor point
                    // (RecordedDeorbitUT). NOT descentRun.EndUT (the PARKING-loiter end, which is earlier and
                    // mid-conic - the deorbit-transition orbits seg#13-17 continue past it). conicEnd =
                    // RecordedDeorbitUT + captureShift then lands on the SHIFTED conic's end (PR #1177).
                    double seamUT = double.NaN;
                    if (transferSegments != null)
                    {
                        for (int s = 0; s < transferSegments.Count; s++)
                        {
                            OrbitSegment seg = transferSegments[s];
                            if (!seg.isPredicted && seg.bodyName == plan.TargetBody
                                && (double.IsNaN(seamUT) || seg.endUT > seamUT))
                                seamUT = seg.endUT;
                        }
                    }

                    // DESCENT MEMBER SET = the post-parking body-fixed approach members (the chain tail on
                    // the target body starting at/after the seam). A re-aim looped arrival continues PAST the
                    // destination arrival as one or more SEPARATE committed recordings (each a member); they
                    // all share ONE re-anchored clip and ONE trigger, each rendering only its own window
                    // slice. Identification is pure (DescentTrigger.SelectDescentMemberIndices); the EPS
                    // tolerates sub-second seam jitter.
                    const double descentSeamEpsSeconds =
                        Parsek.Reaim.DescentTrigger.DefaultSeamEpsSeconds;
                    var descentArrivalInfos =
                        new List<Parsek.Reaim.DescentTrigger.MemberArrivalInfo>(memberIndices.Count);
                    for (int mi2 = 0; mi2 < memberIndices.Count; mi2++)
                    {
                        int midx = memberIndices[mi2];
                        if (midx < 0 || midx >= committed.Count)
                            continue;
                        double mStart = memberWindowByIndex.TryGetValue(
                                midx, out GhostPlaybackLogic.LoopUnit.MemberWindow mw)
                            ? mw.StartUT
                            : committed[midx].StartUT;
                        descentArrivalInfos.Add(new Parsek.Reaim.DescentTrigger.MemberArrivalInfo(
                            midx, mStart, MemberStartBody(committed[midx])));
                    }
                    int[] descentSet = Parsek.Reaim.DescentTrigger.SelectDescentMemberIndices(
                        descentArrivalInfos, seamUT, plan.TargetBody, descentSeamEpsSeconds);

                    // The descent set's per-member windows (sorted by start) drive DescentEndUT and the
                    // contiguity / seam guards. DescentEndUT = the LAST descent member's recorded EndUT
                    // (NOT spanEndUT, which can include route-excluded intervals).
                    var descentWindows =
                        new List<GhostPlaybackLogic.LoopUnit.MemberWindow>(descentSet.Length);
                    for (int k = 0; k < descentSet.Length; k++)
                        if (memberWindowByIndex.TryGetValue(
                                descentSet[k], out GhostPlaybackLogic.LoopUnit.MemberWindow mw2))
                            descentWindows.Add(mw2);
                    descentWindows.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));

                    // Build-time engage/decline decision (contiguity / seam-match / conic-region safety
                    // gates) extracted to the pure, xUnit-tested DescentTrigger.EvaluateEngage so a
                    // regression in any guard is caught by CI. descentWindows is ascending by StartUT.
                    Parsek.Reaim.DescentTrigger.DescentEngageDecision descentDecision =
                        Parsek.Reaim.DescentTrigger.EvaluateEngage(
                            foundDescentRun, descentWindows, descentSet.Length, seamUT,
                            descCaptureShift, descTrot, plan.RecordedSoiExitUT, descentSeamEpsSeconds);
                    bool parkingTriggerTimesArrival = !descDirectPath && descentDecision.Engage;

                    // Destination-SOI arrival alignment (re-aim cross-parent arrival): the loop-clock
                    // arrival HOLD that defers the in-SOI replay so the destination-side phase recurs
                    // to recorded - the destination's ROTATION at the deorbit for a landing, or the
                    // destination STATION's orbital phase at the SOI entry for an orbit-rendezvous
                    // (M4c Tier 2, T_station for T_rot). None (hold 0) for rotation alignment off /
                    // an unsupported destination (incl. the D8 dual-constraint shapes, which carry
                    // the amber reason) / an orbit-only no-station arrival, leaving the span clock
                    // byte-identical. extraction is in scope; phaseAnchorUT + loiterCuts are final
                    // (post pad-align).
                    // M-MIS-2 P4: a Supported landing whose destination parking loiter would
                    // otherwise trip the ArrivalHoldPlanner refusal takes the joint trim+hold
                    // path - re-time the destination loiter (keepRevs) so the deorbit aligns,
                    // and assemble the final cuts = launch-side cuts + the re-timed destination
                    // cut. EVERY other shape (no destination loiter, station, orbit-only, Drop,
                    // unsupported, degenerate) returns None and falls through to the shipped
                    // ComputeArrivalHold with `loiterCuts == cuts`, byte-identical to today.
                    DestinationLoiterTrim.DestinationLoiterTrimResult destTrim =
                        TrySolveDestinationLoiterTrim(
                            extraction, plan, loiterRuns, launchSideCuts, phaseAnchorUT,
                            spanStartUT, span, transitedBodyRotationMode, bodyInfo);
                    // The re-timer lines the planet up from its cut on. A flight that goes through the air and
                    // back to space is drawn over the ground on both sides of any cut
                    // (OrbitArrivalTurn.AirPass.cs), so every parking orbit there stays whole where the cadence
                    // has room for it (one that stays in orbit after a low pass: only where the turn takes it).
                    if (KeepLoiterAfterAirPassWhole(
                            mission, tree, structure, committed, memberIndices, transferMemberIndex, extraction, plan, destTrim,
                            loiterCuts, launchSideCuts, transitedBodyRotationMode, phaseAnchorUT, spanStartUT,
                            spanEndUT, bodyInfo, effectiveCadence, span,
                            launchHoldEngaged ? launchHoldRotationPeriod : double.NaN,
                            descDirectPath, descentDecision.Engage, roomToWaitAtTarget,
                            out ArrivalHoldPlanner.ArrivalHoldResult wholeHold,
                            out IReadOnlyList<GhostPlaybackLogic.LoopCut> wholeCuts))
                    {
                        arrivalHold = wholeHold;
                        loiterCuts = wholeCuts;
                    }
                    else if (destTrim.Applied)
                    {
                        destTrim = ServeTheLanding(
                            mission.Name, destTrim, committed, memberIndices, memberWindowByIndex, extraction, plan,
                            loiterRuns, launchSideCuts, phaseAnchorUT, spanStartUT, span, transitedBodyRotationMode,
                            bodyInfo, effectiveCadence, launchHoldEngaged ? launchHoldRotationPeriod : double.NaN,
                            parkingTriggerTimesArrival, roomToWaitAtTarget);
                        retimedForUT = destTrim.ServedUT;
                        // Reassigning loiterCuts here is consistent with the cutBeforeDeparture
                        // phase-anchor shift already computed from the full `cuts`: every cut that
                        // differs between `cuts` and `p4Cuts` (the dropped post-arrival keepRevs=1
                        // dest cut, the re-timed dest cut) starts at/after the SOI entry, hence
                        // after the departure, so it contributes 0 to CompressSpanUT(departureUT)
                        // and the shift is identical either way.
                        var p4Cuts = new List<GhostPlaybackLogic.LoopCut>(launchSideCuts);
                        if (destTrim.HasDestinationCut)
                            p4Cuts.Add(destTrim.DestinationCut);
                        loiterCuts = p4Cuts;
                        // None-based construction so the joint-hold fields keep their documented
                        // NaN/0 "not joint" sentinels (a bare object initializer would zero them).
                        arrivalHold = ArrivalHoldPlanner.ArrivalHoldResult.None;
                        arrivalHold.HoldSeconds = destTrim.HoldSeconds;
                        arrivalHold.HoldAtUT = destTrim.HoldAtUT;
                        arrivalHold.AlignPeriodSeconds = destTrim.AlignPeriodSeconds;
                        arrivalHold.Applied = true;
                        if (!SuppressLogging)
                        {
                            var aic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' ARRIVAL HOLD dest={plan.TargetBody} " +
                                $"kind=rotation keepRevs={destTrim.DestinationKeepRevs.ToString(aic)}/" +
                                $"{destTrim.DestinationWholeRevs.ToString(aic)} " +
                                $"cutLen={(destTrim.HasDestinationCut ? destTrim.DestinationCut.LengthSeconds.ToString("F0", aic) : "0")}s " +
                                $"Talign={destTrim.AlignPeriodSeconds.ToString("R", aic)}s " +
                                $"hold={destTrim.HoldSeconds.ToString("R", aic)}s at " +
                                $"recordedArrivalUT={plan.RecordedArrivalUT.ToString("R", aic)} " +
                                $"(re-timed destination loiter, mode={transitedBodyRotationMode})");
                        }
                    }
                    else
                    {
                        // Moon configuration hold (a lone moon after the planet arrival, or the
                        // M-MIS-6 multi-moon tour): every moon encounter is aligned by ONE hold at
                        // the SOI entry, which holds only while the recorded in-SOI timeline is
                        // rigid, so the hold is tried with the destination loiter whole (launch-side
                        // cuts only; the phase anchor shift above counts cuts before the departure
                        // only). When that hold still declines, the original cuts come back so the
                        // loop at least keeps its compressed loiter. Every other shape runs the
                        // shipped ComputeArrivalHold on the cuts unchanged.
                        arrivalHold = ComputeArrivalHoldKeepingMoonLoiterWhole(
                            mission.Name, extraction, plan, loiterCuts, launchSideCuts,
                            transitedBodyRotationMode, phaseAnchorUT, spanStartUT, bodyInfo,
                            sched.SynodicPeriodSeconds, effectiveCadence, span, out loiterCuts);
                        // W1 landings A2 (and S2 for the parking path): a landing or station dock whose
                        // plain hold refused a destination loiter cut, and whose descent no parking-path
                        // trigger times, retries it with that loiter whole.
                        arrivalHold = RetryPlainHoldKeepingDestinationLoiterWhole(
                            mission.Name, extraction, plan, arrivalHold, loiterCuts, launchSideCuts,
                            transitedBodyRotationMode, phaseAnchorUT, spanStartUT, bodyInfo,
                            effectiveCadence, span,
                            launchHoldEngaged ? launchHoldRotationPeriod : double.NaN,
                            parkingTriggerTimesArrival,
                            out loiterCuts, roomToWaitAtTarget);
                        if (arrivalHold.Applied && !SuppressLogging)
                        {
                            var aic = CultureInfo.InvariantCulture;
                            string kind = arrivalHold.IsConfigHold
                                ? "config"
                                : arrivalHold.IsJointHold
                                    ? "joint" : (arrivalHold.IsStationHold ? "station" : "rotation");
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' ARRIVAL HOLD dest={plan.TargetBody} " +
                                $"kind={kind} " +
                                (arrivalHold.IsStationHold
                                    ? $"pid={arrivalHold.AlignAnchorPid.ToString(aic)} "
                                    : "") +
                                $"Talign={arrivalHold.AlignPeriodSeconds.ToString("R", aic)}s " +
                                (arrivalHold.IsJointHold
                                    ? $"Trot={arrivalHold.JointSecondaryPeriodSeconds.ToString("R", aic)}s " +
                                      $"rotTol={arrivalHold.JointSecondaryToleranceSeconds.ToString("F1", aic)}s " +
                                      $"budget={arrivalHold.JointMaxWholeHoldPeriods.ToString(aic)} " +
                                      $"k={arrivalHold.JointChosenWindowK.ToString(aic)} " +
                                      $"residual={arrivalHold.JointResidualSeconds.ToString("F1", aic)}s "
                                    : "") +
                                (arrivalHold.IsConfigHold
                                    ? $"moons={arrivalHold.ConfigMoonCount.ToString(aic)} " +
                                      $"alignedWindows={arrivalHold.ConfigAlignedWindowHorizon.ToString(aic)} " +
                                      $"window1Residual={arrivalHold.ConfigFirstWindowResidualSeconds.ToString("F1", aic)}s "
                                    : "") +
                                $"hold={arrivalHold.HoldSeconds.ToString("R", aic)}s at " +
                                $"recordedArrivalUT={plan.RecordedArrivalUT.ToString("R", aic)} " +
                                $"(aligns the {(arrivalHold.IsConfigHold ? (arrivalHold.ConfigMoonCount == 1 ? "moon orbital" : "multi-moon configuration") : arrivalHold.IsJointHold ? "station orbital + landing rotation" : arrivalHold.IsStationHold ? "station orbital" : "deorbit rotation")} " +
                                $"phase{(arrivalHold.IsJointHold || arrivalHold.IsConfigHold ? "s" : "")}, mode={transitedBodyRotationMode})");
                        }
                    }

                    // The reserve makes room for the rotation hold only; a landing whose final hold
                    // is not applied (a destination cut the trim cannot re-time, e.g. a capture
                    // ellipse then a one-revolution lower orbit) gets today's unit back: today's
                    // cadence and anchor, pad alignment, launch hold and no unreserved clock. The
                    // hold is not recomputed: its refusal reads the cuts and the destination shape,
                    // not the anchor or the cadence. Runs before the descent trigger's fence reads
                    // the arrival hold, the cadence and the launch hold.
                    if (!double.IsNaN(unreservedCadenceSeconds) && !arrivalHold.Applied)
                    {
                        UndoLandingCadenceReserve(
                            mission.Name, plan.TargetBody, preReserveSched, preReservePad,
                            preReserveAnchorUT, preReserveCadence,
                            plan.Supported && soiExitValid && !TurnsInPlace(plan), launchRotationPeriod, plan.RecordedSoiExitUT,
                            ref sched, ref phaseAnchorUT, ref effectiveCadence, ref effectiveOverlapCadence,
                            ref launchHoldEngaged, ref launchHoldRotationPeriod, ref launchHoldSoiExitUT,
                            ref unreservedCadenceSeconds, ref unreservedPhaseAnchorUT);
                        reaimSchedule = sched;
                    }

                    // A parking-path trigger times the landing from the window's shifted conic end and
                    // leaves the arrival hold out of that time. The two agree while the shift is 0 (a
                    // faithful window) or moves the conic end before the hold's place on the clock (the
                    // SOI entry). In between, a hold would freeze the ship at the SOI edge while the
                    // trigger starts its descent, up to a target day early, so the hold is given up and
                    // the ship waits for its site in the parking orbit instead. The cuts, and a cadence
                    // reserved for the wait, stay: the trigger waits up to the same target day.
                    if (parkingTriggerTimesArrival && ParkingTriggerDisplacesArrivalHold(
                            arrivalHold, descCaptureShift, seamUT))
                    {
                        if (!SuppressLogging)
                        {
                            var phic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("ReaimDescent",
                                $"MissionLoopUnit: mission='{mission.Name}' arrival hold given up path=parking " +
                                $"reason=trigger-times-landing dest={plan.TargetBody} " +
                                $"hold={arrivalHold.HoldSeconds.ToString("R", phic)}s " +
                                $"captureShift={descCaptureShift.ToString("R", phic)}s " +
                                $"entryToDeorbit={(seamUT - arrivalHold.HoldAtUT).ToString("R", phic)}s " +
                                "(the ship waits in its parking orbit, not at the SOI edge)");
                        }
                        arrivalHold = ArrivalHoldPlanner.ArrivalHoldResult.None;
                    }

                    // DIRECT-PATH FENCE (W1 landings PR A, todo REAIM-DIRECT-DESCENT-TRIGGER-EARLY): on
                    // the direct path the geometric shift times the trigger off a conic end the drawn
                    // conics never reach, so the descent or docking approach plays before the ship
                    // arrives. The trigger is left off only where the unit's arrival hold aligns this
                    // arrival and fits the cadence (DescentTrigger.DecideDirectPathTrigger); everywhere
                    // else it stays engaged on the geometric shift, today's early play at the recorded
                    // site, with one line naming why.
                    Parsek.Reaim.DescentTrigger.DirectPathTriggerFence descFence =
                        Parsek.Reaim.DescentTrigger.DirectPathTriggerFence.ParkingPath;
                    string descFenceShape = null;
                    double descFenceCompressedSpan = double.NaN;
                    double descFenceLaunchPeriod = launchHoldEngaged ? launchHoldRotationPeriod : double.NaN;
                    if (descDirectPath)
                    {
                        bool fenceLanding = false;
                        bool fenceStationDock = false;
                        if (descentDecision.Engage)
                        {
                            DestinationConstraintExtractor.DestinationConstraintSet fenceDestSet =
                                DestinationConstraintExtractor.ExtractDestinationConstraints(
                                    extraction.Constraints, plan.TargetBody, bodyInfo);
                            fenceLanding = fenceDestSet.HasLandingRotation;
                            fenceStationDock = fenceDestSet.HasStation && !fenceDestSet.HasLandingRotation;
                            descFenceShape = fenceLanding
                                ? (fenceDestSet.HasStation ? "landing+station" : "landing")
                                : (fenceStationDock ? "dock" : "orbit");
                            double fenceTotalCut = GhostPlaybackLogic.TotalCutLength(loiterCuts);
                            descFenceCompressedSpan = (fenceTotalCut > 0.0 && fenceTotalCut < span)
                                ? span - fenceTotalCut : span;
                        }
                        descFence = Parsek.Reaim.DescentTrigger.DecideDirectPathTrigger(
                            true, descentDecision.Engage, arrivalHold, fenceLanding, fenceStationDock,
                            descFenceCompressedSpan, descFenceLaunchPeriod, effectiveCadence, roomToWaitAtTarget);
                        if (!Parsek.Reaim.DescentTrigger.KeepsGeometricShift(descFence))
                        {
                            descCaptureShift = 0.0;
                            descentDecision = Parsek.Reaim.DescentTrigger.EvaluateEngage(
                                foundDescentRun, descentWindows, descentSet.Length, seamUT,
                                descCaptureShift, descTrot, plan.RecordedSoiExitUT, descentSeamEpsSeconds);
                        }
                        if (descFence != Parsek.Reaim.DescentTrigger.DirectPathTriggerFence.NotEngaged
                            && !SuppressLogging)
                        {
                            var fic = CultureInfo.InvariantCulture;
                            bool kept = Parsek.Reaim.DescentTrigger.KeepsGeometricShift(descFence);
                            string reason = descFence == Parsek.Reaim.DescentTrigger.DirectPathTriggerFence.KeepNoRoom
                                ? "no-room" : "no-hold";
                            ParsekLog.Info("ReaimDescent",
                                $"MissionLoopUnit: mission='{mission.Name}' descent trigger " +
                                (kept ? $"kept path=direct reason={reason} " : "left path=direct reason=hold ") +
                                $"dest={plan.TargetBody} shape={descFenceShape} " +
                                $"hold={Parsek.Reaim.DescentTrigger.DescribeArrivalHoldKind(arrivalHold)} " +
                                $"Talign={arrivalHold.AlignPeriodSeconds.ToString("R", fic)}s " +
                                $"compressedSpan={descFenceCompressedSpan.ToString("R", fic)} " +
                                $"launchHold={descFenceLaunchPeriod.ToString("R", fic)}s " +
                                $"cadence={effectiveCadence.ToString("R", fic)} " +
                                $"geomShift={descGeomShift.ToString("R", fic)}s " +
                                $"appliedShift={descCaptureShift.ToString("R", fic)}s " +
                                (kept
                                    ? "(today's early play at the recorded site)"
                                    : "(the arrival hold times the descent after the arrival)"));
                        }
                    }
                    double descentSetEndUT = descentDecision.SetEndUT;
                    double descentSetMinStartUT = descentDecision.SetMinStartUT;
                    double conicEndRecorded = seamUT + descCaptureShift; // for the engage log line below
                    bool descentEngage = descentDecision.Engage;
                    plan.ParkingKeepsRecordedFlightTime = plan.DepartedFromHeliocentricPark && !descentEngage
                        && ReaimWindowPlanner.IsUnderOneRevolution(plan.RecordedTransferTofSeconds,
                            plan.HeliocentricLeg.semiMajorAxis, bodyInfo.GravParameter(plan.CommonAncestor));
                    if (plan.ParkingKeepsRecordedFlightTime)
                    {
                        reaimPlan = plan;
                        if (!SuppressLogging)
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' parking path keeps the recorded flight time " +
                                $"dest={plan.TargetBody} " +
                                $"tof={plan.RecordedTransferTofSeconds.ToString("R", CultureInfo.InvariantCulture)}s " +
                                $"geomShift={descGeomShift.ToString("R", CultureInfo.InvariantCulture)}s " +
                                "(no descent trigger: the approach plays at its recorded times)");
                    }
                    if (descentEngage)
                    {
                        descentMemberIndices = descentSet;
                        descentRecordedDeorbitUT = seamUT;
                        descentEndUT = descentSetEndUT;
                        descentRotationPeriod = descTrot;
                        descentLoiterPeriod = descentRun.PeriodSeconds;
                        descentCaptureShift = descCaptureShift;
                        // S4 arrival re-stitch eligibility (docs/dev/plans/reaim-s4-arrival-restitch.md):
                        // ONLY the Supported single-destination LANDING profile is eligible. The descent
                        // trigger alone is NOT a landing discriminator - it also serves ORBITAL
                        // rendezvous/dock approaches (SelectDescentMemberIndices covers both), and rotating
                        // a dock arrival would tear at the approach members (they carry no heliocentric
                        // leg, so the resolver leaves them UNROTATED) while a T_rot-based trigger offset is
                        // meaningless for a station-phase target. Require a destination LANDING ROTATION
                        // constraint (a recorded body-fixed surface arrival), no station anchor, and the
                        // rotation-alignment mode not Drop - the same discriminators the arrival-hold path
                        // uses. When eligible, stamp the plan copy the LoopUnit stores (the resolver reads
                        // unit.ReaimPlan, so the per-window rotation gate rides this flag) and record the
                        // transfer member's recording id so the descent trigger reads the per-window
                        // rotation back from the SAME resolver cache entry that renders it. Every other
                        // shape leaves both defaults (false / null) = byte-identical shipped behavior.
                        DestinationConstraintExtractor.DestinationConstraintSet s4DestSet =
                            DestinationConstraintExtractor.ExtractDestinationConstraints(
                                extraction.Constraints, plan.TargetBody, bodyInfo);
                        // The S4 rigid rotation acts ONLY on the target-body-bodied arrival segments
                        // (ReplaceHeliocentricLeg gates on s.bodyName == targetBody). So it is geometrically
                        // clean ONLY when the recorded arrival arc is ENTIRELY on the target body: anything
                        // else in the destination system that sits in that arc gets left un-rotated, opening
                        // a seam at its boundary.
                        //   - A destination STATION (HasStation): its rendezvous is anchored / T_station-phased,
                        //     not target-body-rotation-phased, and the joint hold (D8 dual) already aligns it;
                        //     rotating by theta/360*T_rot would desync it. Exclude via !HasStation.
                        //   - A SOI-ENTERED MOON (ConstrainedMoonCount > 0, e.g. Ike on a Duna landing that
                        //     threads it): the moon-bodied encounter segments are NOT rotated by S4, so the
                        //     rotated target approach would tear away from the recorded moon pass. Exclude via
                        //     ConstrainedMoonCount == 0, so S4 engages only for a clean target-body-only arc.
                        // Both are fail-closed-to-shipped: the arrival renders exactly as before.
                        bool s4LandingProfile = s4DestSet.Supported && s4DestSet.HasLandingRotation
                            && !s4DestSet.HasStation
                            && s4DestSet.ConstrainedMoonCount == 0
                            && transitedBodyRotationMode != TransitedBodyRotationMode.Drop;
                        if (s4LandingProfile)
                        {
                            plan.ArrivalRestitchEligible = true;
                            reaimPlan = plan;
                            transferMemberRecordingId =
                                transferMemberIndex >= 0 && transferMemberIndex < committed.Count
                                && committed[transferMemberIndex] != null
                                    ? committed[transferMemberIndex].RecordingId
                                    : null;
                        }
                        else if (!SuppressLogging)
                        {
                            ParsekLog.Verbose("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' S4 restitch NOT eligible " +
                                $"(clean target-body-only landing arc required: destSupported={s4DestSet.Supported} " +
                                $"hasLandingRotation={s4DestSet.HasLandingRotation} hasStation={s4DestSet.HasStation} " +
                                $"constrainedMoons={s4DestSet.ConstrainedMoonCount} " +
                                $"mode={transitedBodyRotationMode}) - shipped arrival render (descent trigger unaffected)");
                        }
                        // PARKING-conic end (Layer A of the loiter-gap render fix): the SHIFTED
                        // destination loiter run end. A loiter run (ReaimLoiterCompressor.DetectRuns)
                        // ends at the first > 5% sma step, so descentRun.EndUT is the parking conic's
                        // last sample = the deorbit point = the start of the first deorbit-transition
                        // OrbitSegment - but descentRun comes from the transfer member's RAW recorded
                        // segments, so descentRun.EndUT is in the UNSHIFTED recorded frame. The
                        // map-presence segment lookup runs against the RE-AIMED (captureShift-SHIFTED)
                        // effective segments at the loop-shifted sample UT, so the clamp boundary MUST be
                        // in the SHIFTED frame too: descentRun.EndUT + descCaptureShift. This is the SAME
                        // frame as conicEnd (= seamUT + descCaptureShift, the deorbit-arc end) and the
                        // same frame the effective-segment lookup effUT runs in; it lands on the SHIFTED
                        // parking-conic end (one segment EARLIER than conicEnd's deorbit-arc end), so the
                        // deorbit arc no longer leaks as the loiter orbit. Distinct from
                        // descentRecordedDeorbitUT = seamUT (the LAST target-body segment end, where the
                        // deorbit-transition conics finish - too late). descCaptureShift is the
                        // build-time captureShift (= descentCaptureShift above), so the shift sign/magnitude
                        // matches conicEnd exactly.
                        descentParkingConicEndUT = ComputeDescentParkingConicEndUT(
                            descentRun.EndUT, descCaptureShift, conicEndRecorded,
                            out bool parkingConicEndFrameMismatch);
                        // Frame-mismatch guard (the invariant behind two failed loiter fixes): the
                        // parking-conic end and conicEnd are BOTH in the shifted frame, and the parking
                        // conic must end BEFORE the deorbit-arc end (parkingConicEnd < conicEnd). If a
                        // future edit drops the captureShift from parkingConicEnd it lands in the unshifted
                        // ~2570 frame and EXCEEDS the shifted conicEnd, which this catches. Warn-only; it
                        // can only fire on a genuine frame regression (would have caught commit 0ba10f594).
                        if (parkingConicEndFrameMismatch)
                        {
                            ParsekLog.Warn("ReaimDescent", string.Format(CultureInfo.InvariantCulture,
                                "MissionLoopUnit: mission='{0}' parking-conic-end FRAME MISMATCH: "
                                + "parkingConicEnd={1:R} >= conicEnd={2:R} (must be EARLIER, in the same "
                                + "shifted frame; likely a missing captureShift on parkingConicEnd).",
                                mission.Name, descentParkingConicEndUT, conicEndRecorded));
                        }

                        // C1 engage bound (loiter-orbit-gap fix): the recorded UT of the FIRST
                        // deorbit-arc polyline leg the MAP renderer draws for this transfer member.
                        // Source it from the renderer's OWN leg builder over the SAME recording so it
                        // equals the Driver's leg.startUT to the UT — sourcing it from the first
                        // below-surface OrbitSegment.startUT instead is the WRONG quantity (the
                        // renderer's leg.startUT is the first non-orbital SAMPLE UT, not a segment
                        // boundary). A bodyInfo.Radius-backed surface provider reproduces
                        // IsOrbitSegmentBelowSurface byte-for-byte (same CelestialBody.Radius); a NULL
                        // gap sampler is safe (FillFramelessGapsFromConics only inserts points INTERIOR
                        // to a gap, never before the first sample, so leg.startUT is identical). Select
                        // the FIRST (min-startUT) leg matching the renderer's deorbit-tail predicate
                        // (leg.bodyName == TargetBody && leg.endUT > seam + captureShift &&
                        // leg.endUT <= seam + 1s) — the exact window the renderer pairs to the
                        // re-anchored deorbit head.
                        if (transferMemberIndex >= 0 && transferMemberIndex < committed.Count
                            && committed[transferMemberIndex] != null)
                        {
                            string targetBody = plan.TargetBody;
                            Parsek.Display.GhostTrajectoryPolylineRenderer.BodySurfaceProvider surf =
                                (string bn, out Parsek.Display.GhostTrajectoryPolylineRenderer.BodySurfaceInfo bi) =>
                                {
                                    bi = default(Parsek.Display.GhostTrajectoryPolylineRenderer.BodySurfaceInfo);
                                    double r = bodyInfo.Radius(bn);
                                    if (double.IsNaN(r) || double.IsInfinity(r) || r <= 0.0)
                                        return false;
                                    bi.radius = r;
                                    return true;
                                };
                            var deorbitLegs = Parsek.Display.GhostTrajectoryPolylineRenderer
                                .BuildLegsForRecording(committed[transferMemberIndex], surf, null);
                            const double deorbitTailEpsSeconds = 1.0; // matches ResolveTransferLegHeadUT eps
                            // The deorbit-arc leg the renderer rides as the descent tail is the one ENDING
                            // AT the seam (the transfer member's recorded trajectory terminates there, where
                            // the descent set takes over). Select it by MAX endUT <= seam+eps — NOT the
                            // min-startUT leg in a wide (seam+captureShift, seam] window, which grabbed an
                            // earlier ~12-parking-period approach leg and engaged C1 ~51k s too early (the
                            // loiter-line regression: the icon left the parking conic across most of the
                            // loiter, killing the parking line while no deorbit leg had drawn yet).
                            if (deorbitLegs != null)
                                descentFirstDeorbitLegStartUT = SelectDeorbitTailLegStartUT(
                                    deorbitLegs, targetBody, seamUT, deorbitTailEpsSeconds);
                            // Frame sanity (warn-only): the leg start must sit at or before the seam in
                            // the same UNSHIFTED frame; a value past the seam means a frame mix-up.
                            if (!double.IsNaN(descentFirstDeorbitLegStartUT)
                                && descentFirstDeorbitLegStartUT > seamUT + deorbitTailEpsSeconds)
                            {
                                ParsekLog.Warn("ReaimDescent", string.Format(CultureInfo.InvariantCulture,
                                    "MissionLoopUnit: mission='{0}' firstDeorbitLegStart={1:R} > seam={2:R} "
                                    + "(must be <= seam in the unshifted frame); ignoring (C1 falls back).",
                                    mission.Name, descentFirstDeorbitLegStartUT, seamUT));
                                descentFirstDeorbitLegStartUT = double.NaN;
                            }
                        }

                        if (!SuppressLogging)
                        {
                            var dic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("ReaimDescent",
                                $"MissionLoopUnit: mission='{mission.Name}' DESCENT TRIGGER engaged " +
                                $"dest={plan.TargetBody} members=[{string.Join(",", descentSet)}] " +
                                $"transferMember={transferMemberIndex.ToString(dic)} " +
                                $"deorbit(seam)={descentRecordedDeorbitUT.ToString("R", dic)} " +
                                $"setMinStart={descentSetMinStartUT.ToString("R", dic)} " +
                                $"descentEnd={descentEndUT.ToString("R", dic)} " +
                                $"Trot={descentRotationPeriod.ToString("R", dic)}s " +
                                $"Tpark={descentLoiterPeriod.ToString("R", dic)}s " +
                                $"parkRevs={descentRun.WholeRevs.ToString(dic)} " +
                                $"parkingConicEnd={descentParkingConicEndUT.ToString("R", dic)} " +
                                $"firstDeorbitLegStart={descentFirstDeorbitLegStartUT.ToString("R", dic)} " +
                                $"captureShift={descentCaptureShift.ToString("R", dic)}s " +
                                $"conicEnd={conicEndRecorded.ToString("R", dic)} " +
                                $"(geomTof={descGeomTof.ToString("F0", dic)} recordedTof={plan.RecordedTransferTofSeconds.ToString("F0", dic)})");
                            // Co-engagement note (review m4): the descent trigger and the per-loop arrival
                            // hold both rotation-align the destination via different mechanisms. The math is
                            // disjoint (conicEnd sits pre-arrival, so the hold never perturbs entryUT), but
                            // log the combination so an in-game capture proves which governs the approach.
                            if (arrivalHold.Applied)
                                ParsekLog.Info("ReaimDescent",
                                    $"MissionLoopUnit: mission='{mission.Name}' descent trigger co-engaged with " +
                                    $"ARRIVAL HOLD (hold={arrivalHold.HoldSeconds.ToString("R", dic)}s at " +
                                    $"{arrivalHold.HoldAtUT.ToString("R", dic)}); descent governs the post-parking " +
                                    "approach head, the hold only the transfer/parking icon.");
                        }
                    }
                    else if (!SuppressLogging)
                    {
                        var dic = CultureInfo.InvariantCulture;
                        ParsekLog.Verbose("ReaimDescent",
                            $"MissionLoopUnit: mission='{mission.Name}' descent trigger NOT engaged " +
                            $"(foundRun={foundDescentRun} captureShift={descCaptureShift.ToString("R", dic)} " +
                            $"Trot={descTrot.ToString("R", dic)} seam={seamUT.ToString("R", dic)} " +
                            $"descentSet=[{string.Join(",", descentSet)}] setEnd={descentSetEndUT.ToString("R", dic)} " +
                            $"contiguous={descentDecision.Contiguous} startMatchesSeam={descentDecision.StartMatchesSeam} " +
                            $"conicInRegion={descentDecision.ConicInRegion} setMinStart={descentSetMinStartUT.ToString("R", dic)}) " +
                            $"geomShift={descGeomShift.ToString("R", dic)} appliedShift={descCaptureShift.ToString("R", dic)}");
                    }

                    // ORBIT-ARRIVAL TURN eligibility (todo REAIM-SOI-EDGE-ARRIVAL-JUMP, owner rulings
                    // 2026-12-18 / 2026-12-19): an arrival that STAYS IN ORBIT at the target, with
                    // nothing else of the unit in the destination system after the arrival, gets each
                    // window's leg solved to the target's SOI shell and its recorded arrival turned to
                    // meet it (ReaimPlaybackResolver). The structural scan is pure and stored-data only
                    // (OrbitArrivalTurn.DecideEligibility); a destination station is read from a live
                    // vessel by the extractor, so a station that appears later turns the turn off. A
                    // declined unit keeps today's look and says why here, once per build.
                    {
                        DestinationConstraintExtractor.DestinationConstraintSet turnDestSet =
                            DestinationConstraintExtractor.ExtractDestinationConstraints(
                                extraction.Constraints, plan.TargetBody, bodyInfo);
                        var turnMembers = new List<Recording>(memberIndices.Count);
                        for (int tmi = 0; tmi < memberIndices.Count; tmi++)
                        {
                            int tidx = memberIndices[tmi];
                            if (tidx >= 0 && tidx < committed.Count && committed[tidx] != null)
                                turnMembers.Add(committed[tidx]);
                        }
                        List<Recording> turnRiders = CollectLoopRiders(committed, memberIndices, tree);
                        IBodyInfo turnBodies = bodyInfo;
                        var turnInputs = new Parsek.Reaim.OrbitArrivalTurn.EligibilityInputs
                        {
                            TargetBody = plan.TargetBody,
                            CommonAncestor = plan.CommonAncestor,
                            RecordedArrivalUT = plan.RecordedArrivalUT,
                            DepartedFromHeliocentricPark = plan.DepartedFromHeliocentricPark,
                            LandingEngaged = descentEngage || plan.ArrivalRestitchEligible,
                            HasLandingRotation = turnDestSet.HasLandingRotation,
                            HasStation = turnDestSet.HasStation,
                            ConstrainedMoonCount = turnDestSet.ConstrainedMoonCount,
                            DropMode = transitedBodyRotationMode == TransitedBodyRotationMode.Drop,
                            TransferMember = transferMemberIndex >= 0 && transferMemberIndex < committed.Count
                                ? committed[transferMemberIndex]
                                : null,
                            Members = turnMembers,
                            LoopRiders = turnRiders,
                            ReferenceBodyOf = b => turnBodies.ReferenceBodyName(b),
                        };
                        // Later pieces of the same vessel line (W1 step D): identified here, used
                        // only while their use's switch is on (both off: nothing below changes).
                        LaterPieceSet pieceSet = IdentifyUnitLaterPieces(
                            mission.Name, structure, committed, memberIndices, turnInputs.TransferMember, plan, bodyInfo);
                        turnInputs.LinePieces = OrbitTurnLinePieces(pieceSet, committed, out turnInputs.LinePiecesAccepted);
                        string turnDecline = Parsek.Reaim.OrbitArrivalTurn.DecideEligibility(turnInputs);
                        pieceSet = SettleLaterPieces(mission.Name, pieceSet, turnDecline == null,
                            WouldOrbitTurnTakePieces(turnInputs, turnDecline, pieceSet, committed));
                        plan.LaterPieces = pieceSet;
                        plan.OrbitArrivalTurnEligible = turnDecline == null;
                        plan.OrbitArrivalTurnDecline = turnDecline;
                        reaimPlan = plan;
                        if (!SuppressLogging)
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' orbit-arrival turn " +
                                (turnDecline == null
                                    ? $"ELIGIBLE ({plan.LaunchBody}->{plan.TargetBody}): each window's leg aims at the {plan.TargetBody} SOI shell"
                                    : $"not eligible reason={turnDecline} ({plan.LaunchBody}->{plan.TargetBody}): today's arrival look"));

                        // LANDING TURN eligibility (W1 landings PR E1, owner rulings 2026-12-19): a
                        // looped DIRECT landing that holds at the SOI edge turns its arrival like an
                        // orbit arrival, and its clock waits psi / 360 of a target day longer at the
                        // edge so the body-fixed descent replays on its recorded spot
                        // (OrbitArrivalTurn.DecideLandingEligibility; the unit carries the window's
                        // angle as its ArrivalTurnSource below). A declined unit keeps today's look and
                        // says why here, once per build.
                        if (!plan.OrbitArrivalTurnEligible)
                        {
                            Parsek.Reaim.OrbitArrivalTurn.LandingEligibilityInputs landingInputs =
                                LandingTurnInputs(
                                    plan, turnDestSet, transitedBodyRotationMode, bodyInfo, arrivalHold, loiterCuts,
                                    spanStartUT, spanEndUT, effectiveCadence,
                                    launchHoldEngaged ? launchHoldRotationPeriod : double.NaN,
                                    descentEngage || plan.ArrivalRestitchEligible,
                                    memberIndices, turnInputs.TransferMember, turnMembers, turnRiders);
                            landingInputs.TurnedLinePieces = LandingTurnLinePieces(pieceSet, committed);
                            var riderOutcome = new Parsek.Reaim.OrbitArrivalTurn.LandingRiderOutcome();
                            string landingDecline =
                                Parsek.Reaim.OrbitArrivalTurn.DecideLandingEligibility(landingInputs, riderOutcome);
                            plan.LaterPieces = SettleLaterPieces(mission.Name, pieceSet, landingDecline == null,
                                WouldLandingTurnTakePieces(landingInputs, landingDecline, pieceSet, committed));
                            plan.LandingTurnEligible = landingDecline == null;
                            plan.LandingTurnDecline = landingDecline;
                            plan.LandingHold = landingDecline == null
                                ? LandingHoldTerms(arrivalHold, effectiveCadence)
                                : default(Parsek.Reaim.LandingTurnHold.Terms);
                            plan.LandingTurnRiderIds = landingDecline == null && riderOutcome.TurnedRiderIds.Count > 0
                                ? riderOutcome.TurnedRiderIds.ToArray()
                                : null;
                            reaimPlan = plan;
                            if (!SuppressLogging)
                            {
                                var lic = CultureInfo.InvariantCulture;
                                ParsekLog.Info("Reaim",
                                    $"MissionLoopUnit: mission='{mission.Name}' landing turn " +
                                    (landingDecline == null
                                        ? $"ELIGIBLE ({plan.LaunchBody}->{plan.TargetBody}): each window's leg aims at the " +
                                          $"{plan.TargetBody} SOI shell and the arrival hold waits the turn " +
                                          $"(hold={arrivalHold.HoldSeconds.ToString("R", lic)}s " +
                                          $"Trot={landingInputs.TargetRotationPeriodSeconds.ToString("R", lic)}s " +
                                          $"room={(effectiveCadence - landingInputs.CompressedSpanSeconds).ToString("R", lic)}s " +
                                          $"turnedRiders={riderOutcome.TurnedRiderIds.Count.ToString(lic)}" +
                                          (riderOutcome.TurnedRiderIds.Count > 0
                                              ? $" [{string.Join(",", riderOutcome.TurnedRiderIds)}]"
                                              : "") +
                                          AirPassClause(turnInputs.TransferMember, turnMembers, plan) + ")"
                                        : $"not eligible reason={landingDecline}" +
                                          (riderOutcome.DeclinedRiderId != null
                                              ? $" rider={riderOutcome.DeclinedRiderId}"
                                              : "") +
                                          $" ({plan.LaunchBody}->{plan.TargetBody}): today's landing look"));
                            }
                        }
                    }
                }
                else if (!SuppressLogging)
                {
                    ParsekLog.Verbose("Reaim",
                        $"MissionLoopUnit: mission='{mission.Name}' re-aim eligible " +
                        $"({plan.LaunchBody}->{plan.TargetBody}) but window plan invalid " +
                        $"({sched.Reason}); staying faithful");
                }
            }
            else if (plan.Supported)
            {
                // forceFaithfulLoopPlayback (product knob): the mission IS re-aim eligible but the
                // player asked for the verbatim recorded trajectory on the loop clock. Every ref
                // sentinel stays untouched - INCLUDING transferMemberIndex, published only on the
                // engaged path - so the resulting unit is byte-identical to a classifier decline
                // (faithful anchor = Math.Max(mission.LoopAnchorUT, spanEndUT), raw cadence,
                // no loiter cuts / launch hold / descent members). Info, not Verbose: this is a
                // deliberate player choice that explains an otherwise surprising playback.
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim", string.Format(CultureInfo.InvariantCulture,
                        "MissionLoopUnit: mission='{0}' FORCED FAITHFUL (re-aim supported {1}->{2} "
                        + "but forceFaithfulLoopPlayback is on)",
                        mission.Name, plan.LaunchBody, plan.TargetBody));
            }
            else if (!SuppressLogging)
            {
                // The split-sibling clause is APPENDED AFTER "faithful", never spliced into the
                // reason parentheses: three committed harness lanes (V9, V11, V12) forbid the
                // exact substring `not re-aim (no member yields a re-aim transfer); faithful` as
                // their ENGAGED regression floor, and those patterns are applied with re.search.
                // A suffix keeps every one of them matching; a rewrite would silently disarm them.
                ParsekLog.Verbose("Reaim",
                    $"MissionLoopUnit: mission='{mission.Name}' not re-aim ({plan.Reason}); faithful"
                    + (splitDiag?.AggregateClause ?? string.Empty));
            }
        }

        /// <summary>
        /// Re-aim diagnostic dump (phase extract of <see cref="TryBuildMissionUnit"/>): dumps the
        /// transfer member's segments + the classifier's transfer measurement, Verbose, one-shot per
        /// build. Verbatim — same gate, same lines.
        /// </summary>
        private static void LogReaimDiagDump(
            Mission mission,
            ReaimMissionPlan plan,
            List<OrbitSegment> transferSegments,
            int gatheredCount,
            IBodyInfo bodyInfo)
        {
            if (!SuppressLogging && bodyInfo != null)
            {
                var dic = CultureInfo.InvariantCulture;
                List<OrbitSegment> dumpSegs = transferSegments ?? new List<OrbitSegment>();
                ParsekLog.Verbose("ReaimDiag",
                    $"mission='{mission.Name}' gatheredSegs={gatheredCount} transferMemberSegs={dumpSegs.Count} " +
                    $"plan.Supported={plan.Supported} reason='{plan.Reason}'" +
                    (plan.Supported
                        ? $" departUT={plan.RecordedDepartureUT.ToString("F0", dic)}" +
                          $" arrivalUT={plan.RecordedArrivalUT.ToString("F0", dic)}" +
                          $" tof={plan.RecordedTransferTofSeconds.ToString("F0", dic)}" +
                          $" ancestor={plan.CommonAncestor}" +
                          $" parking={plan.DepartedFromHeliocentricPark}"
                        : ""));
                int logged = 0;
                for (int si = 0; si < dumpSegs.Count && logged < 60; si++, logged++)
                {
                    OrbitSegment s = dumpSegs[si];
                    double per = ReaimLoiterCompressor.OrbitalPeriod(
                        s.semiMajorAxis, bodyInfo.GravParameter(s.bodyName));
                    double dur = s.endUT - s.startUT;
                    ParsekLog.Verbose("ReaimDiag",
                        $"  seg#{si} {s.bodyName} [{s.startUT.ToString("F0", dic)},{s.endUT.ToString("F0", dic)}]" +
                        $" dur={dur.ToString("F0", dic)} sma={s.semiMajorAxis.ToString("R", dic)}" +
                        $" period={(double.IsNaN(per) ? "NaN" : per.ToString("F0", dic))}" +
                        $" revs={(double.IsNaN(per) || per <= 0.0 ? "-" : (dur / per).ToString("F2", dic))}" +
                        $" pred={s.isPredicted}");
                }
            }
        }

        /// <summary>
        /// Re-aim per-cut diagnostic dump (phase extract of <see cref="TryBuildMissionUnit"/>): dumps
        /// each loiter cut, Verbose. Verbatim — same gate, same lines.
        /// </summary>
        private static void LogReaimPerCutDump(List<GhostPlaybackLogic.LoopCut> cuts)
        {
            if (!SuppressLogging)
            {
                var cic = CultureInfo.InvariantCulture;
                for (int ci = 0; ci < cuts.Count && ci < 30; ci++)
                    ParsekLog.Verbose("ReaimDiag",
                        $"  cut#{ci} start={cuts[ci].StartUT.ToString("F0", cic)}" +
                        $" len={cuts[ci].LengthSeconds.ToString("F0", cic)}" +
                        $" end={cuts[ci].EndUT.ToString("F0", cic)}");
            }
        }

        /// <summary>
        /// Unit summary + PhaseLock APPLIED/SKIPPED log (phase extract of
        /// <see cref="TryBuildMissionUnit"/>). Verbatim — same gate, same lines.
        /// </summary>
        private static void LogMissionUnitSummary(
            Mission mission,
            RecordingTree tree,
            int[] memberArray,
            int skippedNotCommitted,
            double spanStartUT,
            double spanEndUT,
            double span,
            double effectiveCadence,
            double effectiveOverlapCadence,
            int ownerIndex,
            MissionRelaunchSchedule relaunchSchedule,
            double phaseAnchorUT,
            bool phaseLocked,
            bool scheduleRejectedForOverlap,
            double baseAnchorUT,
            PeriodicitySolution solution,
            double cadence,
            IBodyInfo bodyInfo,
            int foreignMembers = 0,
            double renderSpanEndUT = double.NaN,
            int fallMembers = 0)
        {
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Verbose("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} " +
                    $"members={memberArray.Length} foreignMembers={foreignMembers} " +
                    $"skipped={skippedNotCommitted} " +
                    $"span=[{spanStartUT.ToString("R", ic)},{spanEndUT.ToString("R", ic)}] " +
                    $"spanDur={span.ToString("R", ic)} unit={mission.LoopTimeUnit} " +
                    $"cadence={effectiveCadence.ToString("R", ic)} " +
                    $"overlapCadence={effectiveOverlapCadence.ToString("R", ic)} " +
                    $"overlaps={(effectiveOverlapCadence < span ? "yes" : "no")} owner={ownerIndex} " +
                    $"scheduled={(relaunchSchedule != null ? "yes" : "no")} " +
                    $"phaseAnchor={phaseAnchorUT.ToString("R", ic)}" +
                    FormatFallTokens(spanStartUT, spanEndUT, renderSpanEndUT, fallMembers, effectiveCadence));

                // Phase-lock applied vs skipped (design Diagnostic Logging). APPLIED stays Info
                // (a genuine, noteworthy lock). SKIPPED is VerboseRateLimited per-tree: it is a
                // STATIC "unsupported config, keeping today's behavior" verdict that recurs on
                // every rebuild, so it must never be Info (that spams even with verbose OFF) nor
                // fire on every rebuild - rate-limited so verbose-on debugging still sees it.
                if (phaseLocked)
                {
                    // When a zero-drift schedule is attached it is AUTHORITATIVE: the headline
                    // fixedCadence* values below are the FIXED-CADENCE fallback verdict (what Solve()
                    // returns as the diagnostic), which the per-window reschedule supersedes. Surface
                    // the schedule's OWN aggregate tolerance (worst residual + all-within flag folded
                    // across the cached launches) so the log reflects the windows actually flown, not
                    // the unused fallback. A drifting same-parent Mun config typically shows
                    // fixedCadenceWithinTol=no but scheduleWithinTol=yes - the schedule, not the
                    // fallback, runs.
                    string scheduleNote = relaunchSchedule != null
                        ? $" zeroDrift=yes firstLaunch={relaunchSchedule.FirstLaunchUT.ToString("R", ic)} " +
                          $"minInterval={relaunchSchedule.MinIntervalSeconds.ToString("R", ic)} " +
                          $"scheduleWithinTol={(relaunchSchedule.AllLaunchesWithinTolerance ? "yes" : "no")} " +
                          $"scheduleWorstResidual={relaunchSchedule.WorstResidualSeconds.ToString("R", ic)}"
                        : (scheduleRejectedForOverlap
                            ? " zeroDrift=rejected-would-overlap-keeping-fixed-cadence"
                            : " zeroDrift=no");
                    ParsekLog.Info("MissionPeriodicity",
                        $"PhaseLock APPLIED: mission='{mission.Name}' tree={tree.Id} " +
                        $"anchor {baseAnchorUT.ToString("R", ic)}->{phaseAnchorUT.ToString("R", ic)} " +
                        $"P={solution.P.ToString("R", ic)} method={solution.Method} " +
                        $"cadence {cadence.ToString("R", ic)}->{effectiveCadence.ToString("R", ic)} " +
                        $"fixedCadenceResidual={solution.ResidualSeconds.ToString("R", ic)} " +
                        $"fixedCadenceWithinTol={(solution.WithinTolerance ? "yes" : "no")}" + scheduleNote);
                }
                else if (bodyInfo != null)
                {
                    ParsekLog.VerboseRateLimited("MissionPeriodicity",
                        "phaselock-skipped-" + (tree.Id ?? "<null>"),
                        $"PhaseLock SKIPPED: mission='{mission.Name}' tree={tree.Id} " +
                        $"support={solution.Support} keeping anchor={phaseAnchorUT.ToString("R", ic)} " +
                        "(today's behavior)", 10.0);
                }
            }
        }

        /// <summary>
        /// The unit line's fall tokens, empty when no member is drawn past the timing span:
        /// <c>renderSpanEnd</c> (the latest drawn end), <c>fallMembers</c> (members drawn past the
        /// span) and <c>fallOverlaps</c> (a fall is still drawn when the next launch starts).
        /// <c>overlaps=</c> keeps its meaning, launch copies overlapping launch copies. Pure.
        /// </summary>
        internal static string FormatFallTokens(
            double spanStartUT, double spanEndUT, double renderSpanEndUT, int fallMembers, double cadence)
        {
            if (fallMembers <= 0 || !(renderSpanEndUT > spanEndUT))
                return string.Empty;
            var ic = CultureInfo.InvariantCulture;
            return $" renderSpanEnd={renderSpanEndUT.ToString("R", ic)}" +
                $" fallMembers={fallMembers.ToString(ic)}" +
                $" fallOverlaps={(renderSpanEndUT - spanStartUT > cadence ? "yes" : "no")}";
        }

        /// <summary>
        /// The SHIFTED parking-conic end (Layer A of the loiter-gap render fix):
        /// <paramref name="descentRunEndUT"/> is the loiter run's last sample in the RAW recorded
        /// frame, and the map-presence segment lookup runs against the re-aimed (captureShift-
        /// shifted) effective segments, so the clamp boundary must carry the same shift. Also
        /// reports the frame-mismatch invariant: the parking conic must end BEFORE the deorbit-arc
        /// end, both in the shifted frame, so a future edit that drops the shift lands in the
        /// unshifted frame and EXCEEDS <paramref name="conicEndRecorded"/> (commit 0ba10f594).
        /// Pure, and called by the builder, so both halves are pinned on the code the game runs.
        /// </summary>
        internal static double ComputeDescentParkingConicEndUT(
            double descentRunEndUT, double captureShift, double conicEndRecorded,
            out bool frameMismatch)
        {
            double parkingConicEndUT = descentRunEndUT + captureShift;
            frameMismatch = !double.IsNaN(parkingConicEndUT) && !double.IsNaN(conicEndRecorded)
                && parkingConicEndUT >= conicEndRecorded;
            return parkingConicEndUT;
        }

        /// <summary>
        /// Selects the deorbit-arc leg the map renderer rides as the descent tail: the leg ENDING AT the
        /// seam (the transfer member's recorded trajectory terminates there, where the descent set takes
        /// over) — i.e. the leg with the MAXIMUM <c>endUT</c> that is at/below <paramref name="seamUT"/> +
        /// <paramref name="epsSeconds"/>, on <paramref name="targetBody"/>. Returns its <c>startUT</c>, or
        /// NaN when no such leg exists. This is the C1 icon-engage bound
        /// (<see cref="GhostPlaybackLogic.LoopUnit.FirstDeorbitLegStartUT"/>): selecting by max-endUT (the
        /// seam-terminating leg) instead of min-startUT in the wide (seam+captureShift, seam] window is what
        /// keeps C1 from engaging ~a dozen parking periods early on an earlier approach leg — the loiter-line
        /// regression where the icon left the parking conic across most of the loiter and killed the parking
        /// line while no deorbit leg had drawn yet. Pure; xUnit-testable without Unity.
        /// </summary>
        internal static double SelectDeorbitTailLegStartUT(
            IReadOnlyList<Parsek.Display.GhostTrajectoryPolylineRenderer.LegPolyline> legs,
            string targetBody, double seamUT, double epsSeconds)
        {
            if (legs == null)
                return double.NaN;
            double bestStart = double.NaN;
            double bestEnd = double.NaN;
            for (int i = 0; i < legs.Count; i++)
            {
                var lg = legs[i];
                if (!string.Equals(lg.bodyName, targetBody, StringComparison.Ordinal))
                    continue;
                if (lg.endUT > seamUT + epsSeconds)
                    continue; // ends after the seam (+eps) -> not the deorbit tail
                if (double.IsNaN(bestEnd) || lg.endUT > bestEnd)
                {
                    bestEnd = lg.endUT;   // the leg ending closest to (== at) the seam
                    bestStart = lg.startUT;
                }
            }
            return bestStart;
        }

        /// <summary>
        /// Quantizes a cadence to the nearest multiple of <paramref name="p"/> at or ABOVE the
        /// cadence (which is already floored at MinCycleDuration / the overlap cap). Rounds UP so
        /// the quantized cadence never drops below the existing floor, keeping the instance-count
        /// cap intact. A degenerate P (&lt;= 0 / NaN) leaves the cadence unchanged. Pure.
        /// </summary>
        internal static double QuantizeCadenceToMultipleOfP(double cadence, double p)
        {
            if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
                return cadence;
            if (double.IsNaN(cadence) || double.IsInfinity(cadence) || cadence <= 0.0)
                return p;
            // Smallest k >= 1 with k*P >= cadence.
            double k = Math.Ceiling(cadence / p - 1e-9);
            if (k < 1.0)
                k = 1.0;
            return k * p;
        }

        /// <summary>
        /// The periodicity constraint extraction for a mission's included set: computes the
        /// trimmed member windows (<see cref="MissionMemberWindows.ComputeTrimmedMemberWindows"/>, the same source of
        /// truth the span clock and cadence use) and hands them to
        /// <see cref="MissionPeriodicity.ExtractConstraints"/>. The windows are computed only when
        /// both <paramref name="committed"/> and <paramref name="bodyInfo"/> are present, as the
        /// extractor did before it took them as an input.
        /// </summary>
        internal static ConstraintExtraction ExtractPeriodicityConstraints(
            MissionThroughLineView view,
            List<MissionCompositionNode> compRoots,
            IReadOnlyList<Recording> committed,
            ICollection<string> excludedIntervalKeys,
            IBodyInfo bodyInfo,
            double spanStartFloorUT = -1.0,
            StationLockFocus rendezvousFocus = default(StationLockFocus),
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null,
            ICollection<string> hiddenRecordingIds = null)
        {
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows = null;
            if (committed != null && bodyInfo != null)
                memberWindows = MissionMemberWindows.ComputeTimingMemberWindows(
                    MissionMemberWindows.ComputeTrimmedMemberWindows(
                        view, compRoots, committed, excludedIntervalKeys,
                        MissionCountingFlight.BuildIndexById(committed, supersedes),
                        out _, out _, spanStartFloorUT, hiddenRecordingIds),
                    committed);
            return MissionPeriodicity.ExtractConstraints(view, memberWindows, committed, bodyInfo, rendezvousFocus);
        }

        /// <summary>
        /// Cheap change-detection signature over the inputs that shape the Mission
        /// <see cref="GhostPlaybackLogic.LoopUnitSet"/>. Shared by every scene driver (flight engine,
        /// KSC, tracking station) so the allocating, Verbose-logging <see cref="Build"/> only fires on
        /// an actual input change while the cached set is pushed every frame. Mirrors Build's "every
        /// looping mission, in list order" rule: for EACH looping mission it folds in Id, TreeId,
        /// LoopIntervalSeconds, LoopTimeUnit, LoopAnchorUT, sorted ExcludedIntervalKeys, and its
        /// tree's BranchPoints.Count + Recordings.Count; then the global
        /// <paramref name="autoLoopIntervalSeconds"/> (which sets an Auto mission's overlap cadence),
        /// the committed-list count, and a rolling RecordingId hash. When <paramref name="bodyInfo"/>
        /// is non-null (the phase-lock wiring), it ALSO folds in each looping tree's transited-body
        /// set + their rotation/orbit periods, so a body-geometry change (e.g. a planet pack / a
        /// different save's universe) re-derives P and rebuilds the unit. Constant "none:" prefix
        /// when no mission loops, so toggling looping off still rebuilds to Empty exactly once.
        /// A looping tree with a merged Re-Fly adds the supersede version and its rows.
        /// Pure: no Unity calls, no shared mutable state.
        /// </summary>
        internal static string BuildSignature(
            IReadOnlyList<Mission> missions,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed,
            double autoLoopIntervalSeconds,
            IBodyInfo bodyInfo = null,
            TransitedBodyRotationMode transitedBodyRotationMode = TransitedBodyRotationMode.Tight,
            bool forceFaithful = false,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null,
            int supersedeVersion = 0)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder(128);
            // The transited-body rotation mode (player A/B setting) changes the zero-drift schedule
            // (drops / loosens a transited-body landing constraint), so flipping it must rebuild the
            // cached LoopUnitSet. Fold it in once (only matters when bodyInfo is supplied / phase-lock
            // wiring active; without it the schedule path is inert and the mode is irrelevant).
            if (bodyInfo != null)
                sb.Append("TBR:").Append(transitedBodyRotationMode.ToString()).Append('|');
            // The force-faithful knob (player A/B setting) decides whether a re-aim-SUPPORTED
            // mission engages re-aim at all, so flipping it must rebuild the cached LoopUnitSet.
            // Folded in unconditionally (unlike TBR): forcing faithful is meaningful even with a
            // null bodyInfo-free build, and a constant extra token is harmless.
            sb.Append("FF:").Append(forceFaithful).Append('|');

            int loopingCount = 0;
            if (missions != null)
            {
                for (int mi = 0; mi < missions.Count; mi++)
                {
                    Mission m = missions[mi];
                    if (m == null || !m.LoopPlayback)
                        continue;
                    loopingCount++;
                    sb.Append(m.Id ?? "<noid>").Append('|');
                    sb.Append(m.TreeId ?? "<notree>").Append('|');
                    sb.Append(m.LoopIntervalSeconds.ToString("R", ic)).Append('|');
                    sb.Append(m.LoopTimeUnit.ToString()).Append('|');
                    // Phase anchor: re-enabling the loop re-anchors the span clock, so a changed
                    // anchor must force a rebuild even when nothing else about the mission moved.
                    sb.Append(m.LoopAnchorUT.ToString("R", ic)).Append('|');
                    // Which windows the loop flies; folded only when asked, so every other mission
                    // keeps its signature byte-identical.
                    if (m.LoopFliesTrueWindows)
                        sb.Append("TW|");
                    // A route's span floor clips the members; folded only when set, so every
                    // mission without one keeps its signature byte-identical.
                    if (m.SpanStartFloorUT > 0.0)
                        sb.Append("SF:").Append(m.SpanStartFloorUT.ToString("R", ic)).Append('|');
                    AppendRouteStayCuts(sb, m);
                    AppendRouteWayBack(sb, m);
                    AppendRouteNextStation(sb, m, bodyInfo);
                    AppendKnownTrip(sb, m);
                    AppendHiddenPartDigest(sb, m, ic);
                    AppendHiddenRecordingDigest(sb, m);
                    // Sorted + joined so set order never perturbs the signature. The interval-level
                    // trim keys (ExcludedIntervalKeys) drive the unit's members + span, so fold
                    // them in (a start/end-trim change must rebuild).
                    var excludedIntervals = new List<string>(m.ExcludedIntervalKeys);
                    excludedIntervals.Sort(StringComparer.Ordinal);
                    for (int e = 0; e < excludedIntervals.Count; e++)
                        sb.Append(excludedIntervals[e] ?? "").Append(',');
                    sb.Append(';');
                    // Tree topology: a mid-session merge / re-parent can change the unit's
                    // members or span without adding/renaming any committed RecordingId, so the
                    // committed hash below would not move. Fold this looping tree's branch +
                    // recording counts in so a topology change still forces a rebuild.
                    RecordingTree loopTree = FindTree(trees, m.TreeId);
                    sb.Append((loopTree?.BranchPoints?.Count ?? 0).ToString(ic)).Append('/');
                    sb.Append((loopTree?.Recordings?.Count ?? 0).ToString(ic)).Append('#');
                    MissionCountingFlight.AppendSignature(sb, loopTree, supersedes, supersedeVersion);

                    // M-MIS-8: included cross-tree dock links change the unit's members (the
                    // partner journey joins from a FOREIGN tree), so fold the sorted link ids
                    // plus every OTHER tree's topology counts in whenever any link is included -
                    // a foreign-tree merge / re-fly can change the journey without touching this
                    // mission's own tree. Link-free missions append nothing (byte-identical).
                    if (m.IncludedForeignDockLinkIds.Count > 0)
                    {
                        sb.Append("XT:");
                        var linkIds = new List<string>(m.IncludedForeignDockLinkIds);
                        linkIds.Sort(StringComparer.Ordinal);
                        for (int l = 0; l < linkIds.Count; l++)
                            sb.Append(linkIds[l] ?? "").Append(',');
                        sb.Append('~');
                        if (trees != null)
                        {
                            for (int t = 0; t < trees.Count; t++)
                            {
                                RecordingTree other = trees[t];
                                if (other == null || string.Equals(other.Id, m.TreeId, StringComparison.Ordinal))
                                    continue;
                                sb.Append(other.Id ?? "").Append(':');
                                sb.Append((other.BranchPoints?.Count ?? 0).ToString(ic)).Append('/');
                                sb.Append((other.Recordings?.Count ?? 0).ToString(ic)).Append(',');
                                MissionCountingFlight.AppendSignature(sb, other, supersedes, supersedeVersion);
                            }
                        }
                        sb.Append('#');
                    }

                    // Phase-lock constraint inputs: the looping tree's transited-body set + their
                    // live rotation/orbit periods. A body-geometry change (planet pack / different
                    // universe) moves these even when the recordings + selection are unchanged, so
                    // P re-derives and the unit rebuilds. Only computed when bodyInfo is supplied
                    // (the phase-lock wiring); without it the signature is byte-identical to before.
                    if (bodyInfo != null)
                    {
                        AppendTransitedBodyDigest(sb, loopTree, bodyInfo, ic);
                        // M4a/M4c anchor orbit identity (design doc section 8): the rendezvous
                        // anchor's LIVE orbit feeds the VesselOrbital constraint (schedule on
                        // same-parent shapes, arrival hold on cross-parent shapes), so a boosted
                        // or vanished station must move the signature or the cached unit keeps a
                        // stale T_station.
                        AppendStationAnchorDigest(sb, loopTree, committed, bodyInfo, ic);
                        // Looped station dock step 3: the live station's class and bias (on
                        // rails) from what the last build of this mission read, so a station that
                        // moves, vanishes or shifts phase rebuilds the locked schedule.
                        var stationSource = bodyInfo as IStationGeometrySource;
                        if (stationSource != null)
                        {
                            sb.Append("SL:").Append(StationLockMemo.SignatureToken(m.Id, stationSource)).Append('@');
                            if (TripTiming.UsesTripStations(m))
                            {
                                // The start station: a class change rebuilds the unit, and the
                                // build reads that station again (StationOriginLock). "-" while the
                                // last build found none.
                                sb.Append("SO:").Append(StationLockMemo.SignatureToken(
                                    StationOriginLock.MemoKey(m.Id), stationSource)).Append('@');
                                // The route's chain base (lock plan 4.6 item 5): the unit rebuilds
                                // when the base is set, cleared or deferred, and every 4096 cycles,
                                // re-based near now.
                                sb.Append("LB:").Append(LadderBaseSignatureToken(m)).Append('@');
                            }
                        }
                    }
                }
            }

            if (loopingCount == 0)
                sb.Append("none:");
            else
                // Auto missions take their overlap cadence from the GLOBAL auto-loop interval, so a
                // change to that setting (with any Auto mission looping) must rebuild even when nothing
                // about the missions moved. Folding it in once unconditionally is cheap.
                sb.Append(autoLoopIntervalSeconds.ToString("R", ic)).Append('|');

            // Committed-list identity: count + a rolling hash of RecordingIds (member indices are
            // committed-list indices, so any add/remove/reorder must invalidate the cached set).
            int count = committed?.Count ?? 0;
            sb.Append(count.ToString(ic)).Append('|');
            int rollingHash = 17;
            for (int i = 0; i < count; i++)
            {
                string id = committed[i]?.RecordingId ?? "";
                unchecked { rollingHash = rollingHash * 31 + StringComparer.Ordinal.GetHashCode(id); }
            }
            sb.Append(rollingHash.ToString(ic));
            return sb.ToString();
        }

        /// <summary>
        /// Appends a route-owned mission's hidden part map (recording id: its part pids), sorted, so
        /// a changed middle-stop mask rebuilds the unit that carries it. Nothing is appended for a
        /// mission that hides no part, which keeps its signature byte-identical.
        /// </summary>
        private static void AppendHiddenPartDigest(System.Text.StringBuilder sb, Mission mission, CultureInfo ic)
        {
            Dictionary<string, HashSet<uint>> map = mission.RouteHiddenPartPidsByRecordingId;
            if (map == null)
                return;
            var ids = new List<string>();
            foreach (var kv in map)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null && kv.Value.Count > 0)
                    ids.Add(kv.Key);
            if (ids.Count == 0)
                return;
            ids.Sort(StringComparer.Ordinal);
            sb.Append("HP:");
            for (int i = 0; i < ids.Count; i++)
            {
                var pids = new List<uint>(map[ids[i]]);
                pids.Sort();
                sb.Append(ids[i]).Append('=');
                for (int p = 0; p < pids.Count; p++)
                    sb.Append(pids[p].ToString(ic)).Append(',');
                sb.Append('~');
            }
            sb.Append('|');
        }

        // The recordings a route-owned mission keeps out of its loop (RouteHiddenRecordingIds), sorted.
        // Nothing for a mission that hides none, which keeps its signature byte-identical.
        private static void AppendHiddenRecordingDigest(System.Text.StringBuilder sb, Mission mission)
        {
            if (mission.RouteHiddenRecordingIds == null || mission.RouteHiddenRecordingIds.Count == 0)
                return;
            var ids = new List<string>(mission.RouteHiddenRecordingIds);
            ids.Sort(StringComparer.Ordinal);
            sb.Append("HR:").Append(string.Join(",", ids)).Append('|');
        }

        /// <summary>
        /// Appends a compact digest of a looping tree's transited bodies + their live rotation/orbit
        /// periods to the signature, so a body-geometry change rebuilds the cached unit. Scans only
        /// this one tree's recordings (bounded), gathering the distinct body names from each
        /// recording's OrbitSegments + OrbitalCheckpoint checkpoints + the recording-level
        /// Start/Segment body fields. Sorted so enumeration order never perturbs the digest.
        /// </summary>
        private static void AppendTransitedBodyDigest(
            System.Text.StringBuilder sb, RecordingTree loopTree, IBodyInfo bodyInfo, CultureInfo ic)
        {
            sb.Append("B:");
            if (loopTree == null || loopTree.Recordings == null)
                return;
            var bodies = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rec in loopTree.Recordings.Values)
            {
                if (rec == null)
                    continue;
                if (rec.OrbitSegments != null)
                    for (int i = 0; i < rec.OrbitSegments.Count; i++)
                        if (!string.IsNullOrEmpty(rec.OrbitSegments[i].bodyName))
                            bodies.Add(rec.OrbitSegments[i].bodyName);
                if (rec.TrackSections != null)
                {
                    for (int i = 0; i < rec.TrackSections.Count; i++)
                    {
                        TrackSection sec = rec.TrackSections[i];
                        if (sec.checkpoints != null)
                            for (int c = 0; c < sec.checkpoints.Count; c++)
                                if (!string.IsNullOrEmpty(sec.checkpoints[c].bodyName))
                                    bodies.Add(sec.checkpoints[c].bodyName);
                    }
                }
                if (!string.IsNullOrEmpty(rec.SegmentBodyName))
                    bodies.Add(rec.SegmentBodyName);
                if (!string.IsNullOrEmpty(rec.StartBodyName))
                    bodies.Add(rec.StartBodyName);
            }
            var sorted = new List<string>(bodies);
            sorted.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sorted.Count; i++)
            {
                string b = sorted[i];
                sb.Append(b).Append('=')
                  .Append(bodyInfo.RotationPeriod(b).ToString("R", ic)).Append(',')
                  .Append(bodyInfo.OrbitPeriod(b).ToString("R", ic)).Append(',')
                  .Append(bodyInfo.ReferenceBodyName(b) ?? "-").Append(',')
                  // SoiRadius + OrbitalVelocity feed the orbital tolerance (SoiRadius/OrbitalVelocity),
                  // which determines the zero-drift schedule's within-tolerance windows. Fold them in
                  // so a planet pack that changes a body's SOI (without changing its orbit period)
                  // still re-derives the schedule.
                  .Append(bodyInfo.SoiRadius(b).ToString("R", ic)).Append(',')
                  .Append(bodyInfo.OrbitalVelocity(b).ToString("R", ic)).Append(';');
            }
            sb.Append('@');
        }

        /// <summary>
        /// Appends the looping tree's rendezvous-anchor LIVE orbit identities to the signature
        /// (M4a/M4c, design doc section 8): the distinct vessel anchors of the tree's Relative
        /// TrackSections - each resolved (anchorVesselId directly; anchorRecordingId through the
        /// committed recording's pid + launch guid) PLUS the OWNING recording's identity for any
        /// member carrying a vessel-anchored section (the dock merge's mutual anchoring means a
        /// partner-side section's rendezvous target is the OWNER, per the classifier's
        /// self-partition rule) - probed once each via
        /// <see cref="IBodyInfo.TryGetVesselOrbit"/>. A boosted station (period change), a
        /// vanished/recovered one (found flip), or a re-orbited one (body change) moves the
        /// digest and rebuilds the cached unit. The period is quantized to whole seconds: a real
        /// boost moves it by far more (the station tolerance is ~20s at 3 degrees), while a
        /// LOADED vessel's per-frame numeric orbit noise stays below the quantum - the residual
        /// accepted churn is a live vessel matching an anchor pid under ACTIVE THRUST sweeping
        /// integer-second boundaries for the burn duration (transient, bounded, only while that
        /// tree loops). Sorted by pid so enumeration order never perturbs the digest.
        /// </summary>
        private static void AppendStationAnchorDigest(
            System.Text.StringBuilder sb,
            RecordingTree loopTree,
            IReadOnlyList<Recording> committed,
            IBodyInfo bodyInfo,
            CultureInfo ic)
        {
            sb.Append("S:");
            if (loopTree == null || loopTree.Recordings == null)
                return;
            // pid -> guid (null until some identity supplies one; a guid-less direct-pid anchor
            // keeps null, matching the classifier's pid-only fallback).
            var anchorGuids = new Dictionary<uint, string>();
            foreach (var rec in loopTree.Recordings.Values)
            {
                if (rec == null || rec.TrackSections == null)
                    continue;
                if (!string.IsNullOrEmpty(rec.ParentAnchorRecordingId))
                    continue; // debris/decoupled children anchor their own parent, never a rendezvous
                bool ownsVesselAnchoredSection = false;
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection sec = rec.TrackSections[i];
                    if (sec.referenceFrame != ReferenceFrame.Relative)
                        continue;
                    if (sec.anchorVesselId != 0)
                    {
                        ownsVesselAnchoredSection = true;
                        // A foreign-anchored section's guid lives on the recording's
                        // FOREIGN_ANCHOR entry (null for the loop-anchor pid shape).
                        AddAnchorIdentity(anchorGuids, sec.anchorVesselId,
                            ForeignAnchorSection.IsForeignAnchored(sec, rec.LoopAnchorVesselId)
                                ? ForeignAnchorList.FindGuid(rec.ForeignAnchors, sec.anchorVesselId, sec.startUT)
                                : null);
                    }
                    else if (!string.IsNullOrEmpty(sec.anchorRecordingId))
                    {
                        ownsVesselAnchoredSection = true;
                        Recording anchorRec = MissionPeriodicity.FindCommittedRecordingById(
                            committed, sec.anchorRecordingId);
                        if (anchorRec != null && anchorRec.VesselPersistentId != 0)
                            AddAnchorIdentity(anchorGuids,
                                anchorRec.VesselPersistentId, anchorRec.RecordedVesselGuid);
                    }
                }
                // The dock merge's MUTUAL anchoring: a PARTNER member's sections anchor the
                // mission's own craft, and the classifier reattributes them to the OWNER (the
                // partner = the station). The owning recording's identity is therefore part of
                // the anchor universe too - without it, a tree whose only Relative sections are
                // partner-side would feed the station's live orbit into the constraint while the
                // signature never probed the station. This (and the early-set of
                // ownsVesselAnchoredSection before the anchor-recording-id resolves) makes the
                // digest a strict SUPERSET of the classifier's emitted-anchor set: it may probe
                // a self-anchoring or unresolvable-recording owner the classifier emits no
                // constraint for. Harmless - the digest only gates cache invalidation, so
                // over-inclusion can at worst cost an occasional extra rebuild, never a missed
                // change or a wrong constraint (the constraint set is built independently). The
                // ParentAnchorRecordingId guard above still keeps debris/decoupled children out.
                if (ownsVesselAnchoredSection && rec.VesselPersistentId != 0)
                    AddAnchorIdentity(anchorGuids, rec.VesselPersistentId, rec.RecordedVesselGuid);
            }
            if (anchorGuids.Count == 0)
                return;
            var pids = new List<uint>(anchorGuids.Keys);
            pids.Sort();
            // (AddAnchorIdentity keeps the merge deterministic regardless of the recordings
            // dictionary's enumeration order, so the digest never flips between builds or across
            // save/load for identical inputs.)
            for (int i = 0; i < pids.Count; i++)
            {
                uint pid = pids[i];
                bool found = bodyInfo.TryGetVesselOrbit(
                    pid, anchorGuids[pid], out double period, out string body);
                sb.Append(pid.ToString(ic)).Append('=')
                  .Append(found ? "1" : "0").Append(',')
                  .Append(found ? System.Math.Floor(period).ToString("F0", ic) : "-").Append(',')
                  .Append(found ? (body ?? "-") : "-").Append(';');
            }
            sb.Append('@');
        }

        /// <summary>Order-independent identity merge for the station-anchor digest: a non-null
        /// guid always beats null, and between two DIFFERENT non-null guids for one pid (the
        /// craft-baked pid-collision shape - rejected by the classifier as distinct launches,
        /// but the digest must still be stable) the ordinal-smaller guid wins, so the digest is
        /// identical regardless of dictionary enumeration order. Net effect: "ordinal-min of all
        /// non-null offers for this pid, else null". internal for direct unit testing.</summary>
        internal static void AddAnchorIdentity(Dictionary<uint, string> anchorGuids, uint pid, string guid)
        {
            if (!anchorGuids.TryGetValue(pid, out string existing))
            {
                anchorGuids[pid] = guid;
                return;
            }
            if (guid == null || existing == guid)
                return;
            if (existing == null || string.CompareOrdinal(guid, existing) < 0)
                anchorGuids[pid] = guid;
        }

        // M4c arrival-amber transition log: last reason per TREE ID (mission names are
        // player-renamable via MissionGroupLink, so a name key would leak entries and fire
        // spurious transitions on rename), so the set/clear/changed Info line fires once per
        // transition, not per build. Suppressed builds (the UI rebuilds with SuppressLogging
        // set) neither log nor consume the transition, so the next unsuppressed build still
        // reports it - the M4a LogDriftAmberTransition pattern.
        private static readonly Dictionary<string, string> lastArrivalAmberReasonByTree =
            new Dictionary<string, string>(StringComparer.Ordinal);

        internal static void ResetArrivalAmberLogForTesting()
        {
            lastArrivalAmberReasonByTree.Clear();
        }

        // === M-MIS-2 P4 helpers (destination-loiter pre-landing trim) =========================

        // Launch-side loiter cuts at keepRevs=1 (runs ending at/before the SOI entry), matching
        // ReaimLoiterCompressor.ComputeCuts for those runs so the launch-parking compression stays
        // byte-identical to today. Destination-side runs (EndUT > the SOI entry) are excluded here;
        // their re-timing is decided jointly with the arrival hold in DestinationLoiterTrim.
        internal static List<GhostPlaybackLogic.LoopCut> BuildLaunchSideKeepOneCuts(
            IReadOnlyList<ReaimLoiterCompressor.LoiterRun> runs, double recordedArrivalUT)
        {
            var cuts = new List<GhostPlaybackLogic.LoopCut>();
            if (runs == null)
                return cuts;
            for (int i = 0; i < runs.Count; i++)
            {
                ReaimLoiterCompressor.LoiterRun run = runs[i];
                if (run.EndUT <= recordedArrivalUT
                    && run.WholeRevs > ReaimLoiterCompressor.DefaultKeepRevs
                    && !double.IsNaN(run.PeriodSeconds) && run.PeriodSeconds > 0.0)
                {
                    cuts.Add(new GhostPlaybackLogic.LoopCut
                    {
                        StartUT = run.StartUT,
                        LengthSeconds =
                            (run.WholeRevs - ReaimLoiterCompressor.DefaultKeepRevs) * run.PeriodSeconds,
                    });
                }
            }
            return cuts;
        }

        // The arrival hold for the non-trim branch, with the moon-configuration loiter rule: when the
        // destination shape takes that hold (ArrivalHoldPlanner.UsesMoonConfigurationHold) and the
        // cuts excise time AFTER the SOI entry, the hold is computed against the launch-side cuts
        // only (the destination loiter replays whole, so the recorded in-SOI timeline stays rigid and
        // one entry hold aligns every moon encounter). If that hold engages those cuts are kept; if
        // it declines (loop slack below one anchor period, no recurrence, no window) the ORIGINAL
        // cuts come back with the decline's own amber, so a declined moon hold never costs the loop
        // its compressed loiter. Every other shape is the shipped ComputeArrivalHold, cuts unchanged.
        internal static ArrivalHoldPlanner.ArrivalHoldResult ComputeArrivalHoldKeepingMoonLoiterWhole(
            string missionName, ConstraintExtraction extraction, ReaimMissionPlan plan,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            TransitedBodyRotationMode mode, double phaseAnchorUT, double spanStartUT,
            IBodyInfo bodyInfo, double synodicPeriodSeconds, double effectiveCadence, double span,
            out IReadOnlyList<GhostPlaybackLogic.LoopCut> cutsUsed)
        {
            int moons;
            int postEntryCuts;
            IReadOnlyList<GhostPlaybackLogic.LoopCut> moonCuts = KeepLaunchSideCutsForMoonConfigurationHold(
                extraction, plan, loiterCuts, launchSideCuts, mode, bodyInfo, out moons, out postEntryCuts);
            bool tryingWholeLoiter = postEntryCuts > 0;

            ArrivalHoldPlanner.ArrivalHoldResult hold = ComputeHold(moonCuts);
            if (!tryingWholeLoiter)
            {
                cutsUsed = loiterCuts;
                return hold;
            }

            var ic = CultureInfo.InvariantCulture;
            if (hold.Applied)
            {
                cutsUsed = moonCuts;
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim",
                        $"MissionLoopUnit: mission='{missionName}' MOON HOLD keeps the destination loiter " +
                        $"whole: dest={plan.TargetBody} moons={moons.ToString(ic)} " +
                        $"droppedPostEntryCuts={postEntryCuts.ToString(ic)} " +
                        $"keptLaunchSideCuts={(moonCuts?.Count ?? 0).ToString(ic)} " +
                        $"recordedArrivalUT={plan.RecordedArrivalUT.ToString("R", ic)} mode={mode}");
                return hold;
            }

            cutsUsed = loiterCuts;
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' MOON HOLD declined, destination loiter " +
                    $"stays compressed: dest={plan.TargetBody} moons={moons.ToString(ic)} " +
                    $"restoredCuts={(loiterCuts?.Count ?? 0).ToString(ic)} " +
                    $"amber='{hold.AmberReason ?? "none"}' mode={mode}");
            return hold;

            ArrivalHoldPlanner.ArrivalHoldResult ComputeHold(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts)
            {
                // Loop slack budget for the hold: the idle gap the per-loop hold can spend without
                // the clock's defensive clamp truncating it.
                double slack = effectiveCadence - (span - GhostPlaybackLogic.TotalCutLength(cuts));
                return ArrivalHoldPlanner.ComputeArrivalHold(
                    extraction.Constraints, plan.TargetBody, plan.RecordedArrivalUT,
                    mode, phaseAnchorUT, spanStartUT, cuts, bodyInfo,
                    windowSpacingSeconds: synodicPeriodSeconds,
                    launchBodyName: plan.LaunchBody,
                    loopSlackSeconds: slack);
            }
        }

        // The loiter cuts a moon-configuration arrival hold runs against: when the destination shape
        // takes that hold and the current cuts excise time AFTER the SOI entry, return the launch-side
        // cuts only (null when there are none) with postEntryCuts > 0. Every other shape returns the
        // cuts unchanged with postEntryCuts = 0.
        internal static IReadOnlyList<GhostPlaybackLogic.LoopCut> KeepLaunchSideCutsForMoonConfigurationHold(
            ConstraintExtraction extraction, ReaimMissionPlan plan,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            TransitedBodyRotationMode mode, IBodyInfo bodyInfo,
            out int constrainedMoons, out int postEntryCuts)
        {
            constrainedMoons = 0;
            postEntryCuts = 0;
            if (loiterCuts == null || loiterCuts.Count == 0 || bodyInfo == null
                || string.IsNullOrEmpty(plan.TargetBody))
                return loiterCuts;
            int count = 0;
            for (int i = 0; i < loiterCuts.Count; i++)
                if (loiterCuts[i].EndUT > plan.RecordedArrivalUT)
                    count++;
            if (count == 0)
                return loiterCuts;
            DestinationConstraintExtractor.DestinationConstraintSet destSet =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    extraction.Constraints, plan.TargetBody, bodyInfo);
            if (!ArrivalHoldPlanner.UsesMoonConfigurationHold(destSet, mode))
                return loiterCuts;
            constrainedMoons = destSet.ConstrainedMoonCount;
            postEntryCuts = count;
            return launchSideCuts != null && launchSideCuts.Count > 0 ? launchSideCuts : null;
        }

        /// <summary>
        /// True when an engaged parking-path descent trigger and the unit's rotation hold disagree:
        /// the build shift moves the parking conic's end earlier (a negative
        /// <paramref name="captureShiftSeconds"/>) but not past the hold's place on the clock, so the
        /// held clock reaches the conic end up to one hold later than the trigger's entry time, which
        /// does not count the hold. The build shift stands for every window: the resolver tries it
        /// first, and a window that falls back faithful (shift 0) needs no hold either, its trigger
        /// firing at the instant the hold would have aligned. A station, joint or moon configuration
        /// hold is left alone (the trigger does not align those). Pure.
        /// </summary>
        internal static bool ParkingTriggerDisplacesArrivalHold(
            in ArrivalHoldPlanner.ArrivalHoldResult hold, double captureShiftSeconds, double seamUT)
        {
            if (!hold.Applied || hold.IsStationHold || hold.IsJointHold || hold.IsConfigHold)
                return false;
            return captureShiftSeconds < 0.0 && seamUT + captureShiftSeconds > hold.HoldAtUT;
        }

        /// <summary>The arrival shapes the W1 landings A2 retry gives a plain hold (see
        /// <see cref="RetryPlainHoldKeepingDestinationLoiterWhole"/>).</summary>
        internal enum WholeLoiterHoldShape
        {
            /// <summary>Not a shape the retry touches: today's answer stands.</summary>
            None,
            /// <summary>A landing on the target on the single-period rotation hold: a
            /// Supported, station-free set with at most one constrained moon, alignment not
            /// Drop.</summary>
            Landing,
            /// <summary>A dock to a destination station: a Supported set with a
            /// station, no landing rotation and no constrained moon.</summary>
            StationDock,
        }

        /// <summary>
        /// Which arrival the A2 retry applies to (review F3: the joint landing+station hold, the
        /// 2+ moon configuration hold and an Unsupported set keep today's answer). A landing and a
        /// station dock alike, on the direct path (where PR A's fence reads the final hold and leaves
        /// the descent trigger off) and on the parking path where no trigger engages (a flight as fast
        /// as the circular estimate or faster, or a descent the trigger cannot follow): there nothing
        /// but the hold aligns the arrival. Where the parking-path trigger engages
        /// (<paramref name="parkingTriggerTimesArrival"/>) it aligns the landing itself, from the
        /// shifted capture conic end and with the arrival hold left out, so a hold there would start
        /// the descent before the held clock reaches the deorbit point. Pure.
        /// </summary>
        internal static WholeLoiterHoldShape ClassifyWholeLoiterHoldShape(
            DestinationConstraintExtractor.DestinationConstraintSet destSet,
            TransitedBodyRotationMode mode, bool parkingTriggerTimesArrival)
        {
            if (parkingTriggerTimesArrival || !destSet.Supported || destSet.IsJointLandingStation)
                return WholeLoiterHoldShape.None;
            if (destSet.HasLandingRotation)
            {
                return !destSet.HasStation
                    && mode != TransitedBodyRotationMode.Drop
                    && destSet.ConstrainedMoonCount <= 1
                    && !ArrivalHoldPlanner.UsesMoonConfigurationHold(destSet, mode)
                    ? WholeLoiterHoldShape.Landing
                    : WholeLoiterHoldShape.None;
            }
            return destSet.HasStation && destSet.ConstrainedMoonCount == 0
                ? WholeLoiterHoldShape.StationDock
                : WholeLoiterHoldShape.None;
        }

        /// <summary>
        /// True when a hold of up to one whole align period, plus the launch hold's borrow of up
        /// to one launch-body day, fits the cadence after the compressed span, so no window's hold
        /// is ever clamped. The same room rule as PR A's fence
        /// (<see cref="Parsek.Reaim.DescentTrigger.DecideDirectPathTrigger"/>). Pure.
        /// </summary>
        internal static bool WholeAlignPeriodFits(
            double compressedSpanSeconds, double alignPeriodSeconds,
            double launchHoldPeriodSeconds, double cadenceSeconds)
        {
            double tLaunch = double.IsNaN(launchHoldPeriodSeconds) || double.IsInfinity(launchHoldPeriodSeconds)
                ? 0.0 : Math.Abs(launchHoldPeriodSeconds);
            if (double.IsNaN(compressedSpanSeconds) || double.IsNaN(alignPeriodSeconds)
                || double.IsInfinity(alignPeriodSeconds) || alignPeriodSeconds <= 0.0
                || double.IsNaN(cadenceSeconds) || double.IsInfinity(cadenceSeconds) || cadenceSeconds <= 0.0)
                return false;
            return compressedSpanSeconds + alignPeriodSeconds + tLaunch <= cadenceSeconds;
        }

        /// <summary>
        /// W1 landings A2 (owner ruling: every looped landing pauses at the SOI edge; review F1:
        /// docks after a parking orbit of 2+ revolutions get a station hold), except an arrival the
        /// parking-path descent trigger times (<paramref name="parkingTriggerTimesArrival"/>). When the
        /// unit's hold is not applied because the plain hold refuses a loiter cut after the SOI
        /// entry (the P4 re-timer declined, or the arrival is a station dock P4 never serves), the
        /// plain hold is computed again with the destination loiter whole (launch-side cuts only),
        /// as <see cref="ComputeArrivalHoldKeepingMoonLoiterWhole"/> does for moons. The retry
        /// applies only to the shapes <see cref="ClassifyWholeLoiterHoldShape"/> names, and only
        /// when its hold has room for a whole align period (<see cref="WholeAlignPeriodFits"/>):
        /// a hold the clock would clamp lands off the recorded spot, so a unit with no room keeps
        /// today's answer and cuts (without <paramref name="roomToWaitAtTarget"/> the flight alone has
        /// to fit, <see cref="LandingFits"/>). Every other unit returns <paramref name="hold"/> and
        /// <paramref name="loiterCuts"/> unchanged. One Info line when the retry engages or is
        /// refused for room. Pure apart from the log.
        /// </summary>
        internal static ArrivalHoldPlanner.ArrivalHoldResult RetryPlainHoldKeepingDestinationLoiterWhole(
            string missionName, ConstraintExtraction extraction, ReaimMissionPlan plan,
            ArrivalHoldPlanner.ArrivalHoldResult hold,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            TransitedBodyRotationMode mode, double phaseAnchorUT, double spanStartUT,
            IBodyInfo bodyInfo, double effectiveCadence, double span,
            double launchHoldPeriodSeconds,
            bool parkingTriggerTimesArrival,
            out IReadOnlyList<GhostPlaybackLogic.LoopCut> cutsUsed, bool roomToWaitAtTarget = true)
        {
            cutsUsed = loiterCuts;
            if (hold.Applied || loiterCuts == null || loiterCuts.Count == 0 || bodyInfo == null
                || string.IsNullOrEmpty(plan.TargetBody))
                return hold;
            int postEntryCuts = 0;
            for (int i = 0; i < loiterCuts.Count; i++)
                if (loiterCuts[i].EndUT > plan.RecordedArrivalUT)
                    postEntryCuts++;
            if (postEntryCuts == 0)
                return hold;

            DestinationConstraintExtractor.DestinationConstraintSet destSet =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    extraction.Constraints, plan.TargetBody, bodyInfo);
            WholeLoiterHoldShape shape = ClassifyWholeLoiterHoldShape(
                destSet, mode, parkingTriggerTimesArrival);
            if (shape == WholeLoiterHoldShape.None)
                return hold;

            IReadOnlyList<GhostPlaybackLogic.LoopCut> wholeCuts =
                launchSideCuts != null && launchSideCuts.Count > 0 ? launchSideCuts : null;
            double launchCut = GhostPlaybackLogic.TotalCutLength(wholeCuts);
            double compressedWhole = (launchCut > 0.0 && launchCut < span) ? span - launchCut : span;
            ArrivalHoldPlanner.ArrivalHoldResult retry = ArrivalHoldPlanner.ComputeArrivalHold(
                extraction.Constraints, plan.TargetBody, plan.RecordedArrivalUT,
                mode, phaseAnchorUT, spanStartUT, wholeCuts, bodyInfo);
            var ic = CultureInfo.InvariantCulture;
            string shapeName = shape == WholeLoiterHoldShape.Landing ? "landing" : "dock";
            if (!retry.Applied)
            {
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim",
                        $"MissionLoopUnit: mission='{missionName}' whole-loiter hold declined " +
                        $"reason=no-hold dest={plan.TargetBody} shape={shapeName} " +
                        $"droppedPostEntryCuts={postEntryCuts.ToString(ic)} " +
                        "(today's cuts kept, no arrival hold)");
                return hold;
            }
            if (!LandingFits(compressedWhole, retry.AlignPeriodSeconds,
                    launchHoldPeriodSeconds, effectiveCadence, roomToWaitAtTarget))
            {
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim",
                        $"MissionLoopUnit: mission='{missionName}' whole-loiter hold declined " +
                        $"reason=no-room dest={plan.TargetBody} shape={shapeName} " +
                        $"compressedSpan={compressedWhole.ToString("R", ic)}s " +
                        $"Talign={retry.AlignPeriodSeconds.ToString("R", ic)}s " +
                        $"launchHold={launchHoldPeriodSeconds.ToString("R", ic)}s " +
                        $"cadence={effectiveCadence.ToString("R", ic)}s " +
                        "(today's cuts kept, no arrival hold)");
                return hold;
            }
            cutsUsed = wholeCuts;
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' whole-loiter hold keeps the destination " +
                    $"loiter whole: dest={plan.TargetBody} shape={shapeName} " +
                    $"droppedPostEntryCuts={postEntryCuts.ToString(ic)} " +
                    $"keptLaunchSideCuts={(wholeCuts?.Count ?? 0).ToString(ic)} " +
                    $"compressedSpan={compressedWhole.ToString("R", ic)}s " +
                    $"Talign={retry.AlignPeriodSeconds.ToString("R", ic)}s " +
                    $"hold={retry.HoldSeconds.ToString("R", ic)}s " +
                    $"cadence={effectiveCadence.ToString("R", ic)}s mode={mode}");
            return retry;
        }

        // Try the M-MIS-2 P4 joint destination-loiter trim + arrival hold for a re-aim landing.
        // Resolves the destination rotation constraint (its phase offset carries the recorded deorbit
        // anchor) and the destination constraint set, then defers to the pure DestinationLoiterTrim
        // solver. Returns None (the caller falls through to the shipped ComputeArrivalHold) when the
        // target has no landing rotation constraint or the solver declines. surfaceUT: the recorded instant
        // to line up with; NaN for the constraint's own, the first part over the target's ground.
        private static DestinationLoiterTrim.DestinationLoiterTrimResult TrySolveDestinationLoiterTrim(
            ConstraintExtraction extraction, ReaimMissionPlan plan,
            IReadOnlyList<ReaimLoiterCompressor.LoiterRun> loiterRuns,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            double phaseAnchorUT, double spanStartUT, double spanSeconds,
            TransitedBodyRotationMode mode, IBodyInfo bodyInfo, double surfaceUT = double.NaN)
        {
            if (bodyInfo == null || string.IsNullOrEmpty(plan.TargetBody))
                return DestinationLoiterTrim.DestinationLoiterTrimResult.None;
            if (!TryFindTargetRotationConstraint(
                    extraction.Constraints, plan.TargetBody, out PhaseConstraint destRotation))
                return DestinationLoiterTrim.DestinationLoiterTrimResult.None;
            DestinationConstraintExtractor.DestinationConstraintSet destSet =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    extraction.Constraints, plan.TargetBody, bodyInfo);
            // The deorbit anchor: the destination rotation constraint's phase offset is the earliest
            // target-body surface-section start relative to UT0. INVARIANT: UT0 == spanStartUT - both
            // derive from the same ComputeTrimmedMemberWindows span (extraction.UT0 is hard-asserted
            // within 1s of spanStartUT in BuildPhasingKnobInput rule 5), so adding spanStartUT recovers
            // the recorded surface UT.
            double recordedDestSurfaceUT = double.IsNaN(surfaceUT)
                ? spanStartUT + destRotation.PhaseOffsetSeconds : surfaceUT;
            return DestinationLoiterTrim.SolveTrimAndHold(
                loiterRuns, launchSideCuts, destSet, destRotation, extraction.LaunchBodyName,
                plan.TargetBody, plan.RecordedArrivalUT, recordedDestSurfaceUT,
                bodyInfo.RotationPeriod(plan.TargetBody), phaseAnchorUT, spanStartUT, spanSeconds,
                mode, DestinationLoiterTrim.DefaultMaxKeepRevs, bodyInfo);
        }

        // The Rotation constraint on the target body (the landing rotation), or false. Mirrors the
        // DestRotation selection DestinationConstraintExtractor performs.
        private static bool TryFindTargetRotationConstraint(
            IReadOnlyList<PhaseConstraint> constraints, string targetBody, out PhaseConstraint found)
        {
            found = default(PhaseConstraint);
            if (constraints == null || string.IsNullOrEmpty(targetBody))
                return false;
            for (int i = 0; i < constraints.Count; i++)
            {
                if (constraints[i].Kind == ConstraintKind.Rotation
                    && constraints[i].BodyName == targetBody)
                {
                    found = constraints[i];
                    return true;
                }
            }
            return false;
        }

        private static void LogArrivalAmberTransition(string treeId, string missionName, string reason)
        {
            if (SuppressLogging)
                return;
            string key = treeId ?? "?";
            lastArrivalAmberReasonByTree.TryGetValue(key, out string prev);
            if (string.Equals(prev, reason, StringComparison.Ordinal))
                return;
            lastArrivalAmberReasonByTree[key] = reason;
            ParsekLog.Info("Reaim",
                reason != null
                    ? $"Arrival amber SET: tree={key} mission='{missionName}' {reason}"
                    : $"Arrival amber CLEARED: tree={key} mission='{missionName}'");
        }

        // The display name of the mission owning a tree, for the seam-marker text ("see mission
        // 'CD Freighter'"). Sourced from the mission list this build was HANDED rather than from
        // MissionStore, so the builder stays pure and headlessly testable. Missions are one per tree
        // for the manual population; the unioned route-mission list can add a second entry for a
        // tree, in which case the first wins - a naming tie-break, never a behavior fork. Null when
        // no mission covers the tree (the text then names the vessel with no mission clause).
        internal static string ResolveMissionNameForTree(
            IReadOnlyList<Mission> missions, string treeId)
        {
            if (missions == null || string.IsNullOrEmpty(treeId))
                return null;
            for (int i = 0; i < missions.Count; i++)
            {
                Mission m = missions[i];
                if (m != null && string.Equals(m.TreeId, treeId, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(m.Name))
                    return m.Name;
            }
            return null;
        }

        /// <summary>
        /// The recordings drawn on a loop unit's clock without being its members: every committed
        /// recording whose <see cref="Recording.LoopSyncParentIdx"/> names a member (the engine
        /// replays it on that member's clock), and every debris recording of the mission's tree
        /// (a stage dropped anywhere in the flight; a debris recording the optimizer has not linked
        /// yet still counts, so the set fails toward keeping today's look). None of them is ever
        /// re-aimed, so the orbit-arrival turn reads them (OrbitArrivalTurn reason
        /// <c>debris-at-target</c>), and the landing turn classifies each one
        /// (OrbitArrivalTurn.ClassifyLandingRider: an unlinked one at the target declines it,
        /// <c>debris-unlinked</c>). <paramref name="tree"/> is the counting tree, so the stages of a
        /// replaced attempt are no riders. Pure.
        /// </summary>
        internal static List<Recording> CollectLoopRiders(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, RecordingTree tree)
        {
            var riders = new List<Recording>();
            if (committed == null)
                return riders;
            var members = new HashSet<int>();
            if (memberIndices != null)
                for (int m = 0; m < memberIndices.Count; m++)
                    members.Add(memberIndices[m]);
            for (int ci = 0; ci < committed.Count; ci++)
            {
                Recording cr = committed[ci];
                if (cr == null || members.Contains(ci))
                    continue;
                bool linked = cr.LoopSyncParentIdx >= 0 && members.Contains(cr.LoopSyncParentIdx);
                bool treeDebris = cr.IsDebris && !string.IsNullOrEmpty(tree?.Id)
                    && string.Equals(cr.TreeId, tree.Id, StringComparison.Ordinal)
                    && cr.RecordingId != null && tree.Recordings.ContainsKey(cr.RecordingId);
                if (linked || treeDebris)
                    riders.Add(cr);
            }
            return riders;
        }

        private static RecordingTree FindTree(IReadOnlyList<RecordingTree> trees, string treeId)
        {
            if (trees == null || string.IsNullOrEmpty(treeId))
                return null;
            for (int i = 0; i < trees.Count; i++)
                if (trees[i] != null && trees[i].Id == treeId)
                    return trees[i];
            return null;
        }

        // The body a member's trajectory STARTS on, for descent-set identification: StartBodyName when set,
        // else the first recorded point's body, else the first OrbitSegment's body (a body-fixed approach
        // member may have no OrbitSegments, so Points is the reliable fallback). Null when indeterminable.
        private static string MemberStartBody(Recording rec)
        {
            if (rec == null)
                return null;
            if (!string.IsNullOrEmpty(rec.StartBodyName))
                return rec.StartBodyName;
            if (rec.Points != null && rec.Points.Count > 0 && !string.IsNullOrEmpty(rec.Points[0].bodyName))
                return rec.Points[0].bodyName;
            if (rec.OrbitSegments != null && rec.OrbitSegments.Count > 0)
                return rec.OrbitSegments[0].bodyName;
            return null;
        }

        /// <summary>
        /// Builder-side half of the M4b phasing-knob engagement
        /// (docs/dev/plans/mission-loiter-knob.md sections 3.2/5): detects the phasing run on the
        /// mission's SELF-LINE segments - every member sharing the OWNER's launch identity
        /// (pid + guid via <see cref="VesselLaunchIdentity.RecordingsShareLaunch"/>), so a CHAIN
        /// mission whose parking orbit lives in a continuation segment still engages (the
        /// 2026-06-11 playtest miss: the chain ROOT carries no OrbitSegments at all). Same-launch
        /// chain segments are ONE vessel's sequential timeline, so flattening them is safe; the
        /// per-member discipline of the re-aim branch guards against interleaving OTHER vessels'
        /// segments, and the identity gate excludes exactly those (the dock-merged partner, debris,
        /// probes - a partner's parked orbit is a loiter but never OUR phasing instrument).
        /// Computes the rendezvous/SOI guard UT and packages the run + the static cuts for earlier
        /// compressible runs. Returns null (knob disengaged, schedule built as today) when no
        /// compressible self-line loiter lies in-span before the guard, when the extraction UT0
        /// and span start do not coincide (rule 5 - the residual derivation assumes the schedule's
        /// launch grid and the clock's phase origin share an origin), or when inputs are degenerate.
        /// Rules 3/4 (anchor placement, shiftable partition) live in TryBuildRelaunchSchedule.
        /// Pure apart from gated Verbose logging.
        /// </summary>
        internal static PhasingKnobInput BuildPhasingKnobInput(
            IReadOnlyList<Recording> committed,
            IReadOnlyList<int> memberIndices,
            int ownerIndex,
            ConstraintExtraction extraction,
            double spanStartUT,
            double spanEndUT,
            IBodyInfo bodyInfo,
            string missionName)
        {
            var ic = CultureInfo.InvariantCulture;
            if (bodyInfo == null || committed == null
                || ownerIndex < 0 || ownerIndex >= committed.Count)
                return null;

            // Rule 5 (defensive origin coincidence). One second of slack: both values come from the
            // same member-window scan today, so any real divergence is a builder routing bug.
            if (double.IsNaN(extraction.UT0) || Math.Abs(extraction.UT0 - spanStartUT) > 1.0)
            {
                if (!SuppressLogging)
                    ParsekLog.Verbose("Mission",
                        $"phasing knob disengaged: mission='{missionName}' UT0=" +
                        $"{extraction.UT0.ToString("F0", ic)} spanStart={spanStartUT.ToString("F0", ic)} " +
                        "do not coincide (rule 5)");
                return null;
            }

            Recording owner = committed[ownerIndex];
            if (owner == null)
                return null;

            List<OrbitSegment> segs = GatherSelfLineSegments(
                committed, memberIndices, ownerIndex, out int selfMembers, out _);
            if (segs.Count == 0)
                return null; // no loiter source on the self line: quietly no knob (common case)

            List<ReaimLoiterCompressor.LoiterRun> runs =
                ReaimLoiterCompressor.DetectRuns(segs, bodyInfo.GravParameter);
            if (runs.Count == 0)
                return null; // no closed-orbit loiter at all: quietly no knob

            double guardUT = ComputeCoastGuardUT(
                segs, extraction, spanEndUT, out HashSet<string> rendezvousBodies);
            string launchBody = extraction.LaunchBodyName;

            // Phasing run = the LAST launch-body run ending before the guard (the parking orbit the
            // player phase-matched with). Earlier compressible runs get static keepRevs=1 cuts.
            // IN-SPAN REQUIREMENT (review finding): the owner's OrbitSegments are NOT clipped to
            // the unit span, and a trimmed mission (interval exclusions) can start its render
            // window mid-recording - a run (or part of one) BEFORE spanStartUT would produce cuts
            // referencing out-of-span UTs, which the span clock's effSpan/Decompress composition
            // cannot represent (the cut shortens effSpan but never maps back for in-span samples).
            // A run not entirely inside [spanStartUT, guardUT] is therefore never the phasing run
            // and never a static cut; if that excludes every candidate, the knob fails closed.
            // (EndUT <= guardUT <= spanEndUT already bounds the upper edge; the start needs the
            // explicit spanStartUT check.)
            int phasingIdx = -1;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].StartUT < spanStartUT - 1e-6)
                    continue;
                if (runs[i].EndUT > guardUT + 1e-6)
                    continue;
                if (!IsPhasingRunBodyAccepted(runs[i].BodyName, launchBody, rendezvousBodies))
                    continue;
                phasingIdx = i;
            }
            if (phasingIdx < 0)
            {
                if (!SuppressLogging)
                    ParsekLog.Verbose("Mission",
                        $"phasing knob disengaged: mission='{missionName}' " +
                        $"runs={runs.Count.ToString(ic)} none lie in-span before guardUT=" +
                        $"{guardUT.ToString("F0", ic)} on body '{launchBody ?? "?"}' (rule 2; " +
                        $"spanStart={spanStartUT.ToString("F0", ic)})");
                return null;
            }

            var staticCuts = new List<GhostPlaybackLogic.LoopCut>();
            for (int i = 0; i < phasingIdx; i++)
            {
                if (runs[i].StartUT < spanStartUT - 1e-6)
                    continue;
                if (runs[i].EndUT > guardUT + 1e-6)
                    continue;
                if (!IsPhasingRunBodyAccepted(runs[i].BodyName, launchBody, rendezvousBodies))
                    continue;
                if (runs[i].WholeRevs > 1)
                {
                    staticCuts.Add(new GhostPlaybackLogic.LoopCut
                    {
                        StartUT = runs[i].StartUT,
                        LengthSeconds = (runs[i].WholeRevs - 1) * runs[i].PeriodSeconds,
                    });
                }
            }

            ReaimLoiterCompressor.LoiterRun phasing = runs[phasingIdx];
            if (!SuppressLogging)
            {
                ParsekLog.Verbose("Mission",
                    $"phasing knob candidate: mission='{missionName}' run=[" +
                    $"{phasing.StartUT.ToString("F0", ic)},{phasing.EndUT.ToString("F0", ic)}] " +
                    $"T={phasing.PeriodSeconds.ToString("F1", ic)}s R={phasing.WholeRevs.ToString(ic)} " +
                    $"staticCuts={staticCuts.Count.ToString(ic)} guardUT={guardUT.ToString("F0", ic)} " +
                    $"selfMembers={selfMembers.ToString(ic)} selfSegs={segs.Count.ToString(ic)}");
                // The destination-body case: the selected phasing run is a parking loiter AROUND a
                // rendezvous body (e.g. a Mun-station dock), not the launch body. Name the body so the
                // log shows the knob engaged past the SOI entry into the destination, not on the pad.
                if (!string.IsNullOrEmpty(launchBody) && phasing.BodyName != launchBody)
                    ParsekLog.Verbose("Mission",
                        $"phasing knob rendezvous-body loiter: mission='{missionName}' " +
                        $"body='{phasing.BodyName ?? "?"}' (launch body '{launchBody}') run=[" +
                        $"{phasing.StartUT.ToString("F0", ic)},{phasing.EndUT.ToString("F0", ic)}] " +
                        $"R={phasing.WholeRevs.ToString(ic)}");
            }
            return new PhasingKnobInput
            {
                RunStartUT = phasing.StartUT,
                RunEndUT = phasing.EndUT,
                PeriodSeconds = phasing.PeriodSeconds,
                RecordedRevs = phasing.WholeRevs,
                StaticCuts = staticCuts,
                SpanSeconds = spanEndUT - spanStartUT,
            };
        }

        // Self-line segment gather: the owner plus every member of the SAME launch (chain
        // continuation segments share the launch pid + guid; the partner / debris / probes do
        // not). Sequential segments of one timeline sort cleanly into one list. An unusable owner
        // gives none.
        private static List<OrbitSegment> GatherSelfLineSegments(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, int ownerIndex,
            out int selfMembers, out HashSet<string> recordingIds)
        {
            var segs = new List<OrbitSegment>();
            recordingIds = new HashSet<string>(StringComparer.Ordinal);
            selfMembers = 0;
            Recording owner = committed != null && ownerIndex >= 0 && ownerIndex < committed.Count
                ? committed[ownerIndex] : null;
            if (owner == null)
                return segs;
            for (int mi = 0; mi < (memberIndices?.Count ?? 0); mi++)
            {
                int idx = memberIndices[mi];
                if (idx < 0 || idx >= committed.Count)
                    continue;
                Recording rec = committed[idx];
                if (rec == null)
                    continue;
                bool isSelf = idx == ownerIndex
                    || VesselLaunchIdentity.RecordingsShareLaunch(owner, rec);
                if (!isSelf)
                    continue;
                selfMembers++;
                if (!string.IsNullOrEmpty(rec.RecordingId))
                    recordingIds.Add(rec.RecordingId);
                if (rec.OrbitSegments != null)
                    segs.AddRange(rec.OrbitSegments);
            }
            segs.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            return segs;
        }

        private static double ComputeCoastGuardUT(
            IReadOnlyList<OrbitSegment> segs, ConstraintExtraction extraction, double spanEndUT,
            out HashSet<string> rendezvousBodies)
        {
            // Guard UT (rule 2 / the 4.3 cut-placement rule): never cut at or past the first
            // vessel rendezvous, never across a GENUINE third-body SOI boundary.
            double guardUT = spanEndUT;
            var constraints = extraction.Constraints;
            // Rendezvous bodies = the body each VesselOrbital station ORBITS (BodyName, set to the
            // orbited body by ClassifyVesselOrbitalConstraint). The phasing parking loiter that aligns
            // a destination-body dock (e.g. a Mun-station rendezvous) is AROUND that body, AFTER the
            // SOI entry into it. Treating the SOI entry into a rendezvous body as a guard would
            // structurally exclude that loiter; only a genuine THIRD body (neither launch nor a
            // rendezvous body, e.g. Minmus on a Kerbin->Mun->Minmus hop) must clamp the guard.
            rendezvousBodies = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < (constraints?.Count ?? 0); i++)
            {
                if (constraints[i].Kind != ConstraintKind.VesselOrbital)
                    continue;
                double rendezvousUT = extraction.UT0 + constraints[i].PhaseOffsetSeconds;
                if (rendezvousUT < guardUT)
                    guardUT = rendezvousUT;
                if (!string.IsNullOrEmpty(constraints[i].BodyName))
                    rendezvousBodies.Add(constraints[i].BodyName);
            }
            string launchBody = extraction.LaunchBodyName;
            if (!string.IsNullOrEmpty(launchBody))
            {
                for (int i = 0; i < segs.Count; i++)
                {
                    if (segs[i].isPredicted || string.IsNullOrEmpty(segs[i].bodyName))
                        continue;
                    // Skip the launch body AND any rendezvous body: their orbit segments (the pad
                    // ascent, the destination-body parking loiter) are legitimate phasing-run terrain.
                    // Clamp + stop only at the first segment whose body is NEITHER - a real SOI entry
                    // into a third body the schedule cannot phase against.
                    if (segs[i].bodyName == launchBody || rendezvousBodies.Contains(segs[i].bodyName))
                        continue;
                    if (segs[i].startUT < guardUT)
                        guardUT = segs[i].startUT;
                    break;
                }
            }
            return guardUT;
        }

        /// <summary>
        /// A loiter run is eligible to be the phasing run (or a static keepRevs=1 cut) when it sits on
        /// the LAUNCH body (the pad parking orbit the player phase-matched against) OR on a RENDEZVOUS
        /// body (the body a VesselOrbital station orbits - a destination-body dock parks around it,
        /// after the SOI entry). A run on any third body (a genuine SOI fly-by the schedule cannot
        /// phase against) is excluded. An empty <paramref name="launchBody"/> accepts every run (the
        /// degenerate no-launch-body fallback, unchanged). Pure.
        /// </summary>
        internal static bool IsPhasingRunBodyAccepted(
            string runBodyName, string launchBody, HashSet<string> rendezvousBodies)
        {
            if (string.IsNullOrEmpty(launchBody))
                return true;
            if (runBodyName == launchBody)
                return true;
            return rendezvousBodies != null
                && !string.IsNullOrEmpty(runBodyName)
                && rendezvousBodies.Contains(runBodyName);
        }
    }
}
