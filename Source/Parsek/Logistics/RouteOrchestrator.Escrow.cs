using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    // Cycle escrow: reserving a cycle's pickup, re-establishing escrow for unfired windows and in-flight cycles after a load, releasing a window's escrow and the escrow source.
    internal static partial class RouteOrchestrator
    {
        // =====================================================================
        // The reserve / release ESCROW lifecycle of a run in flight (M4b B3, plan D10/D11 /
        // OQ7; owner ruling 2026-12-23: the origin pays at each stop, so a later stop's share
        // stays in the origin and is held against other routes until the ship gets there).
        // RESERVE at dispatch what the run's pickup sources and its origin still have to give
        // with the room the stops have now; after each window DROP it and reserve again for the
        // windows still ahead. The reservation is dropped when the run ends, on every quiet
        // transition and on a scene change. It is RAM only and keyed on the SAME resolved pid
        // the dispatch gates net on.
        // =====================================================================

        /// <summary>
        /// (M4b B3) RESERVE the cargo the windows of cycle <paramref name="cycleId"/> that
        /// <paramref name="isAhead"/> accepts still take from vessels: each pickup source's
        /// share and the origin's later payments, on the pid each resolves to
        /// (<see cref="ResolveEscrowSourcePid"/>). A competing route gating the same vessel
        /// then sees that much less. A pickup source that does not resolve reserves nothing at
        /// all (the gate already held such a cycle). <paramref name="contextTag"/> names the
        /// call site in the log.
        /// </summary>
        internal static void ReserveCycleEscrow(
            Route route, double currentUT, IRouteRuntimeEnvironment env, string cycleId,
            Func<RouteStop, bool> isAhead, string contextTag)
        {
            if (route == null || string.IsNullOrEmpty(route.Id)
                || route.Stops == null || route.Stops.Count == 0)
                return;

            int firstAhead = route.Stops.FindIndex(stop => stop != null && isAhead(stop));
            if (firstAhead < 0)
                return;
            RouteRunCargo cargo = RouteRunCargo.FromRows(
                route, cycleId, RouteEventLog.RowsForCycle(route.Id, cycleId));
            RouteRunForecast forecast = RouteRunRoomReader.Forecast(route, cargo, firstAhead, env, "reserve");

            List<KeyValuePair<uint, RouteCargoAmounts>> reservations =
                TakesFromSources(route, forecast, isAhead, env, out int unresolvedStop);
            if (reservations == null)
            {
                ParsekLog.VerboseRateLimited(Tag, "escrow-reserve-unresolved-" + route.Id,
                    $"ReserveCycleEscrow: route {ShortIdForLog(route)} cycle={cycleId} " +
                    $"context={contextTag} stop={unresolvedStop.ToString(IC)} pickup source unresolved - reserved nothing");
                return;
            }

            RouteStore.OpenRouteEscrow(route.Id, cycleId);
            if (reservations.Count == 0)
                return;

            int reservedEntries = Reserve(route.Id, cycleId, reservations, out int sources);
            ParsekLog.Verbose(Tag,
                $"ReserveCycleEscrow: route {ShortIdForLog(route)} cycle={cycleId} " +
                $"context={contextTag} reservedSources={sources.ToString(IC)} " +
                $"reservedResourceEntries={reservedEntries.ToString(IC)} at ut={currentUT.ToString("R", IC)}");
        }

        /// <summary>
        /// What the stops of <paramref name="forecast"/> that <paramref name="isAhead"/> accepts take
        /// from each source vessel, and what the origin still pays. Null when a pickup source does not
        /// resolve (<paramref name="unresolvedStop"/>).
        /// </summary>
        private static List<KeyValuePair<uint, RouteCargoAmounts>> TakesFromSources(
            Route route, RouteRunForecast forecast, Func<RouteStop, bool> isAhead,
            IRouteRuntimeEnvironment env, out int unresolvedStop)
        {
            unresolvedStop = -1;
            var takes = new List<KeyValuePair<uint, RouteCargoAmounts>>();
            for (int i = forecast.FromStop; i < route.Stops.Count; i++)
            {
                RouteStop stop = route.Stops[i];
                RouteCargoAmounts pickup = stop != null && isAhead(stop) ? forecast.PickupAt(i) : null;
                if (pickup == null || pickup.IsEmpty)
                    continue;
                uint pid = ResolveEscrowSourcePid(stop.Endpoint, env);
                if (pid == 0u)
                {
                    unresolvedStop = i;
                    return null;
                }
                takes.Add(new KeyValuePair<uint, RouteCargoAmounts>(pid, pickup));
            }
            RouteCargoAmounts payments = forecast.OriginFrom(forecast.FromStop);
            uint originPid = payments.IsEmpty ? 0u : ResolveEscrowSourcePid(route.Origin, env);
            if (originPid != 0u)
                takes.Add(new KeyValuePair<uint, RouteCargoAmounts>(originPid, payments));
            return takes;
        }

        // Reserves the amounts for one run; returns the number of entries.
        private static int Reserve(
            string routeId, string runId, List<KeyValuePair<uint, RouteCargoAmounts>> takes, out int sources)
        {
            var pids = new HashSet<uint>();
            int entries = 0;
            foreach (KeyValuePair<uint, RouteCargoAmounts> r in takes)
            {
                pids.Add(r.Key);
                foreach (KeyValuePair<string, double> kv in r.Value.Resources)
                {
                    RouteStore.ReserveCargo(routeId, r.Key, kv.Key, kv.Value, runId);
                    entries++;
                }
                foreach (InventoryPayloadItem part in r.Value.Parts)
                {
                    RouteStore.ReserveCargo(
                        routeId, r.Key, PartEscrowKey(part.IdentityHash), part.Quantity, runId);
                    entries++;
                }
            }
            sources = pids.Count;
            return entries;
        }

        /// <summary>
        /// After a window of a run that has more ahead: what it took is gone from its vessels
        /// and the stops' room has moved, so the reservation is made again for the windows of
        /// cycle <paramref name="cycleIndex"/> still ahead.
        /// </summary>
        private static void ReserveAgainForWindowsAhead(
            Route route, double currentUT, IRouteRuntimeEnvironment env, string cycleId, long cycleIndex)
        {
            RouteStore.DropRouteEscrow(route.Id, reservedAgain: true, runId: cycleId);
            ReserveCycleEscrow(route, currentUT, env, cycleId,
                stop => stop.LastFiredCycleIndex < cycleIndex, "window-fired");
        }

        /// <summary>The escrow key of a stored part, beside the bare resource names.</summary>
        internal static string PartEscrowKey(string identityHash) => "stored-part:" + identityHash;

        /// <summary>
        /// How much of <paramref name="stored"/> on vessel <paramref name="pid"/> route
        /// <paramref name="routeId"/> may take: what it reserved itself, and past that only what
        /// no other run in flight has reserved. The stop's room may have grown since the run
        /// reserved, so what it wants can be more than it holds. <paramref name="runId"/> tells the
        /// route's ships apart (null = all of them as one).
        /// </summary>
        internal static double TakeableFrom(
            string routeId, uint pid, string escrowKey, double stored, string runId = null)
        {
            double reservedByOthers = RouteStore.OtherRoutesReservedFor(routeId, pid, escrowKey, runId);
            if (!(reservedByOthers > 0.0))
                return stored;
            double ownShare = Math.Min(stored, RouteStore.ReservedByRoute(routeId, pid, escrowKey, runId));
            return Math.Max(ownShare, RoutePickupSourceGate.NettedAvailable(stored, reservedByOthers));
        }

        /// <summary>A vessel's stored amounts as far as one route may take them
        /// (<see cref="TakeableFrom"/>).</summary>
        private sealed class TakeableCargoProbe : IOriginCargoProbe
        {
            private readonly IOriginCargoProbe inner;
            private readonly string routeId;
            private readonly uint pid;
            private readonly string runId;

            internal TakeableCargoProbe(IOriginCargoProbe inner, string routeId, uint pid, string runId)
            {
                this.runId = runId;
                this.inner = inner;
                this.routeId = routeId;
                this.pid = pid;
            }

            public double ProbeResourceStored(string resourceName) =>
                TakeableFrom(routeId, pid, resourceName, inner.ProbeResourceStored(resourceName), runId);
        }

        /// <summary>
        /// (M4b B3 C1) RE-ESTABLISH this cycle's cargo escrow from the still-UN-FIRED
        /// pickup windows on a <c>dispatchAlready</c> resume - honoring OQ7/D11's
        /// "the reserve is recomputed from pending route state on the next Tick".
        /// After a within-game scene switch (<c>ClearAllEscrow</c>) or a reload
        /// (escrow is RAM-only) lands MID-cycle, the cycle resumes with its dispatch
        /// already in the route event log, so <see cref="ReserveCycleEscrow"/>
        /// at dispatch does NOT re-run and the un-fired window's hold would be silently
        /// lost - a competing route could then drain the source in the gap (violating
        /// 19.2.5 strand-protection). This re-reserves ONLY the windows of cycle
        /// <paramref name="cycleIndex"/> whose <see cref="RouteStop.LastFiredCycleIndex"/>
        /// is still <c>&lt; cycleIndex</c> (a window already debited+released this cycle
        /// has its hold consumed and must NOT be re-reserved, else double).
        ///
        /// <para>Called from the tick pre-pass
        /// (<see cref="ReEstablishInFlightCycleEscrow"/>), which covers the gap ticks
        /// with no due window, and again from the dispatchAlready branch as a
        /// backstop.</para>
        ///
        /// <para><b>IDEMPOTENT:</b> runs ONLY when the route has no open escrow
        /// (<see cref="RouteStore.HasOpenEscrow"/> is false - i.e. a clear/reload dropped
        /// it). A normal in-session resume (no clear happened) still holds its
        /// reservation, so this short-circuits and does NOT re-reserve (no
        /// double-reserve). The C2 cycle-complete <see cref="RouteStore.DropRouteEscrow"/>
        /// then drops whatever this re-established when the cycle finishes.</para>
        /// </summary>
        internal static void ReEstablishEscrowForUnfiredWindows(
            Route route, double currentUT, IRouteRuntimeEnvironment env, string cycleId, long cycleIndex)
        {
            if (route == null || string.IsNullOrEmpty(route.Id))
                return;

            // Idempotency guard: only re-establish when the escrow was CLEARED (a
            // scene-switch ClearAllEscrow / a reload). A normal in-session resume
            // still holds its reservation -> skip (no double-reserve).
            if (RouteStore.HasOpenEscrow(route.Id, cycleId))
                return;

            ReserveCycleEscrow(route, currentUT, env, cycleId,
                stop => stop.LastFiredCycleIndex < cycleIndex, "resume-reestablish");
        }

        /// <summary>
        /// Pure: the loop-cycle index of the route's IN-FLIGHT multi-stop cycle, i.e.
        /// one whose dispatch fired and at least one window fired, but whose last dock
        /// has not been reached. A fired window snaps its stop's
        /// <see cref="RouteStop.LastFiredCycleIndex"/> to the cycle, while
        /// <see cref="Route.LastObservedLoopCycleIndex"/> snaps only at cycle complete
        /// (or a blocked / modulo skip, which snaps every stop too), so the cycle is in
        /// flight exactly when the highest stop cursor is ahead of the route marker.
        /// Also requires an un-fired stop of that cycle that takes cargo from a vessel: a
        /// pickup, or a delivery the origin pays for (the only windows that hold escrow).
        /// Single-stop routes return false (no gap).
        /// </summary>
        internal static bool TryGetInFlightMultiStopCycle(Route route, out long cycleIndex)
        {
            cycleIndex = -1;
            if (route == null || route.Stops == null || route.Stops.Count < 2)
                return false;

            long maxFired = long.MinValue;
            for (int i = 0; i < route.Stops.Count; i++)
            {
                RouteStop s = route.Stops[i];
                if (s != null && s.LastFiredCycleIndex > maxFired)
                    maxFired = s.LastFiredCycleIndex;
            }
            if (maxFired < 0 || maxFired <= route.LastObservedLoopCycleIndex)
                return false;

            for (int i = 0; i < route.Stops.Count; i++)
            {
                RouteStop s = route.Stops[i];
                if (s != null && s.LastFiredCycleIndex < maxFired
                    && (HasCargo(s.PickupManifest, s.InventoryPickupManifest)
                        || (RouteRunCargo.OriginPays(route)
                            && HasCargo(s.DeliveryManifest, s.InventoryDeliveryManifest))))
                {
                    cycleIndex = maxFired;
                    return true;
                }
            }
            return false;
        }

        private static bool HasCargo(Dictionary<string, double> resources, List<InventoryPayloadItem> parts)
        {
            return (resources != null && resources.Count > 0) || (parts != null && parts.Count > 0);
        }

        /// <summary>
        /// Tick pre-pass (ROUTE-ESCROW-LOST-ON-SCENE-SWITCH): re-establish the cargo
        /// escrow of every ghost-driving route with an in-flight multi-stop cycle whose
        /// reservation was dropped (a scene-switch <c>ClearAllEscrow</c>, or a reload:
        /// escrow is RAM-only). Runs before any route is processed and does not need
        /// the route's loop unit or a due window, so the hold is back before a
        /// competing route can gate on the source in the dispatch-to-window gap.
        /// Cheap checks first; the event-log read (the cycle's dispatch row, which proves
        /// the cycle is open under <c>cycle-{C+S}</c>) runs only for a route that is in
        /// flight AND holds no escrow. Idempotent through
        /// <see cref="ReEstablishEscrowForUnfiredWindows"/>'s open-escrow guard.
        /// Returns the number of routes whose escrow was re-established.
        /// </summary>
        internal static int ReEstablishInFlightCycleEscrow(
            IList<Route> routes, double currentUT, IRouteRuntimeEnvironment env)
        {
            if (routes == null || routes.Count == 0)
                return 0;

            int reestablished = 0;
            for (int i = 0; i < routes.Count; i++)
            {
                Route route = routes[i];
                if (route == null || string.IsNullOrEmpty(route.Id))
                    continue;
                if (!RouteStatusPolicy.GhostDriving(route.Status))
                    continue;
                if (!TryGetInFlightMultiStopCycle(route, out long cycleIndex))
                    continue;
                string cycleId = NextCycleId(route);
                if (RouteStore.HasOpenEscrow(route.Id, cycleId))
                    continue;

                try
                {
                    // 0 = the cycle-stable dispatch carrier stop index FlyMultiStopWindow writes.
                    if (!IsDispatchAlreadyLogged(route.Id, cycleId, 0))
                    {
                        ParsekLog.VerboseRateLimited(Tag, "escrow-prepass-nodispatch-" + route.Id,
                            $"ReEstablishInFlightCycleEscrow: route {ShortIdForLog(route)} cycle={cycleId} " +
                            $"cycleIdx={cycleIndex.ToString(IC)} looks in flight but has no dispatch row - skipped",
                            5.0);
                        continue;
                    }

                    ReEstablishEscrowForUnfiredWindows(route, currentUT, env, cycleId, cycleIndex);
                    if (RouteStore.HasEscrow(route.Id))
                    {
                        reestablished++;
                        ParsekLog.Info(Tag,
                            $"ReEstablishInFlightCycleEscrow: route {ShortIdForLog(route)} cycle={cycleId} " +
                            $"cycleIdx={cycleIndex.ToString(IC)} escrow re-established for un-fired windows " +
                            $"at ut={currentUT.ToString("R", IC)}");
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag,
                        $"ReEstablishInFlightCycleEscrow: route {ShortIdForLog(route)} threw " +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
            return reestablished;
        }

        /// <summary>
        /// (M4b B3) RELEASE one pickup window's escrow portion AFTER its physical
        /// debit fires (or when the window endpoint is lost mid-cycle, OQ4: the cargo
        /// was not taken, so the hold is freed without debiting). Releases the
        /// amounts the window asked its source for against the SAME resolved pid the reserve keyed on (<paramref name="resolvedPid"/> -
        /// the pid <see cref="ApplyPickupDebit"/> resolved, or the escrow-resolve pid
        /// on the unresolved-debit path). A no-op against an empty escrow (e.g.
        /// after a reload, where the escrow was not persisted - the reserve is
        /// recomputed from pending state on the live session only).
        /// </summary>
        internal static void ReleaseWindowEscrow(
            Route route, RouteCargoAmounts taken, uint resolvedPid, string cycleId, string contextTag)
        {
            if (route == null || string.IsNullOrEmpty(route.Id) || taken == null)
                return;
            if (resolvedPid == 0u)
                return; // unresolved pid - nothing was reserved against pid 0 (reserve skips it too)

            int releasedEntries = 0;
            foreach (KeyValuePair<string, double> kv in taken.Resources)
            {
                RouteStore.ReleaseCargo(route.Id, resolvedPid, kv.Key, kv.Value, cycleId);
                releasedEntries++;
            }
            foreach (InventoryPayloadItem part in taken.Parts)
            {
                RouteStore.ReleaseCargo(
                    route.Id, resolvedPid, PartEscrowKey(part.IdentityHash), part.Quantity, cycleId);
                releasedEntries++;
            }

            if (releasedEntries > 0)
            {
                ParsekLog.Verbose(Tag,
                    $"ReleaseWindowEscrow: route {ShortIdForLog(route)} cycle={cycleId} " +
                    $"pid={resolvedPid.ToString(IC)} releasedResourceEntries={releasedEntries.ToString(IC)} " +
                    $"context={contextTag ?? "<none>"}");
            }
        }

        /// <summary>
        /// (M4b B3) Resolve a pickup-source endpoint to the SAME live pid the B1 gate
        /// and <see cref="ApplyPickupDebit"/> resolve to. Production resolves the live
        /// vessel via the env and returns its <c>persistentId</c> (exactly what
        /// <c>OriginVesselPid</c> on the debit outcome carries). When the env cannot
        /// return a live vessel (headless test env, or an off-Unity context), fall
        /// back to the endpoint's craft-baked <see cref="RouteEndpoint.VesselPersistentId"/>
        /// so the reserve and the release key on the same pid the test seam's
        /// <c>OriginVesselPid</c> reports. Returns 0 when neither resolves.
        /// </summary>
        private static uint ResolveEscrowSourcePid(RouteEndpoint endpoint, IRouteRuntimeEnvironment env)
        {
            if (env != null)
            {
                try
                {
                    if (env.TryResolveEndpointVessel(endpoint, out Vessel vessel, out _)
                        && vessel != null)
                        return vessel.persistentId;
                }
                catch (Exception ex)
                {
                    ParsekLog.Verbose(Tag,
                        $"ResolveEscrowSourcePid: env resolve threw {ex.GetType().Name}: {ex.Message}; " +
                        "falling back to endpoint baked pid");
                }
            }
            // Fallback: the craft-baked endpoint pid. This matches the pid the headless
            // test path's PickupDebitApplierForTesting returns as OriginVesselPid, so
            // reserve and release key identically.
            return endpoint.VesselPersistentId;
        }
    }
}
