using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Canonical ConfigNode codec for <see cref="Route"/> (design §4.8).
    ///
    /// Save shape: a single <c>ROUTE</c> node carrying scalar fields,
    /// <c>RECORDING_IDS</c>, <c>SOURCE_REFS</c>, <c>ORIGIN</c>, one or more
    /// <c>STOP</c> children, plus optional <c>COST_MANIFEST</c> and
    /// <c>INVENTORY_COST_MANIFEST</c>. Optional UT fields are omitted when
    /// null so saves stay lean.
    ///
    /// Backing-mission definition (Phase 1): <c>backingMissionTreeId</c>,
    /// <c>dockMemberRecordingId</c>, <c>recordedDockUT</c>, a sparse
    /// <c>recordedOriginUndockUT</c> (M-MIS-5 P2b mid-tree docked-origin span
    /// start, omitted when -1), the sparse loop start <c>startKind</c> /
    /// <c>startWindowId</c> and the loop end <c>endWindowId</c> (omitted on an
    /// untrimmed route), <c>loopAnchorUT</c>,
    /// a sparse <c>lastObservedLoopCycleIndex</c> (omitted when -1), and an
    /// <c>EXCLUDED_INTERVALS</c> child node carrying repeated
    /// <c>excludedInterval</c> values (no node written for an empty set). A
    /// missing backing-mission definition does NOT reject the route — only the
    /// existing zero-STOP / malformed-SOURCE rejects stand. Pre-1.0: graceful
    /// default, no migration.
    ///
    /// Station ladder launches: a sparse <c>LADDER_WAIT</c> child per wait after the first dock
    /// that the base (<c>of = base</c>) or the announced launch (<c>of = next</c>) changes:
    /// <c>kind</c>, <c>at</c> (the recorded start of its stretch), <c>steps</c> and <c>step</c>.
    ///
    /// Adopted endpoint parts (owner ruling 2026-10-07): a sparse
    /// <c>ADOPTED_ENDPOINT_PARTS</c> node of <c>ENDPOINT_PARTS</c> children, each carrying the
    /// endpoint binding it was captured against (<c>rootPartUId</c> /
    /// <c>vesselPersistentId</c> / <c>launchGuid</c>, each omitted at its unknown default), a
    /// sparse <c>adoptedUT</c> and repeated sorted <c>uid</c> part flightIDs. Omitted when no
    /// entry has a part, so a route never updated is byte-identical; an entry without a
    /// readable part is dropped on load.
    ///
    /// Load rejects the whole route on (a) zero <c>STOP</c> children or
    /// (b) a malformed <c>SOURCE</c> entry — returning <c>null</c> with a
    /// warn log so partially-loaded routes never look valid downstream.
    /// Unknown status strings map to <see cref="RouteStatus.Active"/> with
    /// a warn log so future enum additions stay forward-compatible.
    /// </summary>
    internal static partial class RouteCodec
    {
        private const string Tag = "Route";

        // Node names — kept here so codec rename refactors touch one place.
        internal const string RecordingIdsNode = "RECORDING_IDS";
        internal const string SourceRefsNode = "SOURCE_REFS";
        internal const string SourceChildNode = "SOURCE";
        internal const string OriginNode = "ORIGIN";
        internal const string StopNode = "STOP";
        internal const string EndpointNode = "ENDPOINT";
        internal const string DeliveryManifestNode = "DELIVERY_MANIFEST";
        internal const string InventoryDeliveryManifestNode = "INVENTORY_DELIVERY_MANIFEST";
        // M3 pickup direction (plan D8/D9): sparse per-stop nodes mirroring the
        // delivery-manifest nodes. Omitted when empty (SerializeFlatResourceManifest
        // / SerializeInventoryItems already skip empty), so pre-M3 / delivery-only
        // routes write nothing new and round-trip byte-identically.
        internal const string PickupManifestNode = "PICKUP_MANIFEST";
        internal const string InventoryPickupManifestNode = "INVENTORY_PICKUP_MANIFEST";
        internal const string CostManifestNode = "COST_MANIFEST";
        internal const string InventoryCostManifestNode = "INVENTORY_COST_MANIFEST";
        // One per plausibility-capped resource (HARVEST-ROUTE-PLAUSIBILITY-CAP); omitted when none.
        internal const string HarvestCapNode = "HARVEST_CAP";
        internal const string InventoryItemNode = "ITEM";
        internal const string StoredPartNode = "STOREDPART";
        internal const string StoredResourcesNode = "STORED_RESOURCES";
        internal const string ResourceChildNode = "RESOURCE";
        internal const string HeldLaunchNode = "HELD_LAUNCH";
        internal const string LaunchAtHomeKey = "launchAtHome";
        internal const string OpenRunNode = "OPEN_RUN";
        internal const string LadderWaitNode = "LADDER_WAIT";
        internal const string LadderCircleNode = "CIRCLE";
        private const string LadderWaitOfBase = "base";
        private const string LadderWaitOfNext = "next";
        internal const string ExcludedIntervalsNode = "EXCLUDED_INTERVALS";
        internal const string ExcludedIntervalValue = "excludedInterval";
        internal const string AdoptedEndpointPartsNode = "ADOPTED_ENDPOINT_PARTS";
        internal const string AdoptedEndpointPartsEntryNode = "ENDPOINT_PARTS";
        internal const string AdoptedPartFlightIdValue = "uid";

        // -----------------------------------------------------------------
        // Serialize
        // -----------------------------------------------------------------

        internal static void SerializeInto(Route route, ConfigNode node)
        {
            if (route == null || node == null)
                return;

            var ic = CultureInfo.InvariantCulture;

            // --- Identity ---
            if (!string.IsNullOrEmpty(route.Id))
                node.AddValue("id", route.Id);
            if (!string.IsNullOrEmpty(route.Name))
                node.AddValue("name", route.Name);

            // --- Endpoints + flags ---
            node.AddValue("isKscOrigin", route.IsKscOrigin.ToString());
            // Sparse: only an origin site off the home world is named.
            if (!string.IsNullOrEmpty(route.OriginSiteName))
                node.AddValue("originSiteName", route.OriginSiteName);
            // Sparse harvest-origin flag (M2, plan D7): false (the default,
            // every pre-M2 route) writes nothing - mirrors the lastHoldKind /
            // dispatchPriority sparse convention.
            if (route.IsHarvestOrigin)
                node.AddValue("isHarvestOrigin", route.IsHarvestOrigin.ToString());
            // Sparse plausibility caps: absent when nothing was capped.
            if (route.HarvestCaps != null)
            {
                for (int i = 0; i < route.HarvestCaps.Count; i++)
                {
                    HarvestCapEntry cap = route.HarvestCaps[i];
                    if (string.IsNullOrEmpty(cap.Resource))
                        continue;
                    ConfigNode capNode = node.AddNode(HarvestCapNode);
                    capNode.AddValue("resource", cap.Resource);
                    capNode.AddValue("recorded", cap.Recorded.ToString("R", ic));
                    capNode.AddValue("cap", cap.Cap.ToString("R", ic));
                }
            }

            // --- Scheduling scalars ---
            node.AddValue("transitDuration", route.TransitDuration.ToString("R", ic));
            // Sparse: absent = the loop plays the recorded run (every route before the docked
            // time was left out, and every route it cannot be left out of).
            if (route.HasCutRun)
                node.AddValue("runLength", route.RunLengthSeconds.ToString("R", ic));
            // Always the recorded run's interval: a build that does not know runLength plays the
            // recorded run, and a shorter interval would make its ghosts overlap. The cut run's
            // interval is the same multiple of runLength, derived on load.
            node.AddValue("dispatchInterval", (route.HasCutRun
                ? RouteCadence.DeriveDispatchInterval(
                    RouteIntervalSwitch.RunsOf(route.DispatchInterval, route.RunSeconds, route.CadenceMultiplier),
                    route.TransitDuration)
                : route.DispatchInterval).ToString("R", ic));
            // Sparse cadence multiplier: 1 (the floor / default) writes nothing.
            if (route.CadenceMultiplier != 1)
                node.AddValue("cadenceMultiplier",
                    Route.ClampCadenceMultiplier(route.CadenceMultiplier).ToString(ic));
            node.AddValue("dispatchWindowEpochUT", route.DispatchWindowEpochUT.ToString("R", ic));
            node.AddValue("dispatchWindowPeriod", route.DispatchWindowPeriod.ToString("R", ic));
            node.AddValue("nextDispatchUT", route.NextDispatchUT.ToString("R", ic));

            // Optional UT scalars: write ONLY when non-null.
            if (route.CurrentCycleStartUT.HasValue)
                node.AddValue("currentCycleStartUT",
                    route.CurrentCycleStartUT.Value.ToString("R", ic));
            if (route.NextEligibilityCheckUT.HasValue)
                node.AddValue("nextEligibilityCheckUT",
                    route.NextEligibilityCheckUT.Value.ToString("R", ic));
            if (route.PendingDeliveryUT.HasValue)
                node.AddValue("pendingDeliveryUT",
                    route.PendingDeliveryUT.Value.ToString("R", ic));

            node.AddValue("currentSegmentIndex", route.CurrentSegmentIndex.ToString(ic));
            node.AddValue("pendingStopIndex", route.PendingStopIndex.ToString(ic));

            if (!string.IsNullOrEmpty(route.LinkedRouteId))
                node.AddValue("linkedRouteId", route.LinkedRouteId);
            // Sparse round-trip linking alternation cursor (M4c Phase C1): 0 (the
            // default for every unlinked / pre-M4c route) writes NOTHING, so the
            // route round-trips byte-identically. Only a linked route that has
            // consumed a partner cycle lands a value (mirrors the dispatchPriority /
            // lastObservedLoopCycleIndex sparse convention).
            if (route.LastConsumedPartnerCycle != 0)
                node.AddValue("lastConsumedPartnerCycle", route.LastConsumedPartnerCycle.ToString(ic));

            // --- Status ---
            node.AddValue("status", route.Status.ToString());
            // Sparse pre-missing baseline (LST-2): the status to restore when a
            // MissingSourceRecording route's sources flicker back into ERS. Default
            // Active (the sentinel) writes nothing; only a deliberately Paused (or
            // other non-Active) baseline lands on the wire.
            if (route.PreMissingStatus != RouteStatus.Active)
                node.AddValue("preMissingStatus", route.PreMissingStatus.ToString());
            node.AddValue("pauseAfterCurrentCycle", route.PauseAfterCurrentCycle.ToString());
            // Sparse Send Once provenance (route-timeline events): false (the
            // default) writes nothing so pre-field routes round-trip byte-identically.
            if (route.SendOnceArmed)
                node.AddValue("sendOnceArmed", route.SendOnceArmed.ToString());
            // Sparse creation stamp (route-timeline events): -1 = unknown, omit.
            if (route.CreatedUT >= 0.0)
                node.AddValue("createdUT", route.CreatedUT.ToString("R", ic));
            // Sparse: only a route a Re-Fly put to sleep while it was running.
            if (route.RunsWhenBack)
                node.AddValue("runsWhenBack", route.RunsWhenBack.ToString());
            node.AddValue("completedCycles", route.CompletedCycles.ToString(ic));
            node.AddValue("skippedCycles", route.SkippedCycles.ToString(ic));
            // Sparse dispatch priority (M1): 0 (the floor / default) writes nothing.
            if (route.DispatchPriority != 0)
                node.AddValue("dispatchPriority",
                    Route.ClampPriority(route.DispatchPriority).ToString(ic));

            // Sparse last-hold reason (M6 hold reasons): None / null / 0 / -1
            // are the "no hold recorded" defaults, so each field is omitted at
            // its default and a never-held route writes nothing. The kind is
            // enum-by-name (unknown strings load back as None via
            // ParseHoldKindOrNone, mirroring ParseStatusOrWarn).
            if (route.LastHoldKind != RouteDispatchEvaluator.EligibilityFailureKind.None)
                node.AddValue("lastHoldKind", route.LastHoldKind.ToString());
            if (!string.IsNullOrEmpty(route.LastHoldDetail))
                node.AddValue("lastHoldDetail", route.LastHoldDetail);
            if (route.LastHoldShortfall > 0.0)
                node.AddValue("lastHoldShortfall", route.LastHoldShortfall.ToString("R", ic));
            if (route.LastHoldUT >= 0.0)
                node.AddValue("lastHoldUT", route.LastHoldUT.ToString("R", ic));

            // Sparse last-partial-delivery report (destination-capacity gate
            // follow-up): null / -1 are the "no partial recorded" defaults,
            // mirroring the lastHold convention above; a route whose deliveries
            // were all full writes nothing.
            if (!string.IsNullOrEmpty(route.LastPartialDeliverySummary))
                node.AddValue("lastPartialDeliverySummary", route.LastPartialDeliverySummary);
            if (route.LastPartialDeliveryUT >= 0.0)
                node.AddValue("lastPartialDeliveryUT", route.LastPartialDeliveryUT.ToString("R", ic));
            if (!string.IsNullOrEmpty(route.LastPartialDeliveryCycleId))
                node.AddValue("lastPartialDeliveryCycleId", route.LastPartialDeliveryCycleId);

            // --- Backing-mission definition (Phase 1) ---
            if (!string.IsNullOrEmpty(route.BackingMissionTreeId))
                node.AddValue("backingMissionTreeId", route.BackingMissionTreeId);
            if (!string.IsNullOrEmpty(route.DockMemberRecordingId))
                node.AddValue("dockMemberRecordingId", route.DockMemberRecordingId);
            node.AddValue("recordedDockUT", route.RecordedDockUT.ToString("R", ic));
            // Sparse: -1 = a route made before the value was stored.
            if (route.LastUsedUndockUT != -1.0)
                node.AddValue("lastUsedUndockUT", route.LastUsedUndockUT.ToString("R", ic));
            // Sparse (M-MIS-5 P2b): -1 = launch-rooted route (no start trim), omit.
            if (route.RecordedOriginUndockUT != -1.0)
                node.AddValue("recordedOriginUndockUT",
                    route.RecordedOriginUndockUT.ToString("R", ic));
            // Sparse (plan-route-loop-start-choice.md 2.4): -1 = no span floor, omit.
            if (route.SpanStartFloorUT != -1.0)
                node.AddValue("spanStartFloorUT", route.SpanStartFloorUT.ToString("R", ic));
            // Sparse loop start (plan-route-loop-start-choice.md 2.6): omitted on a
            // Default route. The kind is written as its number so a value from a
            // newer build round-trips unchanged.
            if (route.StartKind != RouteStartKind.Default)
                node.AddValue("startKind", ((int)route.StartKind).ToString(ic));
            if (!string.IsNullOrEmpty(route.StartWindowId))
                node.AddValue("startWindowId", route.StartWindowId);
            if (!string.IsNullOrEmpty(route.EndWindowId))
                node.AddValue("endWindowId", route.EndWindowId);
            node.AddValue("loopAnchorUT", route.LoopAnchorUT.ToString("R", ic));
            // Sparse: -1 (no cycle observed) is the default, so omit it.
            if (route.LastObservedLoopCycleIndex != -1)
                node.AddValue("lastObservedLoopCycleIndex",
                    route.LastObservedLoopCycleIndex.ToString(ic));

            // (M5 D3/D6) Sparse windowed-basis state: the residual-modulo offset
            // anchor (-1 = unset) and the basis flip-detector marker (false =
            // never engaged). Both omitted at their defaults so every pre-M5 /
            // flat / zero-drift route node stays byte-identical (mirrors the
            // lastObservedLoopCycleIndex sparse convention above).
            if (route.WindowAnchorCycleIndex != -1)
                node.AddValue("windowAnchorCycleIndex",
                    route.WindowAnchorCycleIndex.ToString(ic));
            if (route.ReaimWindowBasisEngaged)
                node.AddValue("reaimWindowBasisEngaged", route.ReaimWindowBasisEngaged.ToString());
            // Sparse warp catch-up seed request (omitted when false; additive key, no
            // save format bump: a build without it ignores the key).
            if (route.CursorSeedPending)
                node.AddValue("cursorSeedPending", route.CursorSeedPending.ToString());
            if (route.CursorSeedPending && !double.IsNaN(route.CursorSeedFromUT))
                node.AddValue("cursorSeedFromUT", route.CursorSeedFromUT.ToString("R", ic));
            // Sparse launch check (additive key and node, no format bump).
            if (!double.IsNaN(route.LaunchesCheckedUT))
                node.AddValue("launchesCheckedUT", route.LaunchesCheckedUT.ToString("R", ic));
            for (int i = 0; route.LaunchesAtHome != null && i < route.LaunchesAtHome.Count; i++)
                node.AddValue(LaunchAtHomeKey, route.LaunchesAtHome[i].ToString("R", ic));
            for (int i = 0; route.HeldLaunches != null && i < route.HeldLaunches.Count; i++)
            {
                ConfigNode held = node.AddNode(HeldLaunchNode);
                held.AddValue("launchUT", route.HeldLaunches[i].LaunchUT.ToString("R", ic));
                if (route.HeldLaunches[i].WaitSeconds != 0.0)
                    held.AddValue("waitSeconds", route.HeldLaunches[i].WaitSeconds.ToString("R", ic));
                RouteDispatchEvaluator.EligibilityResult hold = route.HeldLaunches[i].Hold;
                held.AddValue("kind", hold.Kind.ToString());
                held.AddValue("reason", hold.Reason ?? string.Empty);
                if (hold.Shortfall > 0.0)
                    held.AddValue("shortfall", hold.Shortfall.ToString("R", ic));
                if (route.HeldLaunches[i].Counted)
                    held.AddValue("counted", true.ToString());
                if (route.HeldLaunches[i].Passed)
                    held.AddValue("passed", true.ToString());
                if (route.HeldLaunches[i].NotSent)
                    held.AddValue("notSent", true.ToString());
            }
            for (int i = 0; route.OpenRuns != null && i < route.OpenRuns.Count; i++)
            {
                ConfigNode run = node.AddNode(OpenRunNode);
                run.AddValue("cycle", route.OpenRuns[i].Cycle.ToString(ic));
                run.AddValue("id", route.OpenRuns[i].CycleId);
            }
            for (int i = 0; route.DroppedRunIds != null && i < route.DroppedRunIds.Count; i++)
                node.AddValue("droppedRun", route.DroppedRunIds[i]);
            // Sparse cursor clock (W1 landings PR M, todo ROUTES-FINISH-1-0-6 C3): written once a
            // loop tick has stamped the clock the cursors count (additive keys; a route that
            // never ticked, or whose cursors were reset, writes neither).
            if (route.HasBackingClock)
            {
                node.AddValue("backingCadenceSeconds", route.BackingCadenceSeconds.ToString("R", ic));
                node.AddValue("backingPhaseAnchorUT", route.BackingPhaseAnchorUT.ToString("R", ic));
            }
            if (!double.IsNaN(route.ShipsFromUT))
                node.AddValue("shipsFromUT", route.ShipsFromUT.ToString("R", ic));
            // Sparse (additive key): absent in a save of 1.0.6 or older.
            if (!double.IsNaN(route.LoopRules107FromUT))
                node.AddValue("loopRules107FromUT", route.LoopRules107FromUT.ToString("R", ic));
            // Sparse (additive key): absent on a route of 1.0.5 or one still finishing its run.
            if (route.RunsTodaysTiming)
                node.AddValue("runsTodaysTiming", route.RunsTodaysTiming.ToString());
            // Sparse place in a launch list (additive keys): a save without them keeps its cursors.
            if (route.HasCountedLaunch)
            {
                node.AddValue("countedUntilUT", route.CountedUntilUT.ToString("R", ic));
                if (route.CountedLaunch >= 0)
                {
                    node.AddValue("countedLaunch", route.CountedLaunch.ToString(ic));
                    node.AddValue("countedLaunchUT", route.CountedLaunchUT.ToString("R", ic));
                    node.AddValue("countedDock", route.CountedDock.ToString(ic));
                }
            }
            // Sparse station ladder base and announced launch (lock plan 4.6 item 4): written
            // once a loop tick ran a ladder unit (additive keys, no format bump; a save without
            // them takes the first-build rule).
            if (route.HasLadderBase)
            {
                node.AddValue("ladderBaseCycle", route.LadderBaseCycle.ToString(ic));
                node.AddValue("ladderBaseUT", route.LadderBaseUT.ToString("R", ic));
                node.AddValue("ladderBaseRung", route.LadderBaseRung.ToString(ic));
                if (route.LadderBaseLaps != 0)
                    node.AddValue("ladderBaseLaps", route.LadderBaseLaps.ToString(ic));
                if (route.LadderBaseCoastLapSeconds > 0.0)
                    node.AddValue("ladderBaseCoastLap", route.LadderBaseCoastLapSeconds.ToString("R", ic));
            }
            if (route.HasLadderNext)
            {
                node.AddValue("ladderNextCycle", route.LadderNextCycle.ToString(ic));
                node.AddValue("ladderNextUT", route.LadderNextUT.ToString("R", ic));
                node.AddValue("ladderNextRung", route.LadderNextRung.ToString(ic));
                if (route.LadderNextLaps != 0)
                    node.AddValue("ladderNextLaps", route.LadderNextLaps.ToString(ic));
                if (route.LadderNextCoastLapSeconds > 0.0)
                    node.AddValue("ladderNextCoastLap", route.LadderNextCoastLapSeconds.ToString("R", ic));
            }

            // LADDER_WAIT: one child node per changed wait after the first dock of those two
            // launches (none on a run as recorded; an older build ignores them).
            if (route.HasLadderBase)
                WriteLadderWaits(node, LadderWaitOfBase, route.LadderBaseWaits);
            if (route.HasLadderNext)
                WriteLadderWaits(node, LadderWaitOfNext, route.LadderNextWaits);
            // CIRCLE: one child node per circling of those two launches.
            if (route.HasLadderBase)
                WriteLadderCircling(node, LadderWaitOfBase, route.LadderBaseCircling);
            if (route.HasLadderNext)
                WriteLadderCircling(node, LadderWaitOfNext, route.LadderNextCircling);

            // EXCLUDED_INTERVALS: one child node carrying repeated excludedInterval
            // values. Empty set writes NO node (keeps the empty-definition save lean).
            if (route.ExcludedIntervalKeys != null && route.ExcludedIntervalKeys.Count > 0)
            {
                ConfigNode excludedNode = node.AddNode(ExcludedIntervalsNode);
                foreach (string key in route.ExcludedIntervalKeys)
                {
                    if (!string.IsNullOrEmpty(key))
                        excludedNode.AddValue(ExcludedIntervalValue, key);
                }
            }

            // --- RECORDING_IDS ---
            if (route.RecordingIds != null && route.RecordingIds.Count > 0)
            {
                ConfigNode ridsNode = node.AddNode(RecordingIdsNode);
                for (int i = 0; i < route.RecordingIds.Count; i++)
                {
                    string rid = route.RecordingIds[i];
                    if (!string.IsNullOrEmpty(rid))
                        ridsNode.AddValue("id", rid);
                }
            }

            // --- SOURCE_REFS ---
            if (route.SourceRefs != null && route.SourceRefs.Count > 0)
            {
                ConfigNode refsNode = node.AddNode(SourceRefsNode);
                for (int i = 0; i < route.SourceRefs.Count; i++)
                {
                    RouteSourceRef srcRef = route.SourceRefs[i];
                    if (srcRef == null)
                        continue;
                    SerializeSourceRef(refsNode.AddNode(SourceChildNode), srcRef, ic);
                }
            }

            // --- ORIGIN ---
            SerializeEndpoint(node.AddNode(OriginNode), route.Origin, ic);

            // --- STOPs ---
            if (route.Stops != null)
            {
                for (int i = 0; i < route.Stops.Count; i++)
                {
                    RouteStop stop = route.Stops[i];
                    if (stop == null)
                        continue;
                    SerializeStop(node.AddNode(StopNode), stop, ic);
                }
            }

            // --- COST_MANIFEST (whole-route) ---
            SerializeFlatResourceManifest(node, CostManifestNode, route.CostManifest, ic);

            // --- INVENTORY_COST_MANIFEST ---
            SerializeInventoryItems(node, InventoryCostManifestNode, route.InventoryCostManifest, ic);

            // --- ADOPTED_ENDPOINT_PARTS (owner ruling 2026-10-07) ---
            SerializeAdoptedEndpointParts(node, route.AdoptedEndpointParts, ic);
        }

        // -----------------------------------------------------------------
        // Deserialize
        // -----------------------------------------------------------------

        internal static Route DeserializeFrom(ConfigNode node)
        {
            if (node == null)
                return null;

            var ic = CultureInfo.InvariantCulture;
            var inv = NumberStyles.Float;

            var route = new Route();

            route.Id = node.GetValue("id");
            route.Name = node.GetValue("name");

            TryParseBool(node.GetValue("isKscOrigin"), out route.IsKscOrigin);
            route.OriginSiteName = node.GetValue("originSiteName");
            // Sparse harvest-origin flag (M2): absent reads back false.
            TryParseBool(node.GetValue("isHarvestOrigin"), out route.IsHarvestOrigin);
            ConfigNode[] capNodes = node.GetNodes(HarvestCapNode);
            if (capNodes != null && capNodes.Length > 0)
            {
                route.HarvestCaps = new List<HarvestCapEntry>(capNodes.Length);
                for (int i = 0; i < capNodes.Length; i++)
                {
                    string resource = capNodes[i].GetValue("resource");
                    if (string.IsNullOrEmpty(resource))
                        continue;
                    TryParseDouble(capNodes[i].GetValue("recorded"), inv, ic, out double recorded);
                    TryParseDouble(capNodes[i].GetValue("cap"), inv, ic, out double capAmount);
                    route.HarvestCaps.Add(new HarvestCapEntry
                    {
                        Resource = resource,
                        Recorded = recorded,
                        Cap = capAmount
                    });
                }
            }
            TryParseDouble(node.GetValue("transitDuration"), inv, ic, out route.TransitDuration);
            TryParseDoubleWithDefault(node.GetValue("runLength"), inv, ic, double.NaN, out route.RunLengthSeconds);
            // A run length that is not a positive number shorter than the recorded run is no cut
            // run: the recorded run plays and the switch derives the length again.
            bool unusableRunLength = route.HasCutRun
                && !(route.RunLengthSeconds > 0.0 && route.RunLengthSeconds < route.TransitDuration);
            if (unusableRunLength)
            {
                ParsekLog.Warn("Route", $"Route {route.Id ?? "<none>"} runLength={route.RunLengthSeconds.ToString("R", ic)} " +
                    $"is not shorter than its recorded run {route.TransitDuration.ToString("R", ic)}: recorded run kept");
                route.RunLengthSeconds = double.NaN;
            }
            TryParseDouble(node.GetValue("dispatchInterval"), inv, ic, out route.DispatchInterval);
            // Sparse cadence multiplier: absent -> the floor (1). Clamp on read so a
            // hand-edited 0 / negative save never lands a sub-floor cadence.
            TryParseInt(node.GetValue("cadenceMultiplier"), ic, 1, out int cadenceN);
            route.CadenceMultiplier = Route.ClampCadenceMultiplier(cadenceN);
            // Written as whole recorded runs; one still waiting for the run under way has another number of
            // them than the N beside it (RouteIntervalSwitch).
            if (unusableRunLength || route.HasCutRun)
                route.DispatchInterval = RouteCadence.DeriveDispatchInterval(
                    RouteIntervalSwitch.RunsOf(route.DispatchInterval, route.TransitDuration, route.CadenceMultiplier),
                    route.RunSeconds);
            TryParseDouble(node.GetValue("dispatchWindowEpochUT"), inv, ic, out route.DispatchWindowEpochUT);
            TryParseDouble(node.GetValue("dispatchWindowPeriod"), inv, ic, out route.DispatchWindowPeriod);
            TryParseDouble(node.GetValue("nextDispatchUT"), inv, ic, out route.NextDispatchUT);

            route.CurrentCycleStartUT = TryParseOptionalDouble(node.GetValue("currentCycleStartUT"), inv, ic);
            route.NextEligibilityCheckUT = TryParseOptionalDouble(node.GetValue("nextEligibilityCheckUT"), inv, ic);
            route.PendingDeliveryUT = TryParseOptionalDouble(node.GetValue("pendingDeliveryUT"), inv, ic);

            TryParseInt(node.GetValue("currentSegmentIndex"), ic, -1, out route.CurrentSegmentIndex);
            TryParseInt(node.GetValue("pendingStopIndex"), ic, -1, out route.PendingStopIndex);

            route.LinkedRouteId = NullIfEmpty(node.GetValue("linkedRouteId"));
            // Sparse round-trip linking alternation cursor (M4c Phase C1): absent ->
            // the 0 default (no partner cycle consumed yet). No clamp needed; the
            // field is a monotonic counter advanced only on dispatch.
            TryParseInt(node.GetValue("lastConsumedPartnerCycle"), ic, 0, out route.LastConsumedPartnerCycle);

            string statusStr = node.GetValue("status");
            route.Status = ParseStatusOrWarn(statusStr, route.Id);

            // Sparse pre-missing baseline (LST-2): absent -> Active (the default
            // sentinel). An unknown value also maps to Active via ParseStatusOrWarn.
            string preMissingStr = node.GetValue("preMissingStatus");
            route.PreMissingStatus = string.IsNullOrEmpty(preMissingStr)
                ? RouteStatus.Active
                : ParseStatusOrWarn(preMissingStr, route.Id);

            TryParseBool(node.GetValue("pauseAfterCurrentCycle"), out route.PauseAfterCurrentCycle);
            // Sparse Send Once provenance (route-timeline events): absent -> false.
            TryParseBool(node.GetValue("sendOnceArmed"), out route.SendOnceArmed);
            // Sparse creation stamp (route-timeline events): absent -> -1 (unknown).
            TryParseDoubleWithDefault(node.GetValue("createdUT"), inv, ic, -1.0, out route.CreatedUT);
            bool.TryParse(node.GetValue("runsWhenBack") ?? "", out route.RunsWhenBack);
            TryParseInt(node.GetValue("completedCycles"), ic, 0, out route.CompletedCycles);
            TryParseInt(node.GetValue("skippedCycles"), ic, 0, out route.SkippedCycles);
            // Sparse dispatch priority: absent -> the floor (0). Clamp on read so a
            // hand-edited negative save never lands a sub-floor priority.
            TryParseInt(node.GetValue("dispatchPriority"), ic, 0, out int priority);
            route.DispatchPriority = Route.ClampPriority(priority);

            // Sparse last-hold reason (M6 hold reasons): absent keys read the
            // "no hold recorded" defaults (None / null / 0 / -1); an unknown
            // kind string maps to None with a warn (mirrors ParseStatusOrWarn).
            route.LastHoldKind = ParseHoldKindOrNone(node.GetValue("lastHoldKind"), route.Id);
            route.LastHoldDetail = NullIfEmpty(node.GetValue("lastHoldDetail"));
            TryParseDouble(node.GetValue("lastHoldShortfall"), inv, ic, out route.LastHoldShortfall);
            TryParseDoubleWithDefault(node.GetValue("lastHoldUT"), inv, ic, -1.0, out route.LastHoldUT);

            // Sparse last-partial-delivery report: absent keys read the
            // "no partial recorded" defaults (null / -1).
            route.LastPartialDeliverySummary = NullIfEmpty(node.GetValue("lastPartialDeliverySummary"));
            TryParseDoubleWithDefault(node.GetValue("lastPartialDeliveryUT"), inv, ic, -1.0,
                out route.LastPartialDeliveryUT);
            route.LastPartialDeliveryCycleId = NullIfEmpty(node.GetValue("lastPartialDeliveryCycleId"));

            // --- Backing-mission definition (Phase 1) ---
            // A missing backing-mission definition does NOT reject the route —
            // graceful default (pre-1.0, no migration). Missing scalar -> default,
            // missing node -> empty set, absent cycle index -> -1.
            route.BackingMissionTreeId = NullIfEmpty(node.GetValue("backingMissionTreeId"));
            RestoreIntervalOfRecordedRun(route, ic);
            route.DockMemberRecordingId = NullIfEmpty(node.GetValue("dockMemberRecordingId"));
            // Missing -> field default (-1), so seed the out-default to -1.
            TryParseDoubleWithDefault(node.GetValue("recordedDockUT"), inv, ic, -1.0, out route.RecordedDockUT);
            TryParseDoubleWithDefault(node.GetValue("lastUsedUndockUT"), inv, ic, -1.0,
                out route.LastUsedUndockUT);
            TryParseDoubleWithDefault(node.GetValue("recordedOriginUndockUT"), inv, ic, -1.0,
                out route.RecordedOriginUndockUT);
            TryParseDoubleWithDefault(node.GetValue("spanStartFloorUT"), inv, ic, -1.0,
                out route.SpanStartFloorUT);
            TryParseInt(node.GetValue("startKind"), ic, (int)RouteStartKind.Default, out int startKind);
            route.StartKind = (RouteStartKind)startKind;
            route.StartWindowId = NullIfEmpty(node.GetValue("startWindowId"));
            route.EndWindowId = NullIfEmpty(node.GetValue("endWindowId"));
            TryParseDoubleWithDefault(node.GetValue("loopAnchorUT"), inv, ic, -1.0, out route.LoopAnchorUT);
            TryParseLong(node.GetValue("lastObservedLoopCycleIndex"), ic, -1L, out route.LastObservedLoopCycleIndex);

            // (M5 D3/D6) Sparse windowed-basis state: missing anchor -> -1
            // (unset; first crossing adopts), missing marker -> false (never
            // engaged). Every pre-M5 save has neither key.
            TryParseLong(node.GetValue("windowAnchorCycleIndex"), ic, -1L, out route.WindowAnchorCycleIndex);
            TryParseBool(node.GetValue("reaimWindowBasisEngaged"), out route.ReaimWindowBasisEngaged);
            TryParseBool(node.GetValue("cursorSeedPending"), out route.CursorSeedPending);
            TryParseDoubleWithDefault(node.GetValue("cursorSeedFromUT"), inv, ic, double.NaN, out route.CursorSeedFromUT);
            TryParseBool(node.GetValue("runsTodaysTiming"), out route.RunsTodaysTiming);
            TryParseDoubleWithDefault(node.GetValue("loopRules107FromUT"), inv, ic, double.NaN, out route.LoopRules107FromUT);
            TryParseDoubleWithDefault(node.GetValue("launchesCheckedUT"), inv, ic, double.NaN,
                out route.LaunchesCheckedUT);
            foreach (string home in node.GetValues(LaunchAtHomeKey))
            {
                TryParseDoubleWithDefault(home, inv, ic, double.NaN, out double homeUT);
                if (!double.IsNaN(homeUT))
                    (route.LaunchesAtHome = route.LaunchesAtHome ?? new List<double>()).Add(homeUT);
            }
            foreach (ConfigNode held in node.GetNodes(HeldLaunchNode))
            {
                TryParseDoubleWithDefault(held.GetValue("launchUT"), inv, ic, double.NaN, out double heldUT);
                if (double.IsNaN(heldUT))
                    continue;
                TryParseDoubleWithDefault(held.GetValue("waitSeconds"), inv, ic, 0.0, out double waitSeconds);
                TryParseDoubleWithDefault(held.GetValue("shortfall"), inv, ic, 0.0, out double shortfall);
                // A kind this build does not know keeps the ship home all the same.
                if (!Enum.TryParse(held.GetValue("kind"), out RouteDispatchEvaluator.EligibilityFailureKind kind)
                    || kind == RouteDispatchEvaluator.EligibilityFailureKind.None)
                    kind = RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull;
                TryParseBool(held.GetValue("counted"), out bool counted);
                TryParseBool(held.GetValue("passed"), out bool passed);
                TryParseBool(held.GetValue("notSent"), out bool notSent);
                (route.HeldLaunches = route.HeldLaunches ?? new List<HeldLaunch>()).Add(new HeldLaunch
                {
                    LaunchUT = heldUT,
                    WaitSeconds = waitSeconds,
                    Hold = new RouteDispatchEvaluator.EligibilityResult(
                        kind, held.GetValue("reason") ?? string.Empty, shortfall),
                    Counted = counted,
                    Passed = passed,
                    NotSent = notSent,
                });
            }
            // A save of 1.0.6 has its held launches without the key: they never left either.
            foreach (HeldLaunch held in route.HeldLaunches ?? new List<HeldLaunch>())
                if (route.LaunchesAtHome?.Contains(held.WindowUT) != true)
                    (route.LaunchesAtHome = route.LaunchesAtHome ?? new List<double>()).Add(held.WindowUT);
            ReadOpenRuns(node, ic, route);
            // Missing (every route saved before the stamp, or reset) -> NaN: the cursors count
            // the unit's unreserved clock.
            TryParseDoubleWithDefault(node.GetValue("backingCadenceSeconds"), inv, ic, double.NaN,
                out route.BackingCadenceSeconds);
            TryParseDoubleWithDefault(node.GetValue("backingPhaseAnchorUT"), inv, ic, double.NaN,
                out route.BackingPhaseAnchorUT);
            if (!route.HasBackingClock)
                route.ClearBackingClock();
            TryParseDoubleWithDefault(node.GetValue("shipsFromUT"), inv, ic, double.NaN, out route.ShipsFromUT);
            TryParseLong(node.GetValue("countedLaunch"), ic, -1L, out route.CountedLaunch);
            TryParseDoubleWithDefault(node.GetValue("countedLaunchUT"), inv, ic, double.NaN,
                out route.CountedLaunchUT);
            TryParseLong(node.GetValue("countedDock"), ic, -1L, out route.CountedDock);
            TryParseDoubleWithDefault(node.GetValue("countedUntilUT"), inv, ic, double.NaN,
                out route.CountedUntilUT);

            // Sparse station ladder base and announced launch: missing -> unset (the unit's
            // first build derives the base). A half-written or invalid point is dropped whole,
            // a bad base with its next launch; a next launch alone is a route that waits for its
            // first one.
            TryParseLong(node.GetValue("ladderBaseCycle"), ic, -1L, out route.LadderBaseCycle);
            TryParseDoubleWithDefault(node.GetValue("ladderBaseUT"), inv, ic, double.NaN, out route.LadderBaseUT);
            TryParseInt(node.GetValue("ladderBaseRung"), ic, -1, out int ladderBaseRung);
            route.LadderBaseRung = ladderBaseRung >= 0 && ladderBaseRung <= 255 ? (byte)ladderBaseRung : (byte)255;
            TryParseLong(node.GetValue("ladderBaseLaps"), ic, 0L, out route.LadderBaseLaps);
            TryParseLong(node.GetValue("ladderNextCycle"), ic, -1L, out route.LadderNextCycle);
            TryParseDoubleWithDefault(node.GetValue("ladderNextUT"), inv, ic, double.NaN, out route.LadderNextUT);
            TryParseInt(node.GetValue("ladderNextRung"), ic, -1, out int ladderNextRung);
            route.LadderNextRung = ladderNextRung >= 0 && ladderNextRung <= 255 ? (byte)ladderNextRung : (byte)255;
            TryParseLong(node.GetValue("ladderNextLaps"), ic, 0L, out route.LadderNextLaps);
            TryParseDoubleWithDefault(node.GetValue("ladderBaseCoastLap"), inv, ic, 0.0, out double ladderBaseLap);
            route.LadderBaseCoastLapSeconds = Route.LadderCoastLapFor(route.LadderBaseLaps, ladderBaseLap);
            TryParseDoubleWithDefault(node.GetValue("ladderNextCoastLap"), inv, ic, 0.0, out double ladderNextLap);
            route.LadderNextCoastLapSeconds = Route.LadderCoastLapFor(route.LadderNextLaps, ladderNextLap);
            route.LadderBaseCircling = route.LadderBaseRung == 3 ? ReadLadderCircling(node, LadderWaitOfBase) : null;
            route.LadderNextCircling = route.LadderNextRung == 3 ? ReadLadderCircling(node, LadderWaitOfNext) : null;
            bool noBaseWritten = node.GetValue("ladderBaseCycle") == null && node.GetValue("ladderBaseUT") == null;
            if (noBaseWritten)
                route.LadderBaseRung = 0;
            if (!noBaseWritten
                && (!route.HasLadderBase || !Route.IsValidLadderLaps(route.LadderBaseRung, route.LadderBaseLaps)
                    || (route.LadderBaseRung == 3 && route.LadderBaseCircling == null)))
            {
                route.ClearLadderBase();
            }
            else if (!route.HasLadderNext || !Route.IsValidLadderLaps(route.LadderNextRung, route.LadderNextLaps)
                || (route.LadderNextRung == 3 && route.LadderNextCircling == null)
                || route.LadderNextCycle <= route.LadderBaseCycle)
            {
                route.ClearLadderNext();
            }

            route.LadderBaseWaits = route.HasLadderBase ? ReadLadderWaits(node, LadderWaitOfBase) : null;
            route.LadderNextWaits = route.HasLadderNext ? ReadLadderWaits(node, LadderWaitOfNext) : null;

            LoadStringList(node, ExcludedIntervalsNode, ExcludedIntervalValue, route.ExcludedIntervalKeys);

            // --- RECORDING_IDS ---
            ConfigNode ridsNode = node.GetNode(RecordingIdsNode);
            if (ridsNode != null)
            {
                string[] ids = ridsNode.GetValues("id");
                if (ids != null)
                {
                    for (int i = 0; i < ids.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(ids[i]))
                            route.RecordingIds.Add(ids[i]);
                    }
                }
            }

            // --- SOURCE_REFS (route-wide reject on any malformed entry) ---
            ConfigNode refsNode = node.GetNode(SourceRefsNode);
            if (refsNode != null)
            {
                ConfigNode[] srcNodes = refsNode.GetNodes(SourceChildNode);
                for (int i = 0; i < srcNodes.Length; i++)
                {
                    RouteSourceRef srcRef = DeserializeSourceRef(srcNodes[i], inv, ic);
                    if (srcRef == null)
                    {
                        ParsekLog.Warn(Tag,
                            $"DeserializeFrom: rejecting route id={route.Id ?? "<no-id>"} " +
                            $"because SOURCE child #{i} is missing recordingId or treeId");
                        return null;
                    }
                    route.SourceRefs.Add(srcRef);
                }
            }

            // --- ORIGIN ---
            ConfigNode originNode = node.GetNode(OriginNode);
            if (originNode != null)
                route.Origin = DeserializeEndpoint(originNode, inv, ic);

            // --- STOPs (reject route on empty list) ---
            ConfigNode[] stopNodes = node.GetNodes(StopNode);
            if (stopNodes == null || stopNodes.Length == 0)
            {
                ParsekLog.Warn(Tag,
                    $"DeserializeFrom: rejecting route id={route.Id ?? "<no-id>"} " +
                    "because it has zero STOP children");
                return null;
            }
            for (int i = 0; i < stopNodes.Length; i++)
            {
                route.Stops.Add(DeserializeStop(stopNodes[i], inv, ic));
            }

            // --- COST_MANIFEST ---
            route.CostManifest = DeserializeFlatResourceManifest(node, CostManifestNode, inv, ic);

            // --- INVENTORY_COST_MANIFEST ---
            route.InventoryCostManifest = DeserializeInventoryItems(node, InventoryCostManifestNode, ic);

            // --- ADOPTED_ENDPOINT_PARTS: absent -> null (the recorded-set behaviour) ---
            route.AdoptedEndpointParts = DeserializeAdoptedEndpointParts(node, inv, ic);

            return route;
        }

        // -----------------------------------------------------------------
        // ADOPTED_ENDPOINT_PARTS
        // -----------------------------------------------------------------

        // Sparse: no node unless at least one entry carries a nonzero part flightID, so a route
        // never updated writes nothing new and an older build (which reads keys by name)
        // ignores the node. Each entry's binding keys are omitted at their unknown defaults and
        // the flightIDs are written sorted, so the save bytes do not depend on HashSet order.
        private static void SerializeAdoptedEndpointParts(
            ConfigNode node, List<RouteEndpointAdoptedParts> entries, CultureInfo ic)
        {
            if (entries == null || entries.Count == 0)
                return;

            ConfigNode parent = null;
            for (int i = 0; i < entries.Count; i++)
            {
                RouteEndpointAdoptedParts entry = entries[i];
                if (entry?.PartFlightIds == null) continue;
                var ids = new List<uint>(entry.PartFlightIds.Count);
                foreach (uint id in entry.PartFlightIds)
                    if (id != 0u) ids.Add(id);
                if (ids.Count == 0) continue;
                ids.Sort();

                if (parent == null) parent = node.AddNode(AdoptedEndpointPartsNode);
                ConfigNode child = parent.AddNode(AdoptedEndpointPartsEntryNode);
                if (entry.EndpointRootPartUId != 0u)
                    child.AddValue("rootPartUId", entry.EndpointRootPartUId.ToString(ic));
                if (entry.EndpointVesselPersistentId != 0u)
                    child.AddValue("vesselPersistentId", entry.EndpointVesselPersistentId.ToString(ic));
                string guid = VesselLaunchIdentity.NormalizeGuid(entry.EndpointLaunchGuid);
                if (guid != null)
                    child.AddValue("launchGuid", guid);
                if (entry.AdoptedUT >= 0.0)
                    child.AddValue("adoptedUT", entry.AdoptedUT.ToString("R", ic));
                for (int p = 0; p < ids.Count; p++)
                    child.AddValue(AdoptedPartFlightIdValue, ids[p].ToString(ic));
            }
        }

        private static List<RouteEndpointAdoptedParts> DeserializeAdoptedEndpointParts(
            ConfigNode node, NumberStyles inv, CultureInfo ic)
        {
            ConfigNode parent = node.GetNode(AdoptedEndpointPartsNode);
            if (parent == null)
                return null;

            List<RouteEndpointAdoptedParts> entries = null;
            ConfigNode[] children = parent.GetNodes(AdoptedEndpointPartsEntryNode);
            for (int i = 0; i < children.Length; i++)
            {
                ConfigNode child = children[i];
                var entry = new RouteEndpointAdoptedParts();
                string[] ids = child.GetValues(AdoptedPartFlightIdValue);
                if (ids != null)
                {
                    for (int p = 0; p < ids.Length; p++)
                    {
                        if (uint.TryParse(ids[p], NumberStyles.Integer, ic, out uint id) && id != 0u)
                            entry.PartFlightIds.Add(id);
                    }
                }
                // An entry with no readable part is no override; dropping it keeps the
                // recorded-set behaviour for its endpoint.
                if (entry.PartFlightIds.Count == 0) continue;

                uint root;
                if (uint.TryParse(child.GetValue("rootPartUId"), NumberStyles.Integer, ic, out root))
                    entry.EndpointRootPartUId = root;
                uint pid;
                if (uint.TryParse(child.GetValue("vesselPersistentId"), NumberStyles.Integer, ic, out pid))
                    entry.EndpointVesselPersistentId = pid;
                entry.EndpointLaunchGuid = VesselLaunchIdentity.NormalizeGuid(child.GetValue("launchGuid"));
                TryParseDoubleWithDefault(child.GetValue("adoptedUT"), inv, ic, -1.0, out entry.AdoptedUT);

                (entries ?? (entries = new List<RouteEndpointAdoptedParts>())).Add(entry);
            }
            return entries;
        }

        // -----------------------------------------------------------------
        // SOURCE
        // -----------------------------------------------------------------

        private static void SerializeSourceRef(ConfigNode node, RouteSourceRef src, CultureInfo ic)
        {
            if (!string.IsNullOrEmpty(src.RecordingId))
                node.AddValue("recordingId", src.RecordingId);
            if (!string.IsNullOrEmpty(src.TreeId))
                node.AddValue("treeId", src.TreeId);
            node.AddValue("treeOrder", src.TreeOrder.ToString(ic));
            node.AddValue("recordingFormatVersion", src.RecordingFormatVersion.ToString(ic));
            node.AddValue("recordingSchemaGeneration", src.RecordingSchemaGeneration.ToString(ic));
            node.AddValue("sidecarEpoch", src.SidecarEpoch.ToString(ic));
            node.AddValue("startUT", src.StartUT.ToString("R", ic));
            node.AddValue("endUT", src.EndUT.ToString("R", ic));
            if (!string.IsNullOrEmpty(src.RouteProofHash))
                node.AddValue("routeProofHash", src.RouteProofHash);
        }

        /// <summary>
        /// Returns null if <c>recordingId</c> or <c>treeId</c> is missing —
        /// caller must reject the whole route on null.
        /// </summary>
        private static RouteSourceRef DeserializeSourceRef(
            ConfigNode node, NumberStyles inv, CultureInfo ic)
        {
            string recId = node.GetValue("recordingId");
            string treeId = node.GetValue("treeId");
            if (string.IsNullOrEmpty(recId) || string.IsNullOrEmpty(treeId))
                return null;

            var src = new RouteSourceRef
            {
                RecordingId = recId,
                TreeId = treeId,
                RouteProofHash = node.GetValue("routeProofHash")
            };
            TryParseInt(node.GetValue("treeOrder"), ic, 0, out src.TreeOrder);
            TryParseInt(node.GetValue("recordingFormatVersion"), ic, 0, out src.RecordingFormatVersion);
            TryParseInt(node.GetValue("recordingSchemaGeneration"), ic, 0, out src.RecordingSchemaGeneration);
            TryParseInt(node.GetValue("sidecarEpoch"), ic, 0, out src.SidecarEpoch);
            TryParseDouble(node.GetValue("startUT"), inv, ic, out src.StartUT);
            TryParseDouble(node.GetValue("endUT"), inv, ic, out src.EndUT);
            return src;
        }

        // -----------------------------------------------------------------
        // ENDPOINT
        // -----------------------------------------------------------------

        // Endpoint shape matches RouteProofCodec.SerializeRouteEndpoint exactly so the
        // same struct serializes the same way regardless of whether it lands inside a
        // ROUTE node here or inside a RouteConnectionWindow there. Sparse writes on
        // pid == 0 and empty body name match that contract -- KSC origins (pid == 0)
        // omit the key on both sides.
        private static void SerializeEndpoint(ConfigNode node, RouteEndpoint ep, CultureInfo ic)
            => RouteNodeCodec.SerializeEndpoint(node, ep, ic);

        /// <summary>
        /// Test seam over <see cref="DeserializeEndpoint"/>: the endpoint reader is private
        /// and its two callers both sit inside a whole-route parse, so this is the only way
        /// to pin the endpoint's own round trip without building a full ROUTE node.
        /// </summary>
        internal static RouteEndpoint DeserializeEndpointForTesting(ConfigNode node)
            => DeserializeEndpoint(node, NumberStyles.Float, CultureInfo.InvariantCulture);

        private static RouteEndpoint DeserializeEndpoint(
            ConfigNode node, NumberStyles inv, CultureInfo ic)
        {
            var ep = new RouteEndpoint
            {
                BodyName = node.GetValue("bodyName")
            };
            TryParseDouble(node.GetValue("latitude"), inv, ic, out ep.Latitude);
            TryParseDouble(node.GetValue("longitude"), inv, ic, out ep.Longitude);
            TryParseDouble(node.GetValue("altitude"), inv, ic, out ep.Altitude);

            string pidStr = node.GetValue("vesselPersistentId");
            if (pidStr != null
                && uint.TryParse(pidStr, NumberStyles.Integer, ic, out uint pid))
            {
                ep.VesselPersistentId = pid;
            }

            string rootStr = node.GetValue("rootPartUId");
            if (rootStr != null
                && uint.TryParse(rootStr, NumberStyles.Integer, ic, out uint rootUid))
            {
                ep.RootPartUId = rootUid;
            }

            // Normalized on read: the comparison downstream is VesselLaunchIdentity's, and an
            // unnormalized string would read as conclusively DIFFERENT from a normalized live
            // one - which would turn the gate into a refusal machine. An absent key stays
            // null = unknown.
            ep.LaunchGuid = VesselLaunchIdentity.NormalizeGuid(node.GetValue("launchGuid"));

            string isSurfaceStr = node.GetValue("isSurface");
            if (isSurfaceStr != null && bool.TryParse(isSurfaceStr, out bool isSurface))
                ep.IsSurface = isSurface;

            return ep;
        }

        // -----------------------------------------------------------------
        // STOP
        // -----------------------------------------------------------------

        private static void SerializeStop(ConfigNode node, RouteStop stop, CultureInfo ic)
        {
            SerializeEndpoint(node.AddNode(EndpointNode), stop.Endpoint, ic);
            node.AddValue("connectionKind", stop.ConnectionKind.ToString());
            node.AddValue("segmentIndexBefore", stop.SegmentIndexBefore.ToString(ic));
            node.AddValue("deliveryOffsetSeconds", stop.DeliveryOffsetSeconds.ToString("R", ic));

            // M4a per-stop fire state (plan OQ3/D5). Sparse: the -1.0 / -1
            // defaults are the "single-stop / not-yet-set" sentinels, so omit
            // both keys at default. A single-stop / pre-M4 route therefore writes
            // NEITHER key and round-trips byte-identically (RANK-8). Mirrors the
            // route-level lastObservedLoopCycleIndex sparse write above.
            if (stop.RecordedDockUT != -1.0)
                node.AddValue("recordedDockUT", stop.RecordedDockUT.ToString("R", ic));
            if (stop.LastFiredCycleIndex != -1)
                node.AddValue("lastFiredCycleIndex", stop.LastFiredCycleIndex.ToString(ic));

            SerializeFlatResourceManifest(node, DeliveryManifestNode, stop.DeliveryManifest, ic);
            SerializeInventoryItems(node, InventoryDeliveryManifestNode, stop.InventoryDeliveryManifest, ic);

            // M3 pickup direction (plan D8/D9): verbatim mirror of the delivery
            // call sites with the new node names. Both helpers omit the node when
            // the manifest is null/empty, so a delivery-only stop writes nothing.
            SerializeFlatResourceManifest(node, PickupManifestNode, stop.PickupManifest, ic);
            SerializeInventoryItems(node, InventoryPickupManifestNode, stop.InventoryPickupManifest, ic);

            // The player's cargo settings, one node per item that is not at its default.
            RouteCargoSettings.Serialize(node, stop, ic);
        }

        private static RouteStop DeserializeStop(
            ConfigNode node, NumberStyles inv, CultureInfo ic)
        {
            var stop = new RouteStop();
            ConfigNode endpointNode = node.GetNode(EndpointNode);
            if (endpointNode != null)
                stop.Endpoint = DeserializeEndpoint(endpointNode, inv, ic);

            stop.ConnectionKind = ParseConnectionKind(node.GetValue("connectionKind"));
            TryParseInt(node.GetValue("segmentIndexBefore"), ic, -1, out stop.SegmentIndexBefore);
            TryParseDouble(node.GetValue("deliveryOffsetSeconds"), inv, ic, out stop.DeliveryOffsetSeconds);

            // M4a per-stop fire state (plan OQ3/D5): an absent key reads back the
            // -1.0 / -1 default (no lazy alloc), the same empty->default contract
            // the sparse route-level lastObservedLoopCycleIndex uses, so a
            // single-stop / pre-M4 save reads back the single-stop sentinels.
            TryParseDoubleWithDefault(node.GetValue("recordedDockUT"), inv, ic, -1.0, out stop.RecordedDockUT);
            TryParseLong(node.GetValue("lastFiredCycleIndex"), ic, -1L, out stop.LastFiredCycleIndex);

            stop.DeliveryManifest = DeserializeFlatResourceManifest(node, DeliveryManifestNode, inv, ic);
            stop.InventoryDeliveryManifest = DeserializeInventoryItems(node, InventoryDeliveryManifestNode, ic);

            // M3 pickup direction (plan D8/D9): a missing node deserializes to null
            // (no-lazy-alloc), the same empty->null normalization the delivery
            // manifests use, so a pre-M3 save reads back null pickup manifests.
            stop.PickupManifest = DeserializeFlatResourceManifest(node, PickupManifestNode, inv, ic);
            stop.InventoryPickupManifest = DeserializeInventoryItems(node, InventoryPickupManifestNode, ic);
            RouteCargoSettings.Deserialize(node, stop, ic);

            return stop;
        }

        // -----------------------------------------------------------------
        // Resource + inventory manifests
        // -----------------------------------------------------------------

        // Flat manifest: <name> = <amount> child values directly under the
        // wrapper node (matches design §4.8 COST_MANIFEST/DELIVERY_MANIFEST
        // shape — no nested RESOURCE { name=... amount=... } children).
        private static void SerializeFlatResourceManifest(
            ConfigNode parent,
            string nodeName,
            Dictionary<string, double> manifest,
            CultureInfo ic)
        {
            if (manifest == null || manifest.Count == 0)
                return;

            ConfigNode node = parent.AddNode(nodeName);
            foreach (var kvp in manifest)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                    continue;
                node.AddValue(kvp.Key, kvp.Value.ToString("R", ic));
            }
        }

        private static Dictionary<string, double> DeserializeFlatResourceManifest(
            ConfigNode parent,
            string nodeName,
            NumberStyles inv,
            CultureInfo ic)
        {
            ConfigNode node = parent.GetNode(nodeName);
            if (node == null)
                return null;

            var manifest = new Dictionary<string, double>();
            for (int i = 0; i < node.values.Count; i++)
            {
                ConfigNode.Value v = node.values[i];
                if (string.IsNullOrEmpty(v.name))
                    continue;
                if (double.TryParse(v.value, inv, ic, out double amount))
                    manifest[v.name] = amount;
            }
            return manifest.Count > 0 ? manifest : null;
        }

        private static void SerializeInventoryItems(
            ConfigNode parent,
            string nodeName,
            List<InventoryPayloadItem> items,
            CultureInfo ic)
        {
            if (items == null || items.Count == 0)
                return;

            ConfigNode parentNode = parent.AddNode(nodeName);
            for (int i = 0; i < items.Count; i++)
            {
                InventoryPayloadItem item = items[i];
                if (item == null)
                    continue;

                ConfigNode itemNode = parentNode.AddNode(InventoryItemNode);
                if (!string.IsNullOrEmpty(item.IdentityHash))
                    itemNode.AddValue("identityHash", item.IdentityHash);
                if (!string.IsNullOrEmpty(item.PartName))
                    itemNode.AddValue("partName", item.PartName);
                if (!string.IsNullOrEmpty(item.VariantName))
                    itemNode.AddValue("variantName", item.VariantName);
                if (item.Quantity != 0)
                    itemNode.AddValue("quantity", item.Quantity.ToString(ic));
                if (item.SlotsTaken != 0)
                    itemNode.AddValue("slotsTaken", item.SlotsTaken.ToString(ic));

                SerializeResourceAmountManifest(itemNode, StoredResourcesNode, item.StoredResources, ic);

                if (item.StoredPartSnapshot != null)
                {
                    // Verbatim STOREDPART child of ITEM — preserves payload
                    // identity exactly (no canonicalization).
                    ConfigNode copy = item.StoredPartSnapshot.CreateCopy();
                    copy.name = StoredPartNode;
                    itemNode.AddNode(copy);
                }
            }
        }

        private static List<InventoryPayloadItem> DeserializeInventoryItems(
            ConfigNode parent,
            string nodeName,
            CultureInfo ic)
        {
            ConfigNode parentNode = parent.GetNode(nodeName);
            if (parentNode == null)
                return null;

            ConfigNode[] itemNodes = parentNode.GetNodes(InventoryItemNode);
            if (itemNodes.Length == 0)
                return null;

            var items = new List<InventoryPayloadItem>(itemNodes.Length);
            for (int i = 0; i < itemNodes.Length; i++)
            {
                var item = new InventoryPayloadItem
                {
                    IdentityHash = itemNodes[i].GetValue("identityHash"),
                    PartName = itemNodes[i].GetValue("partName"),
                    VariantName = itemNodes[i].GetValue("variantName"),
                    StoredResources = DeserializeResourceAmountManifest(
                        itemNodes[i], StoredResourcesNode, ic)
                };

                TryParseInt(itemNodes[i].GetValue("quantity"), ic, 0, out item.Quantity);
                TryParseInt(itemNodes[i].GetValue("slotsTaken"), ic, 0, out item.SlotsTaken);

                ConfigNode snapshot = itemNodes[i].GetNode(StoredPartNode);
                if (snapshot != null)
                {
                    ConfigNode copy = snapshot.CreateCopy();
                    copy.name = StoredPartNode;
                    item.StoredPartSnapshot = copy;
                }

                items.Add(item);
            }

            // Self-heal: the persisted identityHash is the KIND key (2026-09-02
            // ruling). A route stored before the ruling holds the old per-instance
            // fingerprint, so recompute it from each item's own STOREDPART
            // snapshot instead of carrying a migration path.
            return VesselSnapshotOps.NormalizeLoadedInventoryPayloadItems(items, nodeName);
        }

        private static void SerializeResourceAmountManifest(
            ConfigNode parent,
            string nodeName,
            Dictionary<string, ResourceAmount> manifest,
            CultureInfo ic)
        {
            if (manifest == null || manifest.Count == 0)
                return;

            ConfigNode node = parent.AddNode(nodeName);
            foreach (var kvp in manifest)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                    continue;
                ConfigNode r = node.AddNode(ResourceChildNode);
                r.AddValue("name", kvp.Key);
                r.AddValue("amount", kvp.Value.amount.ToString("R", ic));
                r.AddValue("maxAmount", kvp.Value.maxAmount.ToString("R", ic));
            }
        }

        private static Dictionary<string, ResourceAmount> DeserializeResourceAmountManifest(
            ConfigNode parent,
            string nodeName,
            CultureInfo ic)
        {
            ConfigNode node = parent.GetNode(nodeName);
            if (node == null)
                return null;

            ConfigNode[] rNodes = node.GetNodes(ResourceChildNode);
            if (rNodes.Length == 0)
                return null;

            var manifest = new Dictionary<string, ResourceAmount>();
            var inv = NumberStyles.Float;
            for (int i = 0; i < rNodes.Length; i++)
            {
                string name = rNodes[i].GetValue("name");
                if (string.IsNullOrEmpty(name))
                    continue;
                double amount = 0.0;
                double maxAmount = 0.0;
                double.TryParse(rNodes[i].GetValue("amount"), inv, ic, out amount);
                double.TryParse(rNodes[i].GetValue("maxAmount"), inv, ic, out maxAmount);
                manifest[name] = new ResourceAmount { amount = amount, maxAmount = maxAmount };
            }
            return manifest.Count > 0 ? manifest : null;
        }

        // -----------------------------------------------------------------
        // Enum + primitive parsing helpers
        // -----------------------------------------------------------------

        private static RouteStatus ParseStatusOrWarn(string raw, string routeIdForLog)
        {
            if (string.IsNullOrEmpty(raw))
                return RouteStatus.Active;

            if (Enum.TryParse(raw, out RouteStatus status)
                && Enum.IsDefined(typeof(RouteStatus), status))
            {
                return status;
            }

            ParsekLog.Warn(Tag,
                $"DeserializeFrom: unknown status='{raw}' on route id={routeIdForLog ?? "<no-id>"}; " +
                "mapping to Active. Next dispatch revalidation will re-derive a safer status if needed.");
            return RouteStatus.Active;
        }

        /// <summary>
        /// Parses the sparse <c>lastHoldKind</c> value (M6 hold reasons).
        /// Absent / empty reads the None default; an unknown string maps to
        /// None with a warn (the hold simply reads as cleared), mirroring
        /// <see cref="ParseStatusOrWarn"/> so future enum additions stay
        /// forward-compatible.
        /// </summary>
        private static RouteDispatchEvaluator.EligibilityFailureKind ParseHoldKindOrNone(
            string raw, string routeIdForLog)
        {
            if (string.IsNullOrEmpty(raw))
                return RouteDispatchEvaluator.EligibilityFailureKind.None;

            if (Enum.TryParse(raw, out RouteDispatchEvaluator.EligibilityFailureKind kind)
                && Enum.IsDefined(typeof(RouteDispatchEvaluator.EligibilityFailureKind), kind))
            {
                return kind;
            }

            ParsekLog.Warn(Tag,
                $"DeserializeFrom: unknown lastHoldKind='{raw}' on route id={routeIdForLog ?? "<no-id>"}; " +
                "mapping to None (the hold reads as cleared).");
            return RouteDispatchEvaluator.EligibilityFailureKind.None;
        }

        private static RouteConnectionKind ParseConnectionKind(string raw)
            => RouteNodeCodec.ParseConnectionKind(raw);

        private static void TryParseBool(string raw, out bool value)
        {
            if (raw != null && bool.TryParse(raw, out bool parsed))
                value = parsed;
            else
                value = false;
        }

        private static void TryParseInt(string raw, CultureInfo ic, int defaultValue, out int value)
        {
            if (raw != null && int.TryParse(raw, NumberStyles.Integer, ic, out int parsed))
                value = parsed;
            else
                value = defaultValue;
        }

        private static void TryParseDouble(string raw, NumberStyles inv, CultureInfo ic, out double value)
        {
            if (raw != null && double.TryParse(raw, inv, ic, out double parsed))
                value = parsed;
            else
                value = 0.0;
        }

        // Like TryParseDouble but falls back to a caller-supplied default (not 0.0)
        // when the value is missing or malformed — used for fields whose unset
        // sentinel is -1, so an absent value reads back as the field default.
        private static void TryParseDoubleWithDefault(
            string raw, NumberStyles inv, CultureInfo ic, double defaultValue, out double value)
        {
            if (raw != null && double.TryParse(raw, inv, ic, out double parsed))
                value = parsed;
            else
                value = defaultValue;
        }

        // The runs under way and the ids of dropped ones. A damaged list is left out whole: a part of it would give two
        // runs one id, and without it the one run the stops still tell of is found again (AdoptOpenRun).
        private static void ReadOpenRuns(ConfigNode node, CultureInfo ic, Route route)
        {
            var runs = new List<OpenRouteRun>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            bool damaged = false;
            foreach (ConfigNode run in node.GetNodes(OpenRunNode))
            {
                TryParseLong(run.GetValue("cycle"), ic, -1L, out long cycle);
                string cycleId = run.GetValue("id");
                damaged |= cycle < 0 || string.IsNullOrEmpty(cycleId) || !ids.Add(cycleId);
                runs.Add(new OpenRouteRun { Cycle = cycle, CycleId = cycleId });
            }
            runs.Sort((a, b) => a.Cycle.CompareTo(b.Cycle));
            for (int i = 1; i < runs.Count; i++)
                damaged |= runs[i].Cycle == runs[i - 1].Cycle;
            if (damaged)
                ParsekLog.Warn(Tag, $"Route {RouteIds.Short(route.Id)}: the list of its {runs.Count.ToString(ic)} " +
                    "runs under way is damaged and left out");
            route.OpenRuns = damaged || runs.Count == 0 ? null : runs;
            foreach (string cycleId in node.GetValues("droppedRun"))
                if (!string.IsNullOrEmpty(cycleId) && ids.Add(cycleId))
                    (route.DroppedRunIds = route.DroppedRunIds ?? new List<string>()).Add(cycleId);
        }

        private static void TryParseLong(string raw, CultureInfo ic, long defaultValue, out long value)
        {
            if (raw != null && long.TryParse(raw, NumberStyles.Integer, ic, out long parsed))
                value = parsed;
            else
                value = defaultValue;
        }

        private static double? TryParseOptionalDouble(string raw, NumberStyles inv, CultureInfo ic)
        {
            if (raw != null && double.TryParse(raw, inv, ic, out double parsed))
                return parsed;
            return null;
        }

        /// <summary>
        /// Raises a stored interval shorter than the recorded run of a loop route that plays that
        /// run (no runLength) to the route's multiple of it: the loop would start copies of the
        /// ghost faster than one finishes. Delivers nothing: the loop clock already repeats no
        /// faster than the run, so the new clock is never ahead of the stored cursors.
        /// </summary>
        private static void RestoreIntervalOfRecordedRun(Route route, CultureInfo ic)
        {
            if (!route.IsLoopRoute || route.HasCutRun || !(route.DispatchInterval < route.TransitDuration))
                return;
            double stored = route.DispatchInterval;
            route.DispatchInterval = RouteCadence.DeriveDispatchInterval(route.CadenceMultiplier, route.TransitDuration);
            ParsekLog.Info(Tag, $"Route {route.Id ?? "<none>"} dispatchInterval={stored.ToString("R", ic)} is shorter than its " +
                $"recorded run {route.TransitDuration.ToString("R", ic)}: interval {route.DispatchInterval.ToString("R", ic)}");
        }

        /// <summary>
        /// Returns null for a null/empty input, otherwise the input unchanged.
        /// Folds the "GetValue then if-empty-set-null" idiom used for the optional
        /// string scalars in <see cref="DeserializeFrom"/>.
        /// </summary>
        private static string NullIfEmpty(string raw)
            => string.IsNullOrEmpty(raw) ? null : raw;

        /// <summary>
        /// Loads a child node's repeated <paramref name="valueKey"/> values into
        /// <paramref name="target"/>, skipping null/empty entries. A missing node
        /// or null value array adds nothing.
        /// </summary>
        private static void LoadStringList(
            ConfigNode node, string nodeName, string valueKey, ICollection<string> target)
        {
            ConfigNode child = node.GetNode(nodeName);
            if (child != null)
            {
                string[] values = child.GetValues(valueKey);
                if (values != null)
                {
                    for (int i = 0; i < values.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(values[i]))
                            target.Add(values[i]);
                    }
                }
            }
        }
    }
}
