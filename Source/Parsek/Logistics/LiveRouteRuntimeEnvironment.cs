using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Production <see cref="IRouteRuntimeEnvironment"/> backed by live KSP
    /// statics (live vessels, resource stores,
    /// <see cref="EffectiveState.ComputeERS"/>).
    /// One instance per <see cref="RouteOrchestrator.Tick(double)"/> call so the
    /// per-tick ERS snapshot stays scoped and cannot leak between ticks.
    /// </summary>
    /// <remarks>
    /// Extracted from <see cref="RouteOrchestrator"/> as a file-scope class so
    /// the 1500+ LOC orchestrator file can be split along its three natural
    /// seams (env, capacity probe, writers). Supply routes carry no money
    /// (todo LOGISTICS-WITHOUT-MONEY): there is no funds gate.
    ///
    /// Eligibility-gate contract (intentional, not a TODO):
    /// <list type="bullet">
    ///   <item><c>OriginHasCargo</c> (M1): KSC origins return <c>true</c>
    ///     unconditionally (a Space Center origin is free). Non-KSC origins resolve the live
    ///     origin vessel and gate ALL-OR-NOTHING against what a run starting now would take
    ///     (<see cref="RouteRunCargo.Forecast"/>: the recorded cost as far as the stops have
    ///     room) via <see cref="LiveOriginCargoProbe"/> +
    ///     <see cref="RouteOriginCargoCheck"/> (design D1/D3/D4); a short
    ///     origin holds the route in <c>WaitingForResources</c> naming the
    ///     first short resource. Stored parts are gated the same way by
    ///     <c>IdentityHash</c> (the KIND key) via <see cref="RouteOriginCargoCheck.HasRequiredInventory"/>
    ///     + <see cref="LiveInventoryPickupWriter.CountStored"/>, holding with an
    ///     <c>inventory:&lt;hash&gt;</c> short token.</item>
    ///   <item><c>DestinationHasCapacity</c>: a run fills each stop until it is full, so the
    ///     route is held in <c>DestinationFull</c> only when no stop has room for any of its
    ///     cargo (<see cref="RouteDestinationCapacityCheck"/>, owner ruling 2026-12-23). The
    ///     room is read with the SAME planner+probe the delivery applier uses. Unresolvable
    ///     stop vessels fail OPEN (the endpoint gate owns that failure).</item>
    /// </list>
    /// </remarks>
    internal sealed class LiveRouteRuntimeEnvironment : IRouteRuntimeEnvironment, IRouteOwnShipProbe, IRouteShipAwayProbe
    {
        private const string Tag = RouteOrchestrator.Tag;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // Per-tick ERS cache. Built lazily on first call and shared across
        // every method on this instance — multiple env queries during the
        // same tick (one per route) all see the same ERS snapshot.
        private Dictionary<string, Recording> ersById;
        private bool ersBuilt;

        // The run OriginHasCargo looked at, kept for the DestinationHasCapacity call that
        // follows it for the same route in one eligibility check.
        private Route forecastRoute;
        private RouteRunForecast forecast;

        /// <summary>What a run of <paramref name="route"/> starting now would take and deliver.</summary>
        private RouteRunForecast ForecastNewRun(Route route)
        {
            return RouteRunRoomReader.Forecast(route, RouteRunCargo.NewRun(route), 0, this, "destination-gate");
        }

        public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason)
        {
            // The dispatch-time check does not need the live Vessel reference
            // (cargo / capacity checks are stubbed in v0 and the delivery
            // side resolves the vessel separately via
            // <see cref="TryResolveEndpointVessel"/>). Discard the out-vessel
            // here so the env interface stays narrowly scoped for dispatch.
            return RouteEndpointResolver.TryResolveEndpoint(endpoint, out _, out reason);
        }

        public bool OwnShipIsBack(RouteEndpoint endpoint)
            => RouteEndpointResolver.TryResolveEndpoint(endpoint, out _, out string reason, ownShipOnly: true)
                || RouteEndpointChainHold.IsHold(reason);

        public bool WasAwayAt(RouteEndpoint endpoint, double runUT, bool found, out string reason)
        {
            reason = string.Empty;
            if (!found)
            {
                if (!RouteEndpointChainHold.IsEndpointHeldLive(endpoint, runUT, out SavedFlightHold.Answer hold))
                    return false;
                reason = RouteEndpointChainHold.FormatReason(hold.UntilUT);
                return true;
            }
            if (!RouteEndpointChainHold.AnyShipReturnedAfter(runUT)
                || !RouteEndpointResolver.TryResolveEndpoint(endpoint, out Vessel vessel, out _) || vessel == null
                || !RouteEndpointChainHold.ReturnedAfter(
                    vessel.persistentId, runUT, Planetarium.GetUniversalTime(), out double returnUT))
                return false;
            reason = RouteEndpointChainHold.FormatReason(returnUT);
            return true;
        }

        public bool CameBackSince(RouteEndpoint endpoint, int seenReturns, out double returnUT)
        {
            returnUT = double.NaN;
            return RouteEndpointChainHold.ReturnCount > seenReturns
                && RouteEndpointResolver.TryResolveEndpoint(endpoint, out Vessel vessel, out _) && vessel != null
                && RouteEndpointChainHold.CameBackSince(vessel.persistentId, seenReturns, out returnUT);
        }

        public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
        {
            // Same resolver as the bool-only overload above, but exposes the
            // <see cref="Vessel"/> so the delivery applier can decide between
            // the loaded (live <c>parts</c>) and unloaded
            // (<c>protoVessel.protoPartSnapshots</c>) write paths.
            return RouteEndpointResolver.TryResolveEndpoint(endpoint, out vessel, out reason);
        }

        public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall)
        {
            lackingResource = string.Empty;
            shortfall = 0.0;
            if (route == null)
            {
                lackingResource = "null-route";
                return false;
            }

            // Two INDEPENDENT provenances gate here (plan D10 / OQ5): the single
            // docked-origin (route.Origin: launched cargo / Space Center) and the
            // per-pickup-source set (loaded-en-route cargo, derived from the pickup
            // Stops). They are distinct - a resource launched from the origin is a
            // different unit from a resource loaded at a pickup window - so they do
            // NOT double-count. Gate the origin first (it owns the KSC / harvest
            // early returns), then ALWAYS gate the pickup sources (a KSC-origin or
            // harvest-origin route can still load cargo from a refinery/depot).
            // Both ask for what the stops have room for now, not for the recorded cargo.
            forecastRoute = route;
            forecast = ForecastNewRun(route);
            if (!OriginProvenanceHasCargo(route, forecast.OriginFrom(0), out lackingResource, out shortfall))
                return false;

            return route.JudgesLaunch
                || PickupSourcesHaveCargo(route, forecast, out lackingResource, out shortfall);
        }

        /// <summary>
        /// The single docked-origin provenance gate (M1/M2/M3): KSC origin passes
        /// (free), harvest origin passes (no physical source),
        /// otherwise resolve <see cref="Route.Origin"/> and gate all-or-nothing
        /// against <paramref name="due"/>, what the origin pays over the run. The
        /// per-pickup-source gate (<see cref="PickupSourcesHaveCargo"/>) runs as an
        /// independent provenance after it.
        /// </summary>
        private bool OriginProvenanceHasCargo(
            Route route, RouteCargoAmounts due, out string lackingResource, out double shortfall)
        {
            lackingResource = string.Empty;
            shortfall = 0.0;

            if (route.IsKscOrigin)
            {
                // KSC origin: per design section 6.1, KSC has unlimited cargo,
                // and a Space Center cycle is free (no funds are charged).
                return true;
            }

            if (route.IsHarvestOrigin)
            {
                // Harvest origin (M2, plan D7): the cargo was harvested en
                // route, so there is no physical source vessel to gate
                // against (the CostManifest is empty by construction).
                ParsekLog.VerboseRateLimited(Tag, "origin-harvest-" + route.Id,
                    $"OriginHasCargo: route {ShortIdForRoute(route)} harvest origin - " +
                    "no physical source to gate");
                return true;
            }

            // M1 un-stub: resolve the live origin vessel and gate
            // all-or-nothing (design D1/D3). The evaluator's step-5 endpoint check normally catches
            // a resolution miss first; this is the defensive re-resolve at
            // the cargo gate. A true-with-null-vessel resolution counts as a
            // miss (the probe would have nothing to read).
            bool originResolved = RouteEndpointResolver.TryResolveEndpoint(
                route.Origin, out Vessel originVessel, out string resolveReason);
            if (!originResolved || originVessel == null)
            {
                // Same labeling as ApplyOriginDebit: resolved-true-with-null-
                // vessel is "resolved-null-vessel" regardless of any reason
                // text, so the gate and debit sites log identically.
                string reason = originResolved
                    ? "resolved-null-vessel"
                    : (string.IsNullOrEmpty(resolveReason) ? "unknown" : resolveReason);
                lackingResource = "origin-unresolved:" + reason;
                ParsekLog.VerboseRateLimited(Tag, "origin-unresolved-" + route.Id,
                    $"OriginHasCargo: route {ShortIdForRoute(route)} origin unresolved (reason={reason})");
                return false;
            }

            // Capture the loaded gate ONCE and thread it into the probe so a
            // mid-tick load/unload flip cannot split the read across branches
            // (same contract as the delivery side's destinationIsLoaded).
            bool originIsLoaded = RouteOrchestrator.EndpointStoreIsLiveParts(originVessel);
            // Gate over the depot's OWN parts, the same scope the debit drains, so a craft
            // docked to the depot cannot make the gate pass on cargo it carries away
            // (ROUTE-DELIVERY-INTO-DOCKED-VISITOR).
            EndpointPartScope originScope = RouteEndpointPartScope.ForEndpoint(
                route, route.Origin, originVessel, originIsLoaded, "origin-gate");
            var probe = new LiveOriginCargoProbe(originVessel, originIsLoaded, originScope);
            // The propellant a circling run burns comes out of the same tanks, on top of the cargo.
            if (route.PendingCirclingFuel != null)
            {
                Dictionary<string, double> asked = route.PendingCirclingFuel;
                route.PendingCirclingFuel = RouteCirclingFuel.OfTanks(asked, probe.HasTankFor);
                if ((route.PendingCirclingFuel?.Count ?? 0) < asked.Count)
                    ParsekLog.InfoRateLimited(Tag, "circling-fuel-no-tank-" + route.Id,
                        $"CirclingFuel: route {ShortIdForRoute(route)} origin pid={originVessel.persistentId.ToString(IC)} " +
                        $"has no tank for all of [{RouteCirclingFuel.Describe(asked)}], charged: " +
                        RouteCirclingFuel.Describe(route.PendingCirclingFuel));
                due = due.With(route.PendingCirclingFuel);
            }
            // The origin is a physical store like any pickup source: net what OTHER
            // in-flight routes reserved on it for a later window, the same net
            // PickupSourcesHaveCargo applies (ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW).
            // Without it this route could drain cargo a competing
            // multi-stop route reserved here, leaving that route short.
            uint originPid = originVessel.persistentId;
            string routeId = route.Id;
            string runId = RouteOrchestrator.RunIdOfCheck(route);
            bool covered = RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                due.Resources, probe.ProbeResourceStored,
                name => RouteStore.OtherRoutesReservedFor(routeId, originPid, name, runId),
                out string shortResource, out double resourceShortfall,
                out bool escrowCausedShort, out double rawStored, out double nettedStored);
            if (!covered)
            {
                lackingResource = shortResource;
                string reservingRouteId = null;
                double reservedByRoute = 0.0;
                if (escrowCausedShort
                    && RouteStore.TryGetReservingRoute(originPid, shortResource, routeId,
                        out reservingRouteId, out reservedByRoute, runId))
                {
                    string reservingName = RouteStore.TryGetRoute(reservingRouteId, out Route reservingRoute)
                            && !string.IsNullOrEmpty(reservingRoute.Name)
                        ? reservingRoute.Name
                        : RouteIds.Short(reservingRouteId);
                    lackingResource = RoutePickupSourceGate.BuildReservedHoldToken(
                        originPid, originVessel.vesselName, shortResource, reservingName);
                }
                ParsekLog.VerboseRateLimited(Tag, "origin-short-cause-" + route.Id,
                    $"OriginHasCargo: route {ShortIdForRoute(route)} " +
                    $"short-cause={(escrowCausedShort ? "escrow" : "physical")} " +
                    $"pid={originPid.ToString(IC)} resource={shortResource} " +
                    $"raw={rawStored.ToString("R", IC)} netted={nettedStored.ToString("R", IC)} " +
                    $"reservingRouteId={(reservingRouteId != null ? RouteIds.Short(reservingRouteId) : "<none>")} " +
                    $"reservedByRoute={reservedByRoute.ToString("R", IC)}");
                // The missing AMOUNT is the only channel the number has (the
                // hold token is a legibility string, never parsed for a
                // magnitude), so thread it out to the caller alongside the name.
                shortfall = resourceShortfall;
                due.Resources.TryGetValue(shortResource, out double need);
                double have = need - resourceShortfall;
                ParsekLog.VerboseRateLimited(Tag, "origin-short-" + route.Id,
                    $"OriginHasCargo: route {ShortIdForRoute(route)} " +
                    $"origin={originVessel.vesselName ?? "<none>"} " +
                    $"pid={originVessel.persistentId.ToString(IC)} " +
                    $"short resource={shortResource} " +
                    $"have={have.ToString("R", IC)} " +
                    $"need={need.ToString("R", IC)} " +
                    $"path={(originIsLoaded ? "loaded" : "unloaded")}");
                return false;
            }

            // Stored parts all-or-nothing by IdentityHash (the KIND key), over the SAME
            // per-vessel loaded-gate capture as the resource gate so the count and the
            // eventual removal read the same loaded/unloaded branch.
            if (due.Parts.Count > 0)
            {
                var inventoryWriter = new LiveInventoryPickupWriter(originVessel, originIsLoaded, originScope);
                bool inventoryCovered = RouteOriginCargoCheck.HasRequiredInventory(
                    due.Parts,
                    hash => PartsNetOfOtherRoutes(routeId, runId, originPid, hash, inventoryWriter.CountStored(hash)),
                    out string shortIdentity, out int shortInventory);
                if (!inventoryCovered)
                {
                    // Legible token (never the bare hash when the manifest can
                    // name the part): "inventory:<partName>" for an absent or
                    // under-stocked part, "inventory-state:<partName>" when the
                    // origin holds EXTRA same-name parts under a DIFFERENT
                    // identity hash (near-miss: charge / fuel / contents drifted
                    // from the recorded cargo).
                    lackingResource = RouteOriginCargoCheck.BuildInventoryShortToken(
                        due.Parts, shortIdentity, shortInventory,
                        inventoryWriter.CountStoredByPartName, out int stateMismatchCount);
                    ParsekLog.VerboseRateLimited(Tag, "origin-inventory-short-" + route.Id,
                        $"OriginHasCargo: route {ShortIdForRoute(route)} " +
                        $"origin={originVessel.vesselName ?? "<none>"} " +
                        $"pid={originVessel.persistentId.ToString(IC)} " +
                        $"short inventory identity={shortIdentity} " +
                        $"shortBy={shortInventory.ToString(IC)} " +
                        $"token={lackingResource} " +
                        $"stateMismatchByName={stateMismatchCount.ToString(IC)} " +
                        $"path={(originIsLoaded ? "loaded" : "unloaded")}");
                    return false;
                }
            }
            return true;
        }

        /// <summary>The stored parts of one kind a route may rely on: what the vessel holds
        /// less what other runs in flight reserved there.</summary>
        private static int PartsNetOfOtherRoutes(string routeId, string runId, uint pid, string identityHash, int stored)
        {
            return (int)Math.Round(RoutePickupSourceGate.NettedAvailable(stored,
                RouteStore.OtherRoutesReservedFor(routeId, pid, RouteOrchestrator.PartEscrowKey(identityHash), runId)));
        }

        /// <summary>
        /// M4b Phase B1 (plan D10 / OQ5): the per-PICKUP-SOURCE all-or-nothing
        /// dispatch gate, derived from the route's pickup <see cref="RouteStop"/>s
        /// (NO new persisted Route field). Resolves each pickup stop's endpoint to
        /// a live vessel, GROUPS the stops by resolved pid (one source vessel may
        /// back several windows - OQ6), SUMS what the run takes there per pid, captures
        /// the loaded-gate (<see cref="RouteOrchestrator.EndpointStoreIsLiveParts(Vessel)"/>) ONCE per resolved
        /// vessel, and gates each source via the pure
        /// <see cref="RoutePickupSourceGate"/>. ALL sources must cover; the FIRST
        /// short source (ordered by the source's earliest dock UT) names the source
        /// in the hold token. Logs a per-gate summary (sources are few/bounded).
        /// </summary>
        private bool PickupSourcesHaveCargo(
            Route route, RouteRunForecast run, out string lackingResource, out double shortfall)
        {
            lackingResource = string.Empty;
            shortfall = 0.0;

            // Cache resolved vessels per pid across this gate call so two pickup
            // windows against the same craft-baked pid resolve + capture the
            // loaded-gate ONCE (the loaded-gate is NEVER hoisted across vessels).
            var resolvedByEndpoint = new Dictionary<uint, RoutePickupSourceGate.PickupSourceResolution>();

            // M6 escrow-hold legibility: the reserving-route lookup below captures
            // the winning competitor's id + amount so the post-evaluate
            // classification log line can name them (the gate itself stays pure
            // and non-logging; Evaluate consults the lookup at most once per
            // evaluation, on the first escrow-caused resource short).
            string escrowReservingRouteId = null;
            double escrowReservedAmount = 0.0;

            RoutePickupSourceGate.PickupSourceResolution Resolver(RouteEndpoint endpoint)
            {
                uint cacheKey = endpoint.VesselPersistentId;
                if (cacheKey != 0u
                    && resolvedByEndpoint.TryGetValue(cacheKey, out var cached))
                    return cached;

                bool resolved = RouteEndpointResolver.TryResolveEndpoint(
                    endpoint, out Vessel vessel, out string reason);
                RoutePickupSourceGate.PickupSourceResolution result;
                if (!resolved || vessel == null)
                {
                    string r = resolved
                        ? "resolved-null-vessel"
                        : (string.IsNullOrEmpty(reason) ? "unknown" : reason);
                    result = RoutePickupSourceGate.PickupSourceResolution.Miss(r);
                }
                else
                {
                    // Capture the loaded-gate ONCE for THIS vessel and bake it into
                    // both readers.
                    bool isLoaded = RouteOrchestrator.EndpointStoreIsLiveParts(vessel);
                    EndpointPartScope sourceScope = RouteEndpointPartScope.ForEndpoint(
                        route, endpoint, vessel, isLoaded, "pickup-gate");
                    var probe = new LiveOriginCargoProbe(vessel, isLoaded, sourceScope);
                    var inventoryWriter = new LiveInventoryPickupWriter(vessel, isLoaded, sourceScope);

                    // M4b Phase B2 escrow NET (plan D11): the amount THIS route may
                    // rely on = live stored MINUS the sum of reservations held by
                    // OTHER routes on this pid+resource (a route never subtracts its
                    // OWN reservation - it owns what it reserved). This is the
                    // competing-route protection: a higher-priority route that
                    // reserved from this source at dispatch (before its physical
                    // debit) reduces what every OTHER route sees, so two routes
                    // cannot double-claim the same tank. Pure RAM (RouteStore reads
                    // only its escrow dict, never ERS/ELS), so the grep gate stays
                    // green. NET is a no-op until something reserves (B3): in B2 the
                    // escrow is always empty in production, so this is
                    // byte-behaviour-identical to B1.
                    uint sourcePid = vessel.persistentId;
                    string routeId = route.Id;
                    string runId = RouteOrchestrator.RunIdOfCheck(route);
                    Func<string, double> liveReader = probe.ProbeResourceStored;
                    Func<string, double> nettedReader = name =>
                    {
                        double live = liveReader(name);
                        double reservedByOthers =
                            RouteStore.OtherRoutesReservedFor(routeId, sourcePid, name, runId);
                        // The net itself is the pure RoutePickupSourceGate.NettedAvailable
                        // (same expression, one definition): its doc comment carries the
                        // pre-image identity the headless tests pin, so the live reader and
                        // the tests cannot drift apart.
                        return RoutePickupSourceGate.NettedAvailable(live, reservedByOthers);
                    };

                    // M6 escrow-hold legibility: thread the RAW (un-netted) reader
                    // plus a reserving-route display-name lookup into the gate so
                    // an escrow-caused short names the competing route instead of
                    // claiming the depot is physically empty. The lookup resolves
                    // the LARGEST competing reservation for (pid, resource) via
                    // RouteStore (pure RAM, same own-route exclusion as the net)
                    // and prefers the route's player-visible Name, falling back to
                    // the short id when unnamed.
                    Func<string, string> reservingRouteNameLookup = name =>
                    {
                        if (!RouteStore.TryGetReservingRoute(sourcePid, name, routeId,
                                out string reservingRouteId, out double reservedAmount, runId))
                            return null;
                        escrowReservingRouteId = reservingRouteId;
                        escrowReservedAmount = reservedAmount;
                        return RouteStore.TryGetRoute(reservingRouteId, out Route reservingRoute)
                                && !string.IsNullOrEmpty(reservingRoute.Name)
                            ? reservingRoute.Name
                            : RouteIds.Short(reservingRouteId);
                    };

                    // Keyed by scope too: two pickup endpoints docked into one composite
                    // are read (and later debited) through disjoint part sets, so they
                    // must not be summed against one source's readers.
                    result = RoutePickupSourceGate.PickupSourceResolution.Ok(
                        sourcePid,
                        vessel.vesselName,
                        nettedReader,
                        hash => PartsNetOfOtherRoutes(routeId, runId, sourcePid, hash, inventoryWriter.CountStored(hash)),
                        liveReader,
                        reservingRouteNameLookup)
                        .WithPartScopeKey(EndpointPartScope.KeyOf(sourceScope));
                }

                if (cacheKey != 0u)
                    resolvedByEndpoint[cacheKey] = result;
                return result;
            }

            bool built = RoutePickupSourceGate.TryBuildSourceGroups(
                route, run, Resolver,
                out List<RoutePickupSourceGate.PickupSourceGroup> groups,
                out string unresolvedReason);

            if (!built)
            {
                lackingResource = "pickup-source-unresolved:" + unresolvedReason;
                ParsekLog.VerboseRateLimited(Tag, "pickup-source-unresolved-" + route.Id,
                    $"PickupSourcesHaveCargo: route {ShortIdForRoute(route)} " +
                    $"pickup source endpoint unresolved (reason={unresolvedReason})");
                return false;
            }

            if (groups.Count == 0)
            {
                // Delivery only, or no stop has room for what the sources give.
                ParsekLog.VerboseRateLimited(Tag, "pickup-source-none-" + route.Id,
                    $"PickupSourcesHaveCargo: route {ShortIdForRoute(route)} nothing asked of a pickup source - eligible");
                return true;
            }

            RoutePickupSourceGate.GateResult result = RoutePickupSourceGate.Evaluate(groups);

            // Per-gate summary (sources are bounded, so per-source lines are OK).
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                bool isShort = !result.Covered && g.ResolvedPid == result.ShortSourcePid;
                ParsekLog.VerboseRateLimited(Tag, "pickup-source-" + route.Id + "-" + g.ResolvedPid,
                    $"PickupSourcesHaveCargo: route {ShortIdForRoute(route)} " +
                    $"source pid={g.ResolvedPid.ToString(IC)} " +
                    $"name={g.VesselName ?? "<none>"} " +
                    $"resources={g.SummedResourceManifest.Count.ToString(IC)} " +
                    $"inventory={g.SummedInventoryManifest.Count.ToString(IC)} " +
                    $"decision={(isShort ? "short" : "cover")}");
            }

            if (!result.Covered)
            {
                lackingResource = result.ShortHoldToken;
                // Thread the gate's measured shortfall out to the evaluator so the
                // player-facing hold can say HOW MUCH is missing. Inventory shorts
                // carry a stored-part COUNT in GateResult.Shortfall, which is not a
                // resource amount, so they report 0 (the "unknown" contract value).
                shortfall = result.InventoryShort ? 0.0 : result.Shortfall;
                ParsekLog.VerboseRateLimited(Tag, "pickup-source-gate-short-" + route.Id,
                    $"PickupSourcesHaveCargo: route {ShortIdForRoute(route)} " +
                    $"all-or-nothing FAIL first-short source pid={result.ShortSourcePid.ToString(IC)} " +
                    $"name={result.ShortSourceName ?? "<none>"} " +
                    $"short={result.ShortResource} " +
                    $"shortfall={result.Shortfall.ToString("R", IC)} " +
                    $"inventory={result.InventoryShort.ToString(IC)} " +
                    $"sources={groups.Count.ToString(IC)}");

                // M6 escrow-hold legibility: one classification line per gate
                // evaluation (rate-limited; this runs ~1Hz per blocked route).
                // cause=escrow means the depot physically covers the need and only
                // competing reservations explain the shortfall (the hold token
                // names the reserving route); cause=physical covers everything
                // else. Inventory shorts skip the line - no inventory escrow
                // exists, so raw/netted amounts would be meaningless there.
                if (!result.InventoryShort)
                {
                    ParsekLog.VerboseRateLimited(Tag, "pickup-source-short-cause-" + route.Id,
                        $"PickupSourcesHaveCargo: route {ShortIdForRoute(route)} " +
                        $"short-cause={(result.EscrowShort ? "escrow" : "physical")} " +
                        $"pid={result.ShortSourcePid.ToString(IC)} " +
                        $"resource={result.ShortResource} " +
                        $"raw={result.ShortRawStored.ToString("R", IC)} " +
                        $"netted={result.ShortNettedStored.ToString("R", IC)} " +
                        $"reservingRouteId={(escrowReservingRouteId != null ? RouteIds.Short(escrowReservingRouteId) : "<none>")} " +
                        $"reservedByRoute={escrowReservedAmount.ToString("R", IC)}");
                }
                return false;
            }

            ParsekLog.VerboseRateLimited(Tag, "pickup-source-gate-ok-" + route.Id,
                $"PickupSourcesHaveCargo: route {ShortIdForRoute(route)} " +
                $"all {groups.Count.ToString(IC)} pickup source(s) cover - eligible");
            return true;
        }

        public bool DestinationHasCapacity(Route route, out string fullResource)
        {
            fullResource = string.Empty;
            if (route == null)
                return true;

            RouteRunForecast run = ReferenceEquals(forecastRoute, route) ? forecast : ForecastNewRun(route);
            forecastRoute = null;
            forecast = null;
            if (RouteDestinationCapacityCheck.HasRoom(run, out string fullToken, out int fullStopIndex))
            {
                ParsekLog.VerboseRateLimited(Tag,
                    "route-destcap-" + route.Id,
                    $"DestinationHasCapacity: route {ShortIdForRoute(route)} some cargo fits");
                return true;
            }

            fullResource = fullToken;
            ParsekLog.VerboseRateLimited(Tag,
                "route-destcap-full-" + route.Id,
                $"DestinationHasCapacity: route {ShortIdForRoute(route)} destination FULL " +
                $"stop={fullStopIndex.ToString(IC)} short={fullToken} - nothing fits at any stop, holding the run");
            return false;
        }

        public bool RouteHasValidSourcesInErs(Route route)
        {
            if (route == null || route.SourceRefs == null || route.SourceRefs.Count == 0)
                return false;

            EnsureErsBuilt();
            if (ersById == null) return false;

            for (int i = 0; i < route.SourceRefs.Count; i++)
            {
                var sref = route.SourceRefs[i];
                if (sref == null || string.IsNullOrEmpty(sref.RecordingId))
                    return false;
                if (!ersById.ContainsKey(sref.RecordingId))
                    return false;
            }
            return true;
        }

        private void EnsureErsBuilt()
        {
            if (ersBuilt) return;
            ersBuilt = true;
            var ers = RouteOrchestrator.SafeComputeErs();
            if (ers == null) return;
            ersById = new Dictionary<string, Recording>(StringComparer.Ordinal);
            for (int i = 0; i < ers.Count; i++)
            {
                var rec = ers[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                ersById[rec.RecordingId] = rec;
            }
        }

        private static string ShortIdForRoute(Route route)
        {
            return RouteIds.Short(route);
        }
    }
}
