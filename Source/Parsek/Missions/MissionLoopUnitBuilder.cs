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
        /// <paramref name="missions"/> is the list <paramref name="built"/> was made from, as selected
        /// THIS frame: the unit of a mission whose ship did not leave (<see cref="Mission.WaitsForLaunch"/>)
        /// is left out too, so its members are in no scene's loop until the next launch leaves.
        /// </summary>
        internal static GhostPlaybackLogic.LoopUnitSet ResolveLiveUnits(
            string scene,
            GhostPlaybackLogic.LoopUnitSet built,
            GhostPlaybackLogic.LoopUnitSet previousLive,
            double currentUT,
            IReadOnlyList<IPlaybackTrajectory> standaloneLoopSource = null,
            IReadOnlyList<Mission> missions = null)
        {
            if (built == null)
                built = GhostPlaybackLogic.LoopUnitSet.Empty;
            TellLaunchesAtHome(built, missions, currentUT);
            List<int> waitingOwners = WaitingOwners(built, missions, currentUT);
            GhostPlaybackLogic.LoopUnitSet live = built.LiveAt(currentUT, waitingOwners);
            if (standaloneLoopSource != null)
                live = live.WithStandaloneLoopSource(standaloneLoopSource);
            if (ReferenceEquals(live, previousLive) || built.Count == 0)
                return live;

            // The waiting units are counted on their own: they are past their first instance.
            int waiting = waitingOwners?.Count ?? 0;
            GhostPlaybackLogic.LoopUnitSet flying = built.LeavingOut(waitingOwners);
            int pending = flying.Count - live.Count;
            int finishing = flying.CountFinishingEarlierRun(currentUT);
            if (pending == 0 && finishing == 0 && waiting == 0
                && (previousLive == null || previousLive.Count == live.Count))
                return live;

            var ic = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("Loop units live at UT=").Append(currentUT.ToString("F2", ic))
              .Append(" scene=").Append(scene ?? "?")
              .Append(": live=").Append(live.Count.ToString(ic))
              .Append(" beforeFirstInstance=").Append(pending.ToString(ic));
            if (finishing > 0)
                sb.Append(" finishingEarlierRun=").Append(finishing.ToString(ic));
            if (pending > 0)
            {
                sb.Append(" [");
                bool first = true;
                foreach (var kv in flying.UnitsByOwner)
                {
                    if (!GhostPlaybackLogic.IsLoopUnitBeforeFirstInstance(currentUT, kv.Value.At(currentUT)))
                        continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append("owner=#").Append(kv.Key.ToString(ic))
                      .Append(" members=").Append((kv.Value.MemberIndices?.Length ?? 0).ToString(ic))
                      .Append(" span=[").Append(kv.Value.SpanStartUT.ToString("F2", ic))
                      .Append(',').Append(kv.Value.SpanEndUT.ToString("F2", ic))
                      .Append("] anchor=").Append(kv.Value.At(currentUT).PhaseAnchorUT.ToString("F2", ic));
                }
                sb.Append("] (first run plays as an ordinary recording until the anchor)");
            }
            if (waiting > 0)
            {
                sb.Append(" waitingForLaunch=").Append(waiting.ToString(ic)).Append(" [");
                for (int i = 0; i < waiting; i++)
                    sb.Append(i > 0 ? ", owner=#" : "owner=#").Append(waitingOwners[i].ToString(ic));
                sb.Append("] (the ship did not leave, not drawn until a launch leaves)");
            }
            if (!SuppressLogging)
                ParsekLog.Info("MissionLoopFirstRun", sb.ToString());
            return live;
        }

        /// <summary>
        /// The owner indices in <paramref name="built"/> of the missions whose ship did not leave
        /// (<see cref="Mission.WaitsForLaunch"/>), in mission order. Null when none waits, so the steady
        /// state allocates nothing. A waiting mission whose unit was not built, or lost its owner slot to
        /// another mission of the same tree, names no owner: the unit drawn there is the other mission's.
        /// Of a flight with several ships under way it names the ships whose launch before
        /// <paramref name="currentUT"/> stayed home (<see cref="Mission.StayedHome"/>). Pure.
        /// </summary>
        internal static List<int> WaitingOwners(
            GhostPlaybackLogic.LoopUnitSet built, IReadOnlyList<Mission> missions, double currentUT)
        {
            if (built == null || missions == null || built.Count == 0)
                return null;
            List<int> owners = null;
            for (int i = 0; i < missions.Count; i++)
            {
                Mission mission = missions[i];
                bool anyHeld = mission != null && (mission.HeldLaunchUTs != null || !double.IsNaN(mission.HeldFromUT));
                if (mission == null || !(mission.WaitsForLaunch || anyHeld)
                    || !built.TryGetOwnerOfMission(mission.Id, out int owner))
                    continue;
                if (built.Ships != null && built.Ships.TryGet(owner, out GhostPlaybackLogic.FlightShips ships))
                {
                    for (int s = 0; s < ships.Count && anyHeld; s++)
                    {
                        // One that ends a run on the clock before is held by the launch of that run.
                        GhostPlaybackLogic.LoopUnit flying = ships[s].At(currentUT);
                        if (flying.Launches.TryGetActive(currentUT, out long launch)
                            && mission.StayedHome(flying.Launches.WindowUT(launch), HeldLaunchTolerance(flying, ships.Count)))
                            AddOwner(ref owners, flying.OwnerIndex);
                    }
                }
                else if (mission.WaitsForLaunch)
                    AddOwner(ref owners, owner);
            }
            return owners;
        }

        /// <summary>
        /// Tells the units of <paramref name="built"/>, each ship's own, which launches of their mission stayed home
        /// (<see cref="Mission.LaunchesAtHome"/>), those that finish a run on the clock before too: an older launch is
        /// drawn while it is under way, and one that never left is not (<see cref="LaunchTimings.StayedHome"/>).
        /// </summary>
        internal static void TellLaunchesAtHome(
            GhostPlaybackLogic.LoopUnitSet built, IReadOnlyList<Mission> missions, double currentUT)
        {
            if (built == null || missions == null || built.Count == 0)
                return;
            for (int i = 0; i < missions.Count; i++)
            {
                Mission mission = missions[i];
                if (mission == null || !built.TryGetOwnerOfMission(mission.Id, out int owner))
                    continue;
                if (built.Ships != null && built.Ships.TryGet(owner, out GhostPlaybackLogic.FlightShips ships))
                    for (int s = 0; s < ships.Count; s++)
                        TellLaunchesAtHome(ships[s], mission.LaunchesAtHome, currentUT, ships.Count);
                else if (built.UnitsByOwner.TryGetValue(owner, out GhostPlaybackLogic.LoopUnit unit))
                    TellLaunchesAtHome(unit, mission.LaunchesAtHome, currentUT, 1);
            }
        }

        private static void TellLaunchesAtHome(
            in GhostPlaybackLogic.LoopUnit unit, List<double> windowUTs, double currentUT, int ships)
        {
            unit.Launches?.SetStayedHome(windowUTs, HeldLaunchTolerance(unit, ships));
            GhostPlaybackLogic.LoopUnit flying = unit.At(currentUT);
            if (!ReferenceEquals(flying.Launches, unit.Launches))
                flying.Launches?.SetStayedHome(windowUTs, HeldLaunchTolerance(flying, ships));
        }

        private static void AddOwner(ref List<int> owners, int owner)
        {
            if (owners == null)
                owners = new List<int>();
            if (!owners.Contains(owner))
                owners.Add(owner);
        }

        /// <summary>
        /// The share of the shorter of the step between two launches and the run: a launch moves by up to a lap
        /// of its start station when that station is elsewhere on its orbit than when the launch was held, and by
        /// hours when its path is searched again, always far less than a step.
        /// </summary>
        private const double HeldLaunchMatchShare = 0.25;

        /// <summary>A held launch and a launch of <paramref name="unit"/> this close are one: the launch times
        /// are worked out again on every build. The unit of one of a flight's ships launches once in as many
        /// steps as there are <paramref name="ships"/>. Pure.</summary>
        internal static double HeldLaunchTolerance(in GhostPlaybackLogic.LoopUnit unit, int ships = 1)
        {
            double span = unit.SpanEndUT - unit.SpanStartUT, step = unit.CadenceSeconds / ships;
            return HeldLaunchMatchShare * (step > 0.0 ? Math.Min(step, span) : span);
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
        /// unit. A flight with several ships under way adds a unit per further ship on rows after the
        /// committed ones (<see cref="GhostPlaybackLogic.LoopUnitSet.Ships"/>), so a scene that draws by the
        /// set publishes its rows first (<see cref="PlaybackRows.Publish"/>).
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
            var built = new List<KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>>();
            var ownerByMissionId = new Dictionary<string, int>(System.StringComparer.Ordinal);

            for (int mi = 0; mi < missions.Count; mi++)
            {
                Mission mission = missions[mi];
                if (mission == null || !mission.LoopPlayback)
                    continue;

                if (!TryBuildMissionUnitHandingOver(
                        mission, trees, committed, indexById, autoLoopIntervalSeconds, bodyInfo,
                        transitedBodyRotationMode, forceFaithful, dockGraph, missions, supersedes,
                        out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray))
                    continue;

                unit = WithVesselsAsRecorded(unit, mission, trees, supersedes);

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
                foreach (GhostPlaybackLogic.LoopUnit ship in unit.Parted)
                {
                    unitsByOwner[ship.OwnerIndex] = ship.WithVesselsAsRecordedOf(unit);
                    foreach (int index in ship.MemberIndices)
                        ownerByIndex[index] = ship.OwnerIndex;
                }
                built.Add(new KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>(mission, unit));
                if (!string.IsNullOrEmpty(mission.Id) && !ownerByMissionId.ContainsKey(mission.Id))
                    ownerByMissionId.Add(mission.Id, unit.OwnerIndex);
            }

            if (built.Count == 0)
                return GhostPlaybackLogic.LoopUnitSet.Empty;

            GhostPlaybackLogic.ShipUnits ships = AddShips(
                built, trees, committed, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode, forceFaithful,
                supersedes, unitsByOwner, ownerByIndex);
            var units = new GhostPlaybackLogic.LoopUnitSet(unitsByOwner, ownerByIndex, ownerByMissionId, ships);
            if (bodyInfo is Parsek.Reaim.ITourBodies known)
                units = units.WithWaysOut(new Parsek.Reaim.PredictedWaysOut(known));
            if (!(bodyInfo is IStationGeometrySource stations))
                return units;
            IReadOnlyList<Recording> rows = RowsOf(committed, ships);
            units = units.WithBesideStations(new BesideStationPaths(stations, trees, rows));
            LetShipsGoOver(units, built, rows, bodyInfo is ILaunchClock clock ? clock.NowUT : double.NaN);
            return units;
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
            return TryBuildMissionUnitHandingOver(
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
        /// <para>Every caller goes through <see cref="TryBuildMissionUnitHandingOver"/>, which passes
        /// <paramref name="timing"/>.</para>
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
            in UnitTiming timing,
            out GhostPlaybackLogic.LoopUnit unit,
            out int[] memberArray)
        {
            unit = default;
            memberArray = System.Array.Empty<int>();

            // 1. Resolve the tree it flies.
            RecordingTree tree = FindTree(trees, MissionFlight.FlownTreeId(mission, trees));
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
            double spanStartFloorUT = Math.Max(mission.SpanStartFloorUT, timing.StartUT);
            var memberWindowByIndex = MissionMemberWindows.ComputeTrimmedMemberWindows(
                view, compRoots, committed, mission.ExcludedIntervalKeys, indexById,
                out int vesselWindowCount, out int skippedNotCommitted, spanStartFloorUT,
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
                    out int _, out int _, supersedes);
            }

            // Everything below times the flight that counts. The windows above needed the raw
            // structure (its keys are the ones the mission stores); a replaced attempt's docks and
            // legs would lend a station lock or a vessel line the loop never plays.
            MissionCountingFlight counting = MissionCountingFlight.Of(tree, structure, supersedes);
            tree = counting.TimedTree;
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
            if (!timing.EarlierRules)
                PutTheLeavingShipFirst(memberIndices, memberWindowByIndex, tree, committed, mission.Name);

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
            //        both floored at MinCycleDuration. Consumed by the no-overlap branch of every scene;
            //        a mission that overlaps itself launches on (b) everywhere, the Space Center too.
            //
            //    (b) Overlap cadence: the TRUE launch-to-launch period the player asked for. An interval
            //        nobody set asks for one ship after the other, which is (a). Before 1.0.7 it was read
            //        like a set one (Auto = the GLOBAL auto-loop interval, same as single recordings - NOT
            //        the span; an explicit period kept as-is). Floored at MinCycleDuration, then cap-clamped so ceil(span / cadence)
            //        stays within MaxOverlapMissionInstances (mirrors the per-recording
            //        ComputeEffectiveLaunchCadence cap, but over the SPAN at mission granularity).
            //        When this is shorter than the span the flight engine overlaps the whole mission
            //        with itself; when >= span it falls back to the single span instance.
            double span = spanEndUT - spanStartUT;
            LaunchSettings settings = LaunchSettings.For(mission, timing);
            IReadOnlyList<GhostPlaybackLogic.LoopCut> dockedCuts = ResolveStayCuts(
                mission, tree, committed, memberIndices, memberWindowByIndex, spanStartUT, spanEndUT, bodyInfo,
                settings, out int leadCuts);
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

            // An interval nobody set asks for no copies (owner ruling 2026-12-25): one ship flies after the other, also between
            // planets on the recorded timing. Several leave there only at the transfer windows of an aimed flight (ShipsFor).
            if (settings.UntouchedFliesOneShip && IsUntouchedInterval(mission) && !UntouchedIntervalAsksForCopies)
                overlapCadence = cadence;
            // The trip, read once from the final member windows and handed to everything below that
            // needs a station. A tree without a dock or an undock names none, and a build that writes no log does
            // not read it.
            MissionTrip readTrip = bodyInfo != null
                && (!SuppressLogging || (settings.UsesTripStations && (TripTiming.KnowsItsStations(mission) || HasDock(tree, orUndock: true))))
                ? TripTiming.Read(mission, tree, memberWindowByIndex, committed, settings.MeetsAStationAgain ? bodyInfo : null)
                : null;
            string tripRefusal = null;
            MissionTrip trip = TripTiming.KnowsItsStations(mission) ? TripTiming.Deciding(mission, readTrip)
                : settings.UsesTripStations ? LoopTripOf(readTrip, CopiesOverlap(
                    mission, overlapCadence, span, UntouchedIntervalAsksForCopies), out tripRefusal) : null;
            var drawn = new LaunchPlanRequest
            {
                Mission = mission, Settings = settings, Tree = tree, Committed = committed, MemberIndices = memberIndices,
                MemberWindowByIndex = memberWindowByIndex, Bodies = bodyInfo,
            };
            // One that docks with no second station: its first one is timed only beside several moons.
            if (trip == null && tripRefusal == null && settings.ReadsStationsAsFlown && settings.UsesTripStations
                && readTrip?.StartFocus.IsSet == true && readTrip.Problem == null && MeetsStationsOnATour(drawn))
                trip = readTrip;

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
            double firstPlayEndUT = timing.FloorLaunches(spanEndUT);
            baseAnchorUT = Math.Max(baseAnchorUT, firstPlayEndUT);

            // 7c. Mission periodicity (Phase 1, Tier 1): when the included config's constraints can
            //      be phase-locked, SNAP the anchor to the next faithful launch (UT0 + k*P at or
            //      after the loop-enable UT) and quantize the cadence to a multiple of P. This is a
            //      STRICT SUPERSET of today's behavior: with no body-info (tests / not yet wired) or
            //      an unsupported config (cross-parent / rendezvous / no constraints to lock) the
            //      solver returns the no-lock sentinel and we keep baseAnchorUT + the raw cadences
            //      EXACTLY as before (byte-identical to the merged #958 looping). Affects ONLY
            //      looping Missions; non-looping ghosts and per-recording auto-loop are untouched.
            LaunchPlan launch = LaunchPlan.AsRecorded(baseAnchorUT, cadence, overlapCadence);
            LaunchPlanRequest request = default;
            // Station meeting diagnostic (todo LOOPED-DOCK-LIVE-STATION, step 1): what today's
            // extraction did with a station, read-only. "skipped" = no extraction ran.
            string stationConstraintState = "skipped";
            uint emittedStationPid = 0;
            StationLockResult stationLock = default;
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
                // The destination of a trip between stations (todo ROUTES-FINISH-1-0-6 C3): the
                // extraction and the lock consider that station alone. None for a trip without one and
                // for every other mission.
                StationLockFocus routeFocus = trip?.LockFocus ?? StationLockFocus.None;
                var timingWindows = MissionMemberWindows.ComputeTimingMemberWindows(memberWindowByIndex, committed);
                // From here on a loop has its stations as its flight knows them, a route the live ones.
                IBodyInfo realBodies = bodyInfo;
                bodyInfo = StationsAsFlown.For(mission, settings, tree, trip, readTrip, timingWindows, committed, realBodies, timing.MeetsRecordedStations);
                OwnShips ownShips = settings.LeavesOutOwnShips ? counting.OwnShips : null;
                ConstraintExtraction extraction = ExtractPeriodicityConstraints(
                    view, compRoots, committed, mission.ExcludedIntervalKeys, bodyInfo,
                    spanStartFloorUT, routeFocus, supersedes, mission.RouteHiddenRecordingIds,
                    leavesOutBases: !timing.EarlierRules, ownShips: ownShips);
                // The lock is focused only when the extraction was: a cross-parent route keeps
                // today's extraction and lock, which the re-aim arrival hold reads.
                StationLockFocus lockFocus = extraction.RendezvousFocusApplied
                    ? routeFocus
                    : StationLockFocus.None;
                bool leavesOutBases = !timing.EarlierRules;
                if (settings.LeavesOutPassedShips && !routeFocus.IsSet
                    && TryTimeByItsOneStation(ref extraction, readTrip, ownShips, focus => ExtractPeriodicityConstraints(
                        view, compRoots, committed, mission.ExcludedIntervalKeys, bodyInfo,
                        spanStartFloorUT, focus, supersedes, mission.RouteHiddenRecordingIds,
                        leavesOutBases: leavesOutBases, ownShips: ownShips), mission.Name))
                    lockFocus = readTrip.DestinationFocus;
                departureExtraction = extraction;
                stationConstraintState = ClassifyStationConstraintState(extraction, out emittedStationPid);
                // Looped station dock step 3: lock the station constraint to the live station (or
                // add one from a foreign Dock branch point) when the live station still passes
                // the recorded meeting point. Runs in every build, logged or not, so the scene
                // drivers and the Missions window build the same unit. A station that does not
                // match leaves the extraction untouched.
                stationLock = StationPhaseLock.Apply(
                    ref extraction, tree, timingWindows, committed, bodyInfo, bodyInfo as IStationGeometrySource, lockFocus,
                    !timing.EarlierRules);
                double firstPassUT = FirstPassLandingStartUT(new LaunchPlanRequest
                {
                    Mission = mission, Settings = settings, Tree = tree, Trip = trip, ReadTrip = readTrip, Committed = committed,
                    MemberIndices = memberIndices, MemberWindowByIndex = memberWindowByIndex, SpanStartUT = spanStartUT,
                    SpanEndUT = spanEndUT, Bodies = bodyInfo, Extraction = extraction,
                }, timing, out string everyLapBecause);
                if (!timing.IsTrial)
                    LogFirstPassLanding(mission, spanStartUT, firstPassUT, everyLapBecause);
                if (!double.IsNaN(firstPassUT))
                    return TryBuildMissionUnit(
                        mission, trees, committed, indexById, autoLoopIntervalSeconds, realBodies, transitedBodyRotationMode,
                        forceFaithful, dockGraph, allMissions, supersedes, timing.BeginningAt(firstPassUT, firstPassUT - spanStartUT),
                        out unit, out memberArray);
                // A route keeps the reading of its destination whatever times it. One that only comes back to its
                // start station is read by that dock where the moon times it, else as before (UnitTiming.Earlier too).
                bool onlyComesBack = routeFocus.IsSet && !trip.DestinationFocus.IsSet;
                if (routeFocus.IsSet && (settings.CountsFromItsAnchor || onlyComesBack)
                    && (onlyComesBack || !TimesByDestination(extraction, stationLock, trip))
                    && !MeetsStationsOnATour(drawn)
                    && !MeetsBothStations(new LaunchPlanRequest
                    {
                        Mission = mission, Settings = settings, Tree = tree, Trip = trip, Committed = committed,
                        MemberIndices = memberIndices, MemberWindowByIndex = memberWindowByIndex, SpanStartUT = spanStartUT,
                        SpanEndUT = spanEndUT, DockedCuts = dockedCuts, Bodies = bodyInfo, Extraction = extraction,
                        StationLock = stationLock,
                    }, timingWindows))
                {
                    // A loop that needs more than its two stations in place is read again without them.
                    if (settings.CountsFromItsAnchor)
                    {
                        tripRefusal = onlyComesBack ? null : LaunchRefusals.MoreThanTwoStations;
                        trip = null;
                    }
                    routeFocus = StationLockFocus.None;
                    bodyInfo = StationsAsFlown.For(mission, settings, tree, trip, readTrip, timingWindows, committed, realBodies, timing.MeetsRecordedStations);
                    extraction = departureExtraction = ExtractPeriodicityConstraints(
                        view, compRoots, committed, mission.ExcludedIntervalKeys, bodyInfo,
                        spanStartFloorUT, routeFocus, supersedes, mission.RouteHiddenRecordingIds,
                        leavesOutBases: !timing.EarlierRules, ownShips: ownShips);
                    stationConstraintState = ClassifyStationConstraintState(extraction, out emittedStationPid);
                    stationLock = StationPhaseLock.Apply(
                        ref extraction, tree, timingWindows, committed, bodyInfo, bodyInfo as IStationGeometrySource,
                        leavesOutBases: !timing.EarlierRules);
                }
                if (settings.ReadsStationsAsFlown)
                {
                    if (!timing.IsTrial)
                        StationsAsFlown.Remember(mission, bodyInfo, !SuppressLogging);
                }
                else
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
                        trip, tree, timingWindows, bodyInfo as IStationGeometrySource);
                    originRead = true;
                    // Where the ship comes back to it the station may be farther off than it is where the ship left.
                    StationLockResult holds = originLock;
                    if (!settings.ReadsStationsAsFlown)
                    {
                        StationLockMemo.Remember(StationOriginLock.MemoKey(mission.Id), originLock);
                        if (trip.ReturnFocus.IsSet)
                        {
                            StationLockResult back = StationOriginLock.ReadReturn(
                                trip, tree, timingWindows, committed, bodyInfo as IStationGeometrySource);
                            StationLockMemo.Remember(StationLockMemo.ReturnKey(mission.Id), back);
                            if (originLock.State == StationLockState.NoConstraint && back.State == StationLockState.NotMatched)
                                holds = back;
                        }
                    }
                    StationLoopCancel.ObserveRouteBackingOrigin(mission, holds, committed);
                }
                else
                {
                    // A route backing mission whose route no longer starts at an orbital station
                    // (re-trimmed to another start) drops its last origin reading, so no stale
                    // reading outlives the origin until the next load.
                    StationLoopCancel.ForgetRouteBackingOrigin(mission);
                    StationLockMemo.Forget(StationOriginLock.MemoKey(mission.Id));
                }
                if (trip?.StartFocus.IsSet != true || !trip.ReturnFocus.IsSet)
                    StationLockMemo.Forget(StationLockMemo.ReturnKey(mission.Id));
                if (trip == null || (ReferenceEquals(trip.FromFirstStationAboveTheGround(), trip) && trip.FromSecondStation() == null))
                {
                    StationLoopCancel.ForgetRouteBackingFirst(mission);
                    StationLockMemo.Forget(StationLockMemo.FirstKey(mission.Id));
                }
                if (!StationNextLock.FocusFor(mission, trip).IsSet)
                    StationNextLock.Forget(mission, 0);
                // Read again further down, by a flight that is timed to a moon of its target.
                StationLockMemo.Forget(MoonStationLock.MemoKey(mission.Id));
                // The Logistics read side holds a route while its station is moved or gone. The unit is
                // built all the same: the route's loop clock consumes its dock crossings as held runs.
                StationLoopCancel.ObserveRouteBacking(mission, stationLock, committed);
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
                request = new LaunchPlanRequest
                {
                    Mission = mission,
                    Settings = settings,
                    Tree = tree,
                    Structure = structure,
                    Trip = trip,
                    TripRefusal = tripRefusal,
                    ReadTrip = readTrip,
                    Committed = committed,
                    MemberIndices = memberIndices,
                    MemberWindowByIndex = memberWindowByIndex,
                    FallMembers = fallMembers,
                    SpanStartUT = spanStartUT,
                    SpanEndUT = spanEndUT,
                    DockedCuts = dockedCuts,
                    LeadCuts = leadCuts,
                    CadenceSeconds = cadence,
                    OverlapCadenceSeconds = overlapCadence,
                    ReferenceUT = referenceUT - timing.WindowBeforeSeconds,
                    LaunchNotBeforeUT = referenceUT,
                    Bodies = bodyInfo,
                    RotationMode = transitedBodyRotationMode,
                    ForceFaithful = forceFaithful,
                    Extraction = settings.FollowsEarlierRules ? extraction.ForAnEarlierRun() : extraction,
                    DepartureExtraction = departureExtraction,
                    Periods = MissionPeriodicity.Solve(
                        extraction.Constraints, extraction.Support, extraction.UT0, referenceUT, bodyInfo),
                    StationLock = stationLock,
                    OriginLock = originLock,
                    OriginRead = originRead,
                };
                SpeedLimits limits = request.Limits;
                if (!SuppressLogging && !limits.AreStock)
                    ParsekLog.VerboseRateLimited("Mission", "speed-limits|" + mission.Id,
                        $"MissionLoopUnit: mission='{mission.Name}' its speed limits grow with the home planet: {limits}", 600.0);
                request.StationsAtMoons = ReadStationsAtMoons(request);
                LaunchPlanRequest read = request;
                LaunchPlan asRecorded = launch;
                if (request.StationsAtMoons != null && timing.RoomToWaitDocked > 0.0)
                {
                    request.StationsAtMoons.RoomToWaitDocked = timing.RoomToWaitDocked;
                    request.StationsAtMoons.AskAgain = true;
                }
                else
                    ChooseLaunches(ref request, mission, asRecorded, out launch);
                if (request.StationsAtMoons?.AskAgain == true)
                    ChooseLaunchesWithDockedWaits(ref request, read, mission, asRecorded, out launch);
                if (request.StationsAtMoons?.AreNeverTogether == true)
                {
                    // One that comes back may change that.
                    StationLockMemo.RememberDocks(mission.Id, request.StationsAtMoons.Docks);
                    request = read;
                    request.StationsAtMoons = null;
                    ChooseLaunches(ref request, mission, asRecorded, out launch);
                }
                if (settings.ReadsStationsAsFlown && !timing.MeetsRecordedStations && IsATourByItsRecordedStations(read, launch, timingWindows))
                {
                    if (!SuppressLogging)
                        ParsekLog.InfoRateLimited("Mission", "stations-as-recorded|" + mission.Id,
                            $"MissionLoopUnit: mission='{mission.Name}' no launch meets its pushed station (method={launch.Method ?? "none"}): " +
                            "the loop flies to it as recorded", 60.0);
                    return TryBuildMissionUnit(
                        mission, trees, committed, indexById, autoLoopIntervalSeconds, realBodies, transitedBodyRotationMode,
                        forceFaithful, dockGraph, allMissions, supersedes, timing.WithStationsAsRecorded(), out unit, out memberArray);
                }
                if (TimesNoDockBack(readTrip, launch))
                {
                    if (!SuppressLogging)
                        ParsekLog.InfoRateLimited("Mission", "docks-back-one-stop|" + mission.Id,
                            $"MissionLoopUnit: mission='{mission.Name}' no launch meets its station again after the flight to another body " +
                            $"(method={launch.Method ?? "none"}): both docks are read as one stop", 60.0);
                    return TryBuildMissionUnit(
                        mission, trees, committed, indexById, autoLoopIntervalSeconds, realBodies, transitedBodyRotationMode,
                        forceFaithful, dockGraph, allMissions, supersedes, timing.WithDocksBackAsOneStop(), out unit, out memberArray);
                }
                HoldByMoonStations(request, launch);
                if (launch.RelaunchSchedule != null)
                    launch.RelaunchSchedule.StopUTs = StopUTsOf(trip ?? readTrip, spanEndUT);
            }

            // 7e-ii. The docked time left out of the loop, a supply route's or a mission's own: the
            //        timing above is final, so the unit is known to be flat or not. None changes nothing.
            ApplyStayCuts(
                mission, settings, dockedCuts, leadCuts, autoLoopIntervalSeconds, launch.Reaim.HasValue || launch.ReaimSchedule.HasValue, spanStartUT, spanEndUT,
                launch.RelaunchSchedule, launch.PhaseLocked, request.Periods.P,
                ref launch.LoiterCuts, ref launch.PhaseAnchorUT, ref launch.CadenceSeconds, ref launch.OverlapCadenceSeconds);

            // M4c arrival-amber transition (set/clear once per change): evaluated on EVERY build,
            // not just inside the re-aim branch, so the amber also CLEARS when re-aim disengages,
            // the station vanishes, or the dual constraint resolves (arrivalHold defaults to None
            // with a null AmberReason on all those paths).
            if (!timing.IsTrial)
                LogArrivalAmberTransition(tree.Id, mission.Name, launch.ArrivalHold.AmberReason);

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
            if (launch.RelaunchSchedule != null && launch.RelaunchSchedule.IsStationLocked)
            {
                stationApproach = StationApproachPlanBuilder.TryBuild(
                    stationLock, tree, memberWindowByIndex, committed, launch.RelaunchSchedule,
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
                AimCoastToStation(stationApproach, stationLock, tree, memberWindowByIndex, committed, bodyInfo, launch.RelaunchSchedule, request.Limits);
                stationApproach = AddDocksBackAtTheMoon(stationApproach, stationLock, request, launch);
                stationApproach = AddLaterApproach(
                    stationApproach, launch, mission, tree, memberWindowByIndex, committed, LaterCoastAim.Of(request, launch));
                stationApproach = AddDocksBackHere(stationApproach, stationLock, request, launch);
                if (request.OriginRead && (launch.RelaunchSchedule.IsLoopChain || ComesToTheMoonsStationFirst(request, launch)))
                    stationApproach = AddStartStation(
                        stationApproach, request.Trip, request.OriginLock.AsRecorded, mission, tree, memberWindowByIndex, committed);
            }

            else if (launch.Reaim.HasValue)
                stationApproach = ApproachesBetweenPlanets(request, launch);
            if (launch.TourDocks != null)
                stationApproach = ApproachesOfTheTour(request, launch);

            // 7h. Departure turn (OrbitDepartureTurn): decided after ApplyReaim has settled every
            //     arrival hold, so no hold-room check reads a launch hold this turn would switch on.
            if (launch.Reaim.HasValue)
                launch.Reaim = StampDepartureTurn(request, launch);
            EngageMoonTurn(request, launch);
            ChooseWindowPaths(request, launch);
            AimWaysDown(launch.RelaunchSchedule, memberIndices, committed, tree, bodyInfo, mission, request.Limits);

            // 8. Build the unit (carrying the per-member trimmed render windows + the optional
            //    zero-drift schedule; null schedule => the existing uniform-cadence span clock; the
            //    optional re-aim plan + synodic schedule drive the flight engine's per-window transfer
            //    substitution).
            memberArray = memberIndices.ToArray();
            Dictionary<int, HashSet<uint>> memberHiddenPartPids =
                ResolveMemberHiddenPartPids(mission, indexById, memberArray);
            List<(uint Pid, string Guid)> realStations = StationsOfOtherMissions(readTrip, tree, memberWindowByIndex, committed);
            // Where ships part, each is drawn until the last of them is there. How long that is on its own clock differs with
            // the laps each launch leaves out: its window is long enough for all, and LaunchTimings.FlightEndUT ends it.
            double restSeconds = launch.Parted == null ? 0.0 : spanEndUT - spanStartUT;
            bool aStationWasMoved = false;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> DrawnWindows(bool stationsRecordedAgain) => WithSeams(WithDrawnTails(
                launch.MemberWindows ?? memberWindowByIndex, structure, committed, indexById, (launch.Parted == null ? spanEndUT : launch.SpanEndUT) + restSeconds, realStations, launch.Parted, memberWindowByIndex, stationsRecordedAgain,
                rec =>
                {
                    bool elsewhere = IsStationElsewhere(mission, tree, rec, committed, indexById, bodyInfo);
                    aStationWasMoved |= elsewhere;
                    return elsewhere;
                }), committed);
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> mainWindows = DrawnWindows(
                // A supply route flies to the real one and holds without it, so there is none to draw in its place.
                stationsRecordedAgain: launch.Parted == null && settings.ReadsStationsAsFlown);
            if (launch.Parted != null)
                foreach (LaunchPlan.PartedShip ship in launch.Parted)
                    ship.MemberWindows = WithSeams(WithDrawnTails(
                        ship.MemberWindows, structure, committed, indexById, ship.SpanEndUT + restSeconds, realStations, null, memberWindowByIndex), committed);
            AddPartedUnits(launch, ownerIndex, timing, request.Limits, memberHiddenPartPids, out GhostPlaybackLogic.LoopUnit[] parted);
            if (parted != null)
            {
                foreach (GhostPlaybackLogic.LoopUnit ship in parted)
                    memberIndices.RemoveAll(index => Array.IndexOf(ship.MemberIndices, index) >= 0);
                memberArray = memberIndices.ToArray();
                spanEndUT = launch.SpanEndUT;
                renderSpanEndUT = spanEndUT;
                foreach (int index in memberIndices)
                    renderSpanEndUT = Math.Max(renderSpanEndUT, mainWindows[index].EndUT);
            }
            // The transfer member's recorded segments ride the unit so the S4 site-align offset can
            // build its window's answer on demand (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE). The same
            // list the flight render and the map hand the resolver, so they share one entry.
            IReadOnlyList<OrbitSegment> transferMemberSegments =
                launch.TransferMemberRecordingId != null
                && launch.TransferMemberIndex >= 0 && launch.TransferMemberIndex < committed.Count
                && committed[launch.TransferMemberIndex] != null
                && committed[launch.TransferMemberIndex].RecordingId == launch.TransferMemberRecordingId
                    ? committed[launch.TransferMemberIndex].OrbitSegments
                    : null;
            // Each member's re-aim cache token (eligibility + plan digest), computed once here so every
            // reader of this unit (flight, map, span clock, route clock, render manifest) reads the
            // same token in O(1); a rebuild (the committed set or the missions changed) computes fresh
            // ones (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE).
            launch.Reaim = StampLeftAtHome(request, launch, mainWindows);
            launch.Reaim = StampLaterPieceDigests(committed, launch.Reaim, launch.ReaimSchedule, launch.LoiterCuts);
            Dictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys =
                BuildReaimMemberKeys(committed, memberArray, launch.Reaim, launch.ReaimSchedule);
            Recording laterPieceTransfer = ResolveLaterPieceTransfer(committed, launch.TransferMemberIndex, launch.Reaim);
            bool unturnedLaunchIsAligned = EngageDepartureTurnClock(
                launch.Reaim, bodyInfo, ref launch.LaunchHold.Engaged, ref launch.LaunchHold.RotationPeriodSeconds, ref launch.LaunchHold.SoiExitUT);
            unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex, memberArray, spanStartUT, spanEndUT, launch.CadenceSeconds, launch.PhaseAnchorUT,
                launch.OverlapCadenceSeconds, mainWindows, launch.RelaunchSchedule, launch.Reaim, launch.ReaimSchedule,
                launch.LoiterCuts, launch.ArrivalHold.HoldSeconds, launch.ArrivalHold.HoldAtUT,
                launch.ArrivalHold.AlignPeriodSeconds, launch.ArrivalHold.AmberReason,
                launch.LaunchHold.RotationPeriodSeconds, launch.LaunchHold.Engaged, launch.LaunchHold.SoiExitUT,
                launch.Descent.MemberIndices, launch.Descent.RecordedDeorbitUT, launch.Descent.EndUT,
                launch.Descent.RotationPeriodSeconds, launch.Descent.LoiterPeriodSeconds, launch.Descent.CaptureShiftSeconds,
                launch.Descent.ParkingConicEndUT, launch.TransferMemberIndex, launch.Descent.FirstDeorbitLegStartUT,
                launch.ArrivalHold.IsJointHold ? launch.ArrivalHold.JointSecondaryPeriodSeconds : double.NaN,
                launch.ArrivalHold.IsJointHold ? launch.ArrivalHold.JointSecondaryToleranceSeconds : double.NaN,
                launch.ArrivalHold.IsJointHold ? launch.ArrivalHold.JointMaxWholeHoldPeriods : 0,
                launch.TransferMemberRecordingId,
                seamMarkers,
                renderSpanEndUT,
                stationApproach,
                memberHiddenPartPids,
                transferMemberSegments,
                reaimMemberKeys,
                launch.Unreserved.CadenceSeconds,
                launch.Unreserved.PhaseAnchorUT,
                // Only a unit that turns its landing or its launch carries one (every clock reader
                // forwards it); a null source keeps every hold, launch advance and countdown as it was.
                arrivalTurnSource: BuildWindowTurnSource(
                    committed, launch.TransferMemberIndex, launch.Reaim, launch.ReaimSchedule, reaimMemberKeys,
                    unturnedLaunchIsAligned),
                // Only an engaged parking-path descent unit carries one: its trigger and loiter
                // clamps read each window's applied capture shift (W1 landings PR A3).
                descentCaptureShiftSource: BuildDescentCaptureShiftSource(
                    mission.Name, committed, launch.TransferMemberIndex, launch.Descent.MemberIndices,
                    launch.Descent.CaptureShiftSeconds, launch.Reaim, launch.ReaimSchedule, reaimMemberKeys),
                // The transfer member every switched-on later piece turns with (W1 step E2).
                laterPieceTransferRecordingId: laterPieceTransfer?.RecordingId,
                laterPieceTransferSegments: laterPieceTransfer?.OrbitSegments,
                launchCutShiftEndUT: ResolveLaunchCutShiftEnd(
                    mission, committed, memberIndices, launch.Reaim, launch.RelaunchSchedule, launch.LoiterCuts),
                launchSideTurnOf: LaunchSideTurnOf(launch.Reaim, launch.ReaimSchedule, bodyInfo),
                arrivalOrbitTurnOf: ArrivalOrbitTurnOf(
                    committed, launch.TransferMemberIndex, launch.Reaim, launch.ReaimSchedule, reaimMemberKeys, bodyInfo),
                launchOrbitTurnOf: LaunchOrbitTurnOf(
                    committed, launch.TransferMemberIndex, launch.Reaim, launch.ReaimSchedule, reaimMemberKeys, bodyInfo),
                launchSideMemberIndices: SelectLaunchSideMembers(
                    committed, memberIndices, launch.Descent.MemberIndices, launch.Reaim, bodyInfo),
                arrivalCutShift: ResolveArrivalCutShift(
                    mission, committed, memberIndices, launch.Reaim, launch.LoiterCuts, launch.ArrivalHold,
                    launch.Descent.MemberIndices != null, bodyInfo, launch.RetimedForUT),
                earlierRun: parted != null ? timing.EarlierRun?.WithRowsOf(ownerIndex, memberArray, ownerIndex) : timing.EarlierRun,
                windowPathMemberId: launch.ReaimSchedule?.Paths != null ? committed[launch.TransferMemberIndex].RecordingId : null,
                leavesOutBases: (departureExtraction.BasesLeftOut > 0 && departureExtraction.Constraints.Count > 0)
                    || stationLock.BasesLeftOut > 0,
                parted: parted,
                lapsLeftOutSeconds: timing.LapsLeftOutSeconds,
                limits: request.Limits);
            // Where copies of the flight overlap no scene asks for the real station: it would stand there twice.
            if ((unit.HasStationTails || aStationWasMoved) && GhostPlaybackLogic.UnitMemberOverlaps(unit))
                unit = unit.WithMemberWindows(DrawnWindows(stationsRecordedAgain: false));

            LogMissionUnitSummary(
                mission, tree, memberArray, skippedNotCommitted, spanStartUT, spanEndUT, span,
                GhostPlaybackLogic.PlayedSpanSeconds(unit), launch.CadenceSeconds, launch.OverlapCadenceSeconds, ownerIndex, launch.RelaunchSchedule, launch.PhaseAnchorUT,
                launch.PhaseLocked, launch.ScheduleRejectedForOverlap, baseAnchorUT, request.Periods, cadence, bodyInfo,
                foreignMembers, renderSpanEndUT, fallMembers);

            LogStationMeeting(
                mission, tree, memberWindowByIndex, committed, bodyInfo, stationConstraintState,
                emittedStationPid, launch.PhaseLocked, launch.PhaseAnchorUT, spanStartUT, launch.RelaunchSchedule,
                stationLock, readTrip, trip);

            return true;
        }

        // The flight docks again with a station it left for another body, and nothing times that: it would fly as recorded, or
        // wait until each of its places is back where it was, most of them missed or its launches years apart. With both docks
        // as one stop (UnitTiming.WithDocksBackAsOneStop) it launches as it did in 1.0.6.
        private static bool TimesNoDockBack(MissionTrip read, LaunchPlan launch)
            => read != null && read.Stops.Exists(s => s.ComesBack) && (launch.Method == null || launch.Method == WholePeriods);

        // Which way the launches are timed: LaunchMethods, one row per way.
        private static void ChooseLaunches(ref LaunchPlanRequest request, Mission mission, LaunchPlan asRecorded, out LaunchPlan launch)
        {
            launch = asRecorded;
            LaunchPlanRequest asExtracted = request;
            TimeToTheStationAtTheTarget(ref request);
            // Where one of two stations alone is met, the last one is: the wait docked at the first only takes a flight
            // that would meet neither.
            bool toBoth = ReadStationAtItsMoon(ref request) && MeetsBothStations(ref request, asRecorded, out launch);
            bool toTheLast = !toBoth && DocksAtItsMoonToo(request)
                && MeetsThePlaceAtItsMoon(LaunchPlanner.Choose(LaunchMethods, asExtracted, asRecorded, false));
            if (!toBoth && request.MoonPastTheStation != null)
                StationLockMemo.Forget(MoonStationLock.MemoKey(mission.Id));
            if (!toBoth && !toTheLast)
                launch = LaunchPlanner.Choose(LaunchMethods, request, asRecorded, !SuppressLogging);
            if (!toBoth && (toTheLast || (request.GroundPastTheStation && !WaitsDockedForTheGround(ref request, launch))
                || (request.MoonPastTheStation != null && !WaitsDockedForItsMoon(ref request, launch))
                || (request.MoonBeforeTheStation != null && !MeetsBothInOneTurn(ref request, launch))))
            {
                request = asExtracted;
                launch = LaunchPlanner.Choose(LaunchMethods, request, asRecorded, !SuppressLogging);
            }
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
            ArrivalCutShift shift = ArrivalCutShiftOf(committed, memberIndices, plan.Value, cuts, hold, descentTrigger,
                bodyInfo, retimedForUT, out double removed, out string reason);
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
        /// plan-reaim-departure-restitch.md section 6) stamped on the plan of <paramref name="launch"/>, with one
        /// Info line per build naming the first failing reason. Pure apart from the log.
        /// </summary>
        private static ReaimMissionPlan StampDepartureTurn(in LaunchPlanRequest request, LaunchPlan launch)
        {
            Mission mission = request.Mission;
            bool launchHoldEngaged = launch.LaunchHold.Engaged;
            ReaimMissionPlan plan = DecideDepartureTurn(
                request, request.DepartureExtraction, launch.Reaim.Value, launch.TransferMemberIndex, launch.ReaimSchedule,
                out Parsek.Reaim.OrbitDepartureTurn.EligibilityInputs inputs, out string detail);
            plan.DepartureTurnNoRoomBeforeFirst = plan.DepartureTurnEligible && !TurnsInPlace(plan)
                && !Parsek.Reaim.OrbitDepartureTurn.FirstCopyHasRoom(launch.PhaseAnchorUT, request.SpanEndUT, inputs.LaunchDaySeconds);
            plan.DepartureTurnLaunchOffsetSeconds = launchHoldEngaged ? launch.PhaseAnchorUT - request.SpanStartUT : double.NaN;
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
            in LaunchPlanRequest request, in ConstraintExtraction extraction, ReaimMissionPlan plan, int transferMemberIndex,
            ReaimWindowPlanner.ReaimWindowSchedule? schedule,
            out Parsek.Reaim.OrbitDepartureTurn.EligibilityInputs inputs, out string detail)
        {
            Mission mission = request.Mission;
            MissionTrip trip = request.Trip, asRead = request.ReadTrip ?? request.Trip;
            IReadOnlyList<Recording> committed = request.Committed;
            List<int> memberIndices = request.MemberIndices;
            IBodyInfo bodyInfo = request.Bodies;
            double spanStartUT = request.SpanStartUT, spanEndUT = request.SpanEndUT;
            var members = new List<Recording>(memberIndices.Count);
            for (int m = 0; m < memberIndices.Count; m++)
                if (memberIndices[m] >= 0 && memberIndices[m] < committed.Count && committed[memberIndices[m]] != null)
                    members.Add(committed[memberIndices[m]]);
            List<Recording> riders = CollectLoopRiders(request);
            bool falls = request.FallMembers > 0;
            for (int r = 0; r < riders.Count && !falls; r++)
                falls = GhostPlaybackLogic.HasPredictedDataPast(riders[r], spanEndUT + LoopTiming.BoundaryEpsilon);
            Parsek.Reaim.LaunchStation first = schedule?.MoonLaunch?.Climb?.First;
            Parsek.Reaim.LaunchStation start = schedule?.MoonLaunch?.Station ?? first;
            bool station = start == null && trip != null && trip.StartFocus.IsSet;
            for (int c = 0; extraction.Constraints != null && c < extraction.Constraints.Count && !station; c++)
                station = extraction.Constraints[c].Kind == ConstraintKind.VesselOrbital
                    && string.Equals(extraction.Constraints[c].BodyName, plan.LaunchBody, StringComparison.Ordinal)
                    && (start == null || !IsStartOrMember(extraction.Constraints[c].AnchorVesselPid))
                    && asRead?.PartsFromOwnShip(request.Tree, extraction.Constraints[c].AnchorVesselPid, plan.RecordedSoiExitUT) != true;
            // A mission that begins docked counts as its station's, and names the ship that left as the vessel it meets.
            bool IsStartOrMember(uint pid) => pid == start.Pid || pid == first?.Pid || members.Exists(r => r.VesselPersistentId == pid);
            HashSet<string> coupled = SurfaceCoupledBodiesOf(members, riders, memberIndices, committed);
            List<string> baseMeetings = extraction.BaseMeetings;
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
                FlightRows = plan.FlightRows,
                FallsPastSpan = falls,
                LeavesAFallBehind = request.Settings.LeavesItsStagesFalling,
                TransferMember = transferMemberIndex >= 0 && transferMemberIndex < committed.Count
                    ? committed[transferMemberIndex] : null,
                Members = members,
                LoopRiders = riders,
                MemberIndices = memberIndices,
                BranchPoints = request.Tree.BranchPoints,
                HappensOnTheGround = bp => MissionPeriodicity.HappensOnTheGround(bp.Id, committed),
                IsBetweenOwnShips = bp => asRead?.IsBetweenOwnShips(bp) == true,
                MeetsABase = (r, sec) => baseMeetings?.Contains(MissionPeriodicity.AnchorKey(r, sec)) == true,
                ReferenceBodyOf = b => bodyInfo.ReferenceBodyName(b),
            };
            detail = null;
            plan.DepartureTurnDecline = request.Settings.FollowsEarlierRules
                ? DeclineEarlierRun : Parsek.Reaim.OrbitDepartureTurn.DecideEligibility(inputs, out detail);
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
                StampMoonTurn(request, inputs, schedule.Value, coupled, ref plan);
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
        /// where it stands needs no hold, but one whose clock holds anyway waits before the exit like any
        /// other: at the exit the Sun leg is drawn. Pure.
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
            IDockedWait docked = landing && plan.WaitsDockedAtItsStation ? plan.MoonAim as IDockedWait : null;
            return new GhostPlaybackLogic.ArrivalTurnSource(memberId, segments, key,
                landing ? LandingTurnAnswer(plan.LandingHold, Decision) : null,
                targetBody: landing ? plan.TargetBody : null,
                turnedRiderIds: landing ? plan.LandingTurnRiderIds : null,
                launchTurnDegreesForWindow: launch
                    ? window => Decision(window).DepartureTurnDeg : (Func<long, double>)null,
                unturnedLaunchIsAligned: unturnedLaunchIsAligned,
                arrivesLaterSecondsForWindow: landing
                    ? window => Decision(window).ArrivesLaterSeconds : (Func<long, double>)null,
                heldShipId: docked == null ? (plan.MoonAim as OrbitWaitArrivalAim)?.ShipRecordingId : null,
                secondWait: docked == null ? DockedWaitsAtTheMoons(landing ? plan.MoonAim as MoonsArrivalAim : null, plan, Decision)
                    : new GhostPlaybackLogic.SecondWaitAtTarget(
                    docked.LeaveUT, docked.ShipRecordingId, docked.StayOrbit, docked.ReadShare,
                    window => docked.WaitSeconds(
                        plan.LandingHold.ArrivalShiftSeconds(window), Decision(window).OrbitArrivalTurnDeg),
                    window => docked.MissesThePlace(
                        plan.LandingHold.ArrivalShiftSeconds(window), Decision(window).OrbitArrivalTurnDeg)));
        }

        // The waits of a flight that stays docked at each of its stations round several moons until the next one is in place.
        private static GhostPlaybackLogic.SecondWaitAtTarget DockedWaitsAtTheMoons(
            MoonsArrivalAim aim, ReaimMissionPlan plan, Func<long, Parsek.Reaim.ReaimPlaybackResolver.WindowDecision> decision)
        {
            GhostPlaybackLogic.SecondWaitAtTarget next = null;
            for (int i = (aim?.DockedStays?.Count ?? 0) - 1; i >= 0; i--)
            {
                int stop = i;
                MoonsArrivalAim.Stay stay = aim.DockedStays[i];
                next = new GhostPlaybackLogic.SecondWaitAtTarget(
                    stay.LeaveUT, stay.RecordingId, stay.StayOrbit, stay.ReadShare,
                    window => aim.DockedSeconds(stop, plan.LandingHold.ArrivalShiftSeconds(window), decision(window).OrbitArrivalTurnDeg), next: next);
            }
            return next;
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
        /// and null altogether on every other unit. A landing waits its turn out on the clock instead, but one
        /// on a moon of the target waits the moon's way round, which is no part of the target's day: the samples
        /// of a body only orbited take the turn there too (a body touched takes none, <see cref="LoopTurnBack"/>). So do
        /// those of a moon that a landing on the target passes.
        /// </summary>
        private static Func<long, LaunchSideTurn> ArrivalOrbitTurnOf(
            IReadOnlyList<Recording> committed, int transferMemberIndex,
            ReaimMissionPlan? reaimPlan, ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
            Dictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys, IBodyInfo bodyInfo)
        {
            if (!reaimPlan.HasValue
                || (!reaimPlan.Value.OrbitArrivalTurnEligible && !reaimPlan.Value.ArrivesOffTheGround
                    && reaimPlan.Value.PassedMoons == null))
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
                TurnedBodies turned = Parsek.Reaim.ReaimPlaybackResolver.LandingTurnSectionsBodies(
                    plan, window, decision.OrbitArrivalTurnDeg, decision.CaptureShiftSeconds);
                if (turned.IsNone)
                    return plan.LandsFromUT.HasValue
                        ? LaunchSideTurn.AtStation(0.0, plan.RecordedArrivalUT, plan.TargetBody, day, null).StandingFrom(plan.LandsFromUT.Value) : null;
                if (plan.LandsFromUT.HasValue)
                    return LaunchSideTurn.AtStation(
                        decision.OrbitArrivalTurnDeg, plan.RecordedArrivalUT, turned.Planet, day, turned.Axis).StandingFrom(plan.LandsFromUT.Value);
                double further = plan.WayOnExtraDegreesAt(window, decision.OrbitArrivalTurnDeg, out double fromUT);
                if (plan.ArrivalStationPid != 0 && turned.Moon == null)
                    return LaunchSideTurn.AtStation(
                        decision.OrbitArrivalTurnDeg, plan.RecordedArrivalUT, turned.Planet, day, turned.Axis).WithWayOn(fromUT, further);
                return LaunchSideTurn.AtArrival(
                    decision.OrbitArrivalTurnDeg, plan.RecordedArrivalUT, turned, bodyInfo.RotationPeriod).WithWayOn(fromUT, further)
                    .WithWaysOn(plan.WaysOnAt(window, decision.OrbitArrivalTurnDeg));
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
                $"{(TripTiming.KnowsItsStations(mission) ? "Route" : "Loop")} destination lock: mission='{mission.Name}' tree={tree?.Id ?? "?"} focus {focus.Describe()}" +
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
            double playedSpan,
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
                    $"overlaps={(effectiveOverlapCadence < playedSpan ? "yes" : "no")} owner={ownerIndex} " +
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
        /// cap intact. A multiple that falls short by a rounding error is taken, but the cadence itself is
        /// returned then: a flight of that length would overlap itself. A degenerate P (&lt;= 0 / NaN) leaves
        /// the cadence unchanged. Pure.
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
            return Math.Max(k * p, cadence);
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
            ICollection<string> hiddenRecordingIds = null,
            bool leavesOutBases = true,
            OwnShips ownShips = null)
        {
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows = null;
            if (committed != null && bodyInfo != null)
                memberWindows = MissionMemberWindows.ComputeTimingMemberWindows(
                    MissionMemberWindows.ComputeTrimmedMemberWindows(
                        view, compRoots, committed, excludedIntervalKeys,
                        MissionCountingFlight.BuildIndexById(committed, supersedes),
                        out _, out _, spanStartFloorUT, hiddenRecordingIds),
                    committed);
            return MissionPeriodicity.ExtractConstraints(
                view, memberWindows, committed, bodyInfo, rendezvousFocus, leavesOutBases, ownShips);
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
                    string flownTreeId = MissionFlight.FlownTreeId(m, trees);
                    sb.Append(flownTreeId ?? "<notree>").Append('|');
                    sb.Append(m.LoopIntervalSeconds.ToString("R", ic)).Append('|');
                    sb.Append(m.LoopTimeUnit.ToString()).Append('|');
                    // Phase anchor: re-enabling the loop re-anchors the span clock, so a changed
                    // anchor must force a rebuild even when nothing else about the mission moved.
                    sb.Append(m.LoopAnchorUT.ToString("R", ic)).Append('|');
                    AppendTimingStart(sb, m);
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
                    RecordingTree loopTree = FindTree(trees, flownTreeId);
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
                                if (other == null || JoinedTreeId.HasPart(flownTreeId, other.Id))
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
                        AppendStationAnchorDigest(
                            sb, loopTree, committed, bodyInfo, ic, LaunchSettings.For(m).ReadsStationsAsFlown ? m.Id : null);
                        // Looped station dock step 3: the live station's class and bias (on
                        // rails) from what the last build of this mission read, so a station that
                        // moves, vanishes or shifts phase rebuilds the locked schedule.
                        var stationSource = bodyInfo as IStationGeometrySource;
                        if (stationSource != null)
                        {
                            if (LaunchSettings.For(m).ReadsStationsAsFlown)
                                // Whether each station a loop met is still where it was recorded.
                                StationLockMemo.AppendFlown(sb.Append("SL:"), m.Id, stationSource);
                            else
                            {
                                // The destination, and the start station: a class change rebuilds the
                                // unit, and the build reads that station again (StationOriginLock). "-"
                                // while the last build found none. The station a route goes up to first has one
                                // only while it has such a station. The next station's token names its
                                // dock too (AppendRouteNextStation).
                                sb.Append("SL:").Append(StationLockMemo.SignatureToken(m.Id, stationSource))
                                    .Append("@SO:").Append(StationLockMemo.SignatureToken(
                                        StationOriginLock.MemoKey(m.Id), stationSource))
                                    .Append(StationLockMemo.OwnSignatureToken("@SF:", StationLockMemo.FirstKey(m.Id), stationSource))
                                    .Append(StationLockMemo.OwnSignatureToken("@SR:", StationLockMemo.ReturnKey(m.Id), stationSource));
                                StationLockMemo.AppendDocks(sb, m.Id, stationSource);
                                // A later one round another moon, which the mission does not name.
                                if (double.IsNaN(m.RouteNextDockUT))
                                    sb.Append("@SN:").Append(StationLockMemo.SignatureToken(
                                        StationNextLock.MemoKey(m.Id), stationSource));
                            }
                            // The station docked with round a moon of the target (MoonStationLock).
                            sb.Append("@SM:").Append(StationLockMemo.SignatureToken(
                                MoonStationLock.MemoKey(m.Id), stationSource));
                            sb.Append('@');
                            // A route's launch chain base (lock plan 4.6 item 5), with or without a
                            // station: the unit rebuilds when the base is set, cleared or deferred, and
                            // every 4096 cycles, re-based near now.
                            if (m.RouteCarriesLaunchChain)
                                sb.Append("LB:").Append(LadderBaseSignatureToken(m)).Append('@');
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
            CultureInfo ic,
            string flownMissionId = null)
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
                // What the real station of a loop does once it left its recorded orbit is nobody's business.
                if (flownMissionId != null
                    && StationLockMemo.IsReadAsRecorded(flownMissionId, pid, anchorGuids[pid], bodyInfo as IStationGeometrySource))
                {
                    sb.Append(pid.ToString(ic)).Append("=R;");
                    continue;
                }
                bool found = bodyInfo.TryGetVesselOrbit(
                    pid, anchorGuids[pid], out double period, out string body);
                sb.Append(pid.ToString(ic)).Append('=')
                  .Append(found ? "1" : "0").Append(',')
                  .Append(found ? PeriodStep(period).ToString("F0", ic) : "-").Append(',')
                  .Append(found ? (body ?? "-") : "-").Append(';');
            }
            sb.Append('@');
        }

        /// <summary>A lap in steps an orbit that trembles rarely crosses: whole seconds, for the laps of months round the Sun a
        /// hundred-thousandth. A smaller push there is found when the station is next on rails (<c>Steady</c>), at the next
        /// build. Pure.</summary>
        internal static double PeriodStep(double period)
            => System.Math.Floor(period / System.Math.Max(1.0, 1e-5 * System.Math.Pow(10.0, System.Math.Floor(System.Math.Log10(System.Math.Max(period, 1.0))))));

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
        // The windows a run of launches is checked over lie launchSpacingSeconds apart: a flight too long for
        // one synodic period launches every few of them, and what drifts between two moons drifts that long.
        internal static ArrivalHoldPlanner.ArrivalHoldResult ComputeArrivalHoldKeepingMoonLoiterWhole(
            string missionName, ConstraintExtraction extraction, ReaimMissionPlan plan,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> loiterCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> launchSideCuts,
            TransitedBodyRotationMode mode, double phaseAnchorUT, double spanStartUT,
            IBodyInfo bodyInfo, double launchSpacingSeconds, double effectiveCadence, double span,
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
                    windowSpacingSeconds: launchSpacingSeconds,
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
        /// hold is left alone (the trigger does not align those), but not a station hold that leaves the
        /// landing after the dock out: the trigger times that landing without counting the hold, which
        /// would push the dock towards it or past it. Pure.
        /// </summary>
        internal static bool ParkingTriggerDisplacesArrivalHold(
            in ArrivalHoldPlanner.ArrivalHoldResult hold, double captureShiftSeconds, double seamUT)
        {
            if (hold.Applied && hold.IsStationOnlyFallback)
                return true;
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
            /// <summary>A dock to a destination station and a landing on the target: the joint
            /// hold, which suits both.</summary>
            StationDockThenLanding,
        }

        /// <summary>
        /// Which arrival the A2 retry applies to (review F3: the
        /// 2+ moon configuration hold and an Unsupported set keep today's answer). A landing, a
        /// station dock and a dock with a landing after it alike, on the direct path (where PR A's fence reads the final hold and leaves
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
            if (parkingTriggerTimesArrival || !destSet.Supported)
                return WholeLoiterHoldShape.None;
            if (destSet.IsJointLandingStation)
                return WholeLoiterHoldShape.StationDockThenLanding;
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
            out IReadOnlyList<GhostPlaybackLogic.LoopCut> cutsUsed, bool roomToWaitAtTarget = true,
            double launchSpacingSeconds = double.NaN)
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
            // Only the joint hold reads the spacing and the room; it takes no more laps than fit in it.
            double launchBorrow = double.IsNaN(launchHoldPeriodSeconds) || double.IsInfinity(launchHoldPeriodSeconds)
                ? 0.0 : Math.Abs(launchHoldPeriodSeconds);
            ArrivalHoldPlanner.ArrivalHoldResult retry = ArrivalHoldPlanner.ComputeArrivalHold(
                extraction.Constraints, plan.TargetBody, plan.RecordedArrivalUT,
                mode, phaseAnchorUT, spanStartUT, wholeCuts, bodyInfo,
                windowSpacingSeconds: launchSpacingSeconds, launchBodyName: plan.LaunchBody,
                loopSlackSeconds: effectiveCadence - compressedWhole - launchBorrow);
            var ic = CultureInfo.InvariantCulture;
            string shapeName = shape == WholeLoiterHoldShape.Landing ? "landing"
                : shape == WholeLoiterHoldShape.StationDock ? "dock" : "dock-then-landing";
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
            TransitedBodyRotationMode mode, IBodyInfo bodyInfo, bool turnsPastMoons, in LaunchPlanRequest request, double surfaceUT = double.NaN)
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
            string passedMoon = turnsPastMoons
                ? MoonPassedBeforeTheLaps(destSet, plan, loiterRuns, recordedDestSurfaceUT, spanStartUT) : null;
            DestinationLoiterTrim.LevelOrbit? level = !request.LandsWithinALap ? null
                : LevelOrbitLaps.Read(loiterRuns, plan.TargetBody, plan.RecordedArrivalUT, recordedDestSurfaceUT, request.Committed,
                    request.MemberWindowByIndex, bodyInfo, passedMoon != null
                        && !CutsAfter(launchSideCuts, plan.RecordedArrivalUT), request.Limits);
            return DestinationLoiterTrim.SolveTrimAndHold(
                loiterRuns, launchSideCuts, destSet, destRotation, extraction.LaunchBodyName,
                plan.TargetBody, plan.RecordedArrivalUT, recordedDestSurfaceUT,
                bodyInfo.RotationPeriod(plan.TargetBody), phaseAnchorUT, spanStartUT, spanSeconds,
                mode, DestinationLoiterTrim.DefaultMaxKeepRevs, bodyInfo, passedMoon, level);
        }

        private static bool CutsAfter(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, double ut)
        {
            for (int c = 0; cuts != null && c < cuts.Count; c++)
                if (cuts[c].EndUT > ut)
                    return true;
            return false;
        }

        // The one moon of the target a flight passes after its arrival and before the parking orbit whose laps are left out;
        // null when there is none.
        private static string MoonPassedBeforeTheLaps(
            in DestinationConstraintExtractor.DestinationConstraintSet destSet, in ReaimMissionPlan plan,
            IReadOnlyList<ReaimLoiterCompressor.LoiterRun> loiterRuns, double surfaceUT, double spanStartUT)
        {
            if (destSet.ConstrainedMoonCount != 1 || !DestinationLoiterTrim.TrySelectDestinationRun(
                    loiterRuns, plan.TargetBody, plan.RecordedArrivalUT, surfaceUT, out ReaimLoiterCompressor.LoiterRun run))
                return null;
            foreach (PhaseConstraint c in destSet.Constraints)
                if (c.Kind == ConstraintKind.Orbital && c.BodyName != plan.TargetBody
                    && spanStartUT + c.PhaseOffsetSeconds < run.StartUT)
                    return c.BodyName;
            return null;
        }

        // The recorded start of the first part over the target's ground; NaN when it has none.
        private static double FirstGroundUT(ConstraintExtraction extraction, string targetBody, double spanStartUT)
            => TryFindTargetRotationConstraint(extraction.Constraints, targetBody, out PhaseConstraint rotation)
                ? spanStartUT + rotation.PhaseOffsetSeconds : double.NaN;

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
                    return MissionFlight.RowOf(m).Name ?? m.Name;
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
        /// replaced attempt are no riders. With <paramref name="memberWindows"/>, the drawn windows of the members, one
        /// that no launch draws is none either (<see cref="IsNeverDrawn"/>): a stage let go on the climb of a flight whose
        /// route begins at a station months later would hold that route to the climb's planet. Pure.
        /// </summary>
        internal static List<Recording> CollectLoopRiders(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows = null)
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
                    && JoinedTreeId.HasPart(tree.Id, cr.TreeId)
                    && cr.RecordingId != null && tree.Recordings.ContainsKey(cr.RecordingId);
                if ((linked || treeDebris) && (memberWindows == null || !IsNeverDrawn(cr, linked, memberWindows)))
                    riders.Add(cr);
            }
            return riders;
        }

        /// <summary>The riders a launch of <paramref name="request"/> draws; for the launches of 1.0.6 every one of the
        /// flight (<see cref="LaunchSettings.LeavesOutStagesNotDrawn"/>). Pure.</summary>
        private static List<Recording> CollectLoopRiders(in LaunchPlanRequest request)
            => CollectLoopRiders(
                request.Committed, request.MemberIndices, request.Tree,
                request.Settings.LeavesOutStagesNotDrawn ? request.MemberWindowByIndex : null);

        // The engine's rule (GhostPlaybackEngine.IsRiderOutsideShownParent): debris is drawn with the recording it is
        // linked to, when it came off inside the part of that one the mission shows. One that is not linked yet may
        // belong to any member that is drawn when it comes off. Where it ends says nothing: a stage let go near the end
        // falls on past it.
        private static bool IsNeverDrawn(
            Recording debris, bool linked, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows)
        {
            // The row of a further ship loses its link where that ship has no row of the recording it came off: the recorded one says it.
            if (debris.LoopSyncParentIdx >= 0 || debris.ShipRowOf?.LoopSyncParentIdx >= 0)
                return !linked || !memberWindows.TryGetValue(debris.LoopSyncParentIdx, out GhostPlaybackLogic.LoopUnit.MemberWindow parent)
                    || !ComesOffIn(parent);
            foreach (GhostPlaybackLogic.LoopUnit.MemberWindow window in memberWindows.Values)
                if (ComesOffIn(window))
                    return false;
            return true;

            bool ComesOffIn(in GhostPlaybackLogic.LoopUnit.MemberWindow w)
                => debris.StartUT >= w.StartUT - LoopTiming.BoundaryEpsilon && debris.StartUT <= w.EndUT + LoopTiming.BoundaryEpsilon;
        }

        private static RecordingTree FindTree(IReadOnlyList<RecordingTree> trees, string treeId)
        {
            return JoinedFlight.Find(trees, treeId);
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
            string missionName,
            Func<List<OrbitSegment>, List<ReaimLoiterCompressor.LoiterRun>> lapsThatMayChange = null)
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

            List<ReaimLoiterCompressor.LoiterRun> runs = lapsThatMayChange != null
                ? lapsThatMayChange(segs)
                : ReaimLoiterCompressor.DetectRuns(segs, bodyInfo.GravParameter);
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
                BodyName = phasing.BodyName,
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
            segs.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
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
