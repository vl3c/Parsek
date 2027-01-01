using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    // Priority at a shared depot (owner 2027-01-01, design 6.5 rule 9): what a depot keeps for the more important
    // routes that load from it, read from the live depot and every running route. The rule itself is RouteKeptCargo.
    // The start depot is asked at the launch and never again, or a ship on its way would lose the cargo promised
    // to it; a depot on the way is asked at the run's first dock, and a ship on its way there holds nothing in it
    // against a more important route until then.
    internal static partial class RouteOrchestrator
    {
        /// <summary>A depot the asking run loads at, with the loads it keeps.</summary>
        private sealed class KeptDepot
        {
            internal uint Pid;
            internal string Name;
            internal EndpointPartScope Scope;
            internal bool IsStart;
            internal Dictionary<string, double> Takes;
            internal Dictionary<string, double> Brings;
            internal readonly List<RouteKeptCargo.ImportantLoad> Claims = new List<RouteKeptCargo.ImportantLoad>();
            internal readonly RouteKeptCargo.DepotCargo Cargo = new RouteKeptCargo.DepotCargo();
            internal Func<string, bool> HasTankFor;
            /// <summary>The stored parts by their key, to count and to name them.</summary>
            internal readonly Dictionary<string, InventoryPayloadItem> Parts =
                new Dictionary<string, InventoryPayloadItem>(StringComparer.Ordinal);
        }

        // More stored parts than any depot holds: how many of a kind still fit is asked up to this.
        private const int MostPartsAsked = 1000;

        /// <summary>
        /// What the depots of <paramref name="self"/> keep for more important routes: its start at a launch, the
        /// depots on its way at its first dock. Null when nothing is kept, and at once when no running route has a
        /// higher number. Call it before anything is reserved for the check: it asks which ships will fly.
        /// The ship that asks, <paramref name="cycle"/>, is none of those that fill a station on their way.
        /// </summary>
        private static List<KeptDepot> ReadKeptCargo(
            LoopRouteRun self, long cycle, double ut, IRouteRuntimeEnvironment env, bool atLaunch)
        {
            List<Route> above = MoreImportantRoutes(self.Route);
            if (above == null)
                return null;
            List<KeptDepot> depots = DepotsAsked(self.Route, env, atLaunch);
            if (depots.Count == 0)
                return null;
            bool any = false;
            foreach (Route route in above)
            {
                try
                {
                    any |= AddKeptLoads(route, depots, self, cycle, ut, env);
                }
                catch (Exception ex)
                {
                    ParsekLog.WarnRateLimited(Tag, "kept-cargo-" + route.Id,
                        $"KeptCargo: route {ShortIdForLog(route)} threw {ex.GetType().Name}: {ex.Message} " +
                        "- nothing kept for it", 60.0);
                }
            }
            return any ? depots : null;
        }

        // The running loop routes with a higher number, the most important first; null when there are none. Not the
        // partner of a linked pair (older saves): the two take turns, so a load kept for it could stop both for good.
        private static List<Route> MoreImportantRoutes(Route self)
        {
            List<Route> above = null;
            IReadOnlyList<Route> routes = RouteStore.CommittedRoutes;
            for (int i = 0; i < routes.Count; i++)
            {
                Route route = routes[i];
                if (route != null && route.DispatchPriority < self.DispatchPriority
                    && (string.IsNullOrEmpty(self.LinkedRouteId) || route.Id != self.LinkedRouteId)
                    && route.IsLoopRoute && RouteStatusPolicy.GhostDriving(route.Status))
                    (above ?? (above = new List<Route>())).Add(route);
            }
            above?.Sort(CompareRoutesForTick);
            return above;
        }

        private static List<KeptDepot> DepotsAsked(Route route, IRouteRuntimeEnvironment env, bool atLaunch)
        {
            var depots = new List<KeptDepot>();
            uint startPid = 0u;
            if (RouteRunCargo.OriginPays(route) && TryReadDepot(route, route.Origin, env, out KeptDepot start))
            {
                startPid = start.Pid;
                start.IsStart = true;
                if (atLaunch)
                    depots.Add(start);
            }
            for (int i = 0; !atLaunch && i < route.Stops.Count; i++)
            {
                RouteStop stop = route.Stops[i];
                if (stop != null && HasCargo(stop.PickupManifest, stop.InventoryPickupManifest)
                    && TryReadDepot(route, stop.Endpoint, env, out KeptDepot depot) && depot.Pid != startPid
                    && !depots.Exists(d => d.Pid == depot.Pid && RouteRoomClaims.Overlap(d.Scope, depot.Scope)))
                    depots.Add(depot);
            }
            if (depots.Count > 0)
            {
                RouteRunForecast whole = RouteRunCargo.NewRun(route).Forecast(0, null);
                foreach (KeptDepot depot in depots)
                {
                    depot.Takes = LoadAt(route, whole, depot, env, start: true, pickups: true);
                    depot.Brings = new Dictionary<string, double>(StringComparer.Ordinal);
                    for (int i = 0; i < route.Stops.Count; i++)
                        if (route.Stops[i] != null && IsAt(route, route.Stops[i].Endpoint, depot, env))
                            AddAmounts(depot.Brings, whole.DeliveredAt(i), depot);
                }
            }
            return depots;
        }

        private static bool TryReadDepot(
            Route route, RouteEndpoint endpoint, IRouteRuntimeEnvironment env, out KeptDepot depot)
        {
            depot = null;
            if (!env.TryResolveEndpointVessel(endpoint, out Vessel vessel, out _) || vessel == null)
                return false;
            bool isLoaded = EndpointStoreIsLiveParts(vessel);
            EndpointPartScope scope = RouteEndpointPartScope.ForEndpoint(route, endpoint, vessel, isLoaded, "kept-cargo");
            var stored = new LiveOriginCargoProbe(vessel, isLoaded, scope);
            var room = new LiveDeliveryCapacityProbe(vessel, isLoaded, scope);
            var parts = new LiveInventoryPickupWriter(vessel, isLoaded, scope);
            var read = new KeptDepot { Pid = vessel.persistentId, Name = vessel.vesselName, Scope = scope };
            read.HasTankFor = stored.HasTankFor;
            var storedOf = new Dictionary<string, double>(StringComparer.Ordinal);
            var capacityOf = new Dictionary<string, double>(StringComparer.Ordinal);
            read.Cargo.Stored = key => storedOf.TryGetValue(key, out double had) ? had : storedOf[key] =
                !IsPartEscrowKey(key) ? stored.ProbeResourceStored(key)
                : read.Parts.TryGetValue(key, out InventoryPayloadItem part) ? parts.CountStored(part.IdentityHash) : 0.0;
            read.Cargo.Capacity = key => capacityOf.TryGetValue(key, out double had) ? had : capacityOf[key] =
                read.Cargo.Stored(key) + (!IsPartEscrowKey(key) ? room.ProbeResourceFreeCapacity(key)
                : read.Parts.TryGetValue(key, out InventoryPayloadItem part) ? room.ProbeInventoryUnitsThatFit(part, MostPartsAsked) : 0.0);
            depot = read;
            return true;
        }

        // Docked depots share one vessel id: a route is at this one when its own parts are among them.
        private static bool IsAt(Route route, RouteEndpoint endpoint, KeptDepot depot, IRouteRuntimeEnvironment env) =>
            env.TryResolveEndpointVessel(endpoint, out Vessel vessel, out _) && vessel != null
                && vessel.persistentId == depot.Pid && RouteRoomClaims.Overlap(depot.Scope,
                    RouteEndpointPartScope.ForEndpoint(route, endpoint, vessel, EndpointStoreIsLiveParts(vessel), "kept-cargo"));

        // What the forecast run takes at the depot, as its start, at its pickup stops there, or both.
        private static Dictionary<string, double> LoadAt(
            Route route, RouteRunForecast run, KeptDepot depot, IRouteRuntimeEnvironment env, bool start, bool pickups)
        {
            var load = new Dictionary<string, double>(StringComparer.Ordinal);
            if (start && RouteRunCargo.OriginPays(route) && IsAt(route, route.Origin, depot, env))
                AddAmounts(load, run.OriginFrom(0), depot);
            for (int i = 0; pickups && i < route.Stops.Count; i++)
            {
                RouteCargoAmounts pickup = route.Stops[i] == null ? null : run.PickupAt(i);
                if (pickup != null && !pickup.IsEmpty && IsAt(route, route.Stops[i].Endpoint, depot, env))
                    AddAmounts(load, pickup, depot);
            }
            return load;
        }

        private static void AddAmounts(Dictionary<string, double> to, RouteCargoAmounts amounts, KeptDepot depot)
        {
            foreach (KeyValuePair<string, double> kv in amounts.Resources)
                to[kv.Key] = (to.TryGetValue(kv.Key, out double had) ? had : 0.0) + kv.Value;
            foreach (InventoryPayloadItem part in amounts.Parts)
            {
                string key = PartEscrowKey(part.IdentityHash);
                depot.Parts[key] = part;
                to[key] = (to.TryGetValue(key, out double had) ? had : 0.0) + part.Quantity;
            }
        }

        // Adds the load of one more important route to each depot it loads at too. False when there is none, or the
        // route will send no further ship.
        private static bool AddKeptLoads(
            Route route, List<KeptDepot> depots, LoopRouteRun asking, long askingCycle, double ut, IRouteRuntimeEnvironment env)
        {
            LoopRouteRun run = RunOfRoute(route, ut);
            HashSet<uint> sources = run == null ? null : SourceVessels(run, env);
            if (sources != null && !depots.Exists(d => sources.Contains(d.Pid)))
                return false;
            double nextUT = double.NaN, fromUT = double.NaN;
            long cycle = -1L;
            string why = run == null ? "it has no launches"
                : SendsNoFurtherShip(run, ut) ? "its last ship is on its way"
                : !TryFindNextLaunch(run, ut, out cycle, out nextUT, out fromUT) ? "no launch is to come"
                : RouteDispatchEvaluator.CheckEnds(route, ut, env) is RouteDispatchEvaluator.EligibilityResult ends && !ends.Eligible
                    ? ends.Reason : null;
            if (why != null)
            {
                ParsekLog.VerboseRateLimited(Tag, "kept-cargo-none-" + route.Id,
                    $"KeptCargo: nothing kept for route {ShortIdForLog(route)}: {why} at ut={ut.ToString("R", IC)}", 30.0);
                return false;
            }

            bool any = false;
            RouteRunCargo cargo = RouteRunCargo.NewRun(route);
            RouteRunForecast whole = cargo.Forecast(0, null);
            RouteRunForecast now = null;
            foreach (KeptDepot depot in depots)
            {
                Dictionary<string, double> load = LoadAt(route, whole, depot, env, start: true, pickups: true);
                if (load.Count == 0)
                    continue;
                bool isStart = RouteRunCargo.OriginPays(route) && IsAt(route, route.Origin, depot, env);
                Dictionary<string, double> fuel = isStart && cycle >= 0L
                    ? RouteCirclingFuel.OfTanks(RouteCirclingFuel.ForRun(route, run.Unit, cycle, ahead: true), depot.HasTankFor) : null;
                var claim = new RouteKeptCargo.ImportantLoad
                {
                    RouteId = route.Id,
                    RouteName = string.IsNullOrEmpty(route.Name) ? RouteIds.Short(route.Id) : route.Name,
                    Load = Sum(load, fuel),
                    WaitFromUT = fromUT,
                    NextLaunchUT = nextUT,
                    WasShort = route.LastHoldKind == RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo
                        && RouteKeptCargo.IsAbout(route.LastHoldDetail, depot.Pid, isStart),
                };
                if (RouteKeptCargo.NeedsRoomNow(claim, ut, depot.Cargo.Capacity))
                {
                    now = now ?? RouteRunRoomReader.Forecast(route, cargo, 0, env, "kept-cargo",
                        ClaimsToward(DeliveryVessels(run, env), asking, askingCycle, ut, env, askKept: false, out _));
                    claim.CargoNow = LoadAt(route, now, depot, env, start: true, pickups: true);
                    claim.LoadNow = Sum(claim.CargoNow, fuel);
                }
                depot.Claims.Add(claim);
                any = true;
            }
            return any;
        }

        private static Dictionary<string, double> Sum(Dictionary<string, double> a, Dictionary<string, double> b)
        {
            if (b == null)
                return a;
            var sum = new Dictionary<string, double>(a, StringComparer.Ordinal);
            foreach (KeyValuePair<string, double> kv in b)
                sum[kv.Key] = (sum.TryGetValue(kv.Key, out double had) ? had : 0.0) + kv.Value;
            return sum;
        }

        // The route's run of this tick, or one made for the question: a route before its first launch, or whose
        // launches are still searched, takes no part in the tick's queue. Null for a route with no loop unit.
        private static LoopRouteRun RunOfRoute(Route route, double ut)
        {
            LoopRouteRun run = loopRunPool.Find(r => ReferenceEquals(r.Route, route));
            if (run != null)
                return run;
            GhostPlaybackLogic.LoopUnit? unit = ResolveLoopUnit(route, ut);
            return !unit.HasValue || IsDegenerateLoopSpan(unit.Value) ? null : new LoopRouteRun
            {
                Route = route,
                Unit = unit.Value,
                ClockUT = ut,
                NResidual = RouteLoopClock.ResolveResidualCadence(
                    RouteLoopClock.DeriveWindowBasis(unit.Value), route.CadenceMultiplier),
            };
        }

        // "Send once" and "Pause after this run" with the last ship on its way; with none, the next one is the last.
        private static bool SendsNoFurtherShip(LoopRouteRun run, double ut)
        {
            if (!run.Route.PauseAfterCurrentCycle)
                return false;
            if (HasOpenRuns(run.Route))
                return true;
            var own = new List<ShipInTheAir>();
            AddShipsInTheAir(run, -1L, ut, own);
            return own.Count > 0;
        }

        /// <summary>
        /// The run's next launch that a ship flies, and since when it waits for it: the launch before, the last
        /// loading when that came later, or the activation. False when no launch is to come. A launch that is still
        /// being worked out has no time (NaN).
        /// </summary>
        private static bool TryFindNextLaunch(
            LoopRouteRun run, double ut, out long cycle, out double nextUT, out double fromUT)
        {
            Route route = run.Route;
            GhostPlaybackLogic.LoopUnit unit = run.Unit;
            cycle = -1L;
            nextUT = fromUT = double.NaN;
            double after = double.IsNaN(route.LaunchesCheckedUT)
                ? ut - LaunchToleranceSeconds : route.LaunchesCheckedUT + LaunchToleranceSeconds;
            long first = NewestLaunchAt(unit, after);
            if (first < 0L)
                first = Math.Max(0L, NewestLaunchAt(unit, unit.Launches.NextLaunchUT(after)));
            // Enough for every ship, for each Nth window, and for windows that would miss a station.
            long span = 15L + (unit.Ships?.Count ?? 0) + run.NResidual;
            bool anyLater = false;
            for (long c = first; c <= first + span; c++)
            {
                double launchUT = unit.Launches.LaunchUT(c);
                if (!(launchUT >= after))
                    continue;
                anyLater = true;
                if (!RouteLoopClock.SendsShip(unit, c) || !IsStillToFly(run, c))
                    continue;
                cycle = c;
                nextUT = launchUT;
                break;
            }
            if (cycle < 0L)
                return anyLater || unit.Launches.IsBeingWorkedOut(after);

            for (long c = cycle - 1L; c >= Math.Max(0L, cycle - span); c--)
            {
                double launchUT = unit.Launches.LaunchUT(c);
                if (launchUT < nextUT && RouteLoopClock.SendsShip(unit, c)
                    && (route.WindowAnchorCycleIndex < 0
                        || RouteLoopClock.IsDeliverableWindow(c, route.WindowAnchorCycleIndex, run.NResidual)))
                {
                    fromUT = launchUT;
                    break;
                }
            }
            // A loop that was started at its first launch waited since the route was made.
            double startedUT = route.LoopAnchorUT >= 0.0 && route.LoopAnchorUT < nextUT - LaunchToleranceSeconds
                ? route.LoopAnchorUT : route.CreatedUT >= 0.0 ? route.CreatedUT : double.NaN;
            fromUT = Later(Later(fromUT, startedUT), LastLoadingUT(route.Id));
            return true;
        }

        private static double Later(double a, double b) => double.IsNaN(a) || b > a ? b : a;

        // When the route last took cargo from a depot, NaN for never.
        private static double LastLoadingUT(string routeId)
        {
            IReadOnlyList<RouteEvent> rows = RouteEventLog.StoredRowsForRoute(routeId);
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                RouteEvent row = rows[i];
                for (int r = (row?.RunTable?.RowCount ?? 1) - 1; row != null && r >= 0; r--)
                {
                    RouteEvent e = row.RunTable != null ? row.RunTable.RowAt(r) : row;
                    if (string.Equals(e.RouteId, routeId, StringComparison.Ordinal)
                        && (e.Type == RouteEventType.RouteCargoDebited || e.Type == RouteEventType.RouteCargoPickedUp
                            || e.Type == RouteEventType.RouteFuelDebited))
                        return e.HistoryUT;
                }
            }
            return double.NaN;
        }

        /// <summary>
        /// Whether one of <paramref name="depots"/> keeps what the run <paramref name="forecast"/> wants there, now that
        /// every ship on its way has its cargo reserved. <paramref name="runId"/>: the run that asks.
        /// </summary>
        private static RouteDispatchEvaluator.EligibilityResult AskKeptCargo(
            List<KeptDepot> depots, Route route, string runId, RouteRunForecast forecast, double ut, IRouteRuntimeEnvironment env)
        {
            foreach (KeptDepot depot in depots)
            {
                // What it loads there again on its way counts at the launch too: its start is not asked later.
                Dictionary<string, double> wants = LoadAt(route, forecast, depot, env, start: depot.IsStart, pickups: true);
                if (depot.IsStart)
                    wants = Sum(wants, route.PendingCirclingFuel);
                depot.Cargo.Promised = key => RouteStore.OtherRoutesReservedFor(route.Id, depot.Pid, key, runId);
                if (!RouteKeptCargo.TryFindHold(ut, wants, depot.Takes, depot.Brings, depot.Claims, depot.Cargo,
                        out RouteKeptCargo.KeptHold hold))
                    continue;
                bool isPart = depot.Parts.TryGetValue(hold.Cargo, out InventoryPayloadItem part);
                string name = isPart ? part.PartName ?? part.IdentityHash : hold.Cargo;
                ParsekLog.InfoRateLimited(Tag, "kept-cargo-hold-" + route.Id + "-" + hold.For.RouteId + "-" + hold.Cargo,
                    $"KeptCargo: route {ShortIdForLog(route)} waits at depot pid={depot.Pid.ToString(IC)} '{depot.Name}' " +
                    $"{name} wants={hold.Wants.ToString("R", IC)} free={hold.Free.ToString("R", IC)} " +
                    $"kept={hold.Kept.ToString("R", IC)} for={RouteIds.Short(hold.For.RouteId)} " +
                    $"stored={depot.Cargo.Stored(hold.Cargo).ToString("R", IC)} " +
                    $"promised={depot.Cargo.Promised(hold.Cargo).ToString("R", IC)} " +
                    $"capacity={depot.Cargo.Capacity(hold.Cargo).ToString("R", IC)} " +
                    $"nextLaunchUT={hold.For.NextLaunchUT.ToString("R", IC)} ut={ut.ToString("R", IC)}", 30.0);
                return new RouteDispatchEvaluator.EligibilityResult(
                    RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                    RouteKeptCargo.BuildToken(depot.Pid, depot.Name, name, isPart, hold.For.RouteName), hold.Shortfall);
            }
            return RouteDispatchEvaluator.EligibilityResult.Ok();
        }

        // The vessels a run loads from on its way, its start not among them.
        private static HashSet<uint> DepotsOnTheWay(LoopRouteRun run, IRouteRuntimeEnvironment env)
        {
            var pids = new HashSet<uint>();
            foreach (RouteStop stop in run.Route.Stops)
                if (stop != null && HasCargo(stop.PickupManifest, stop.InventoryPickupManifest)
                    && !LoadsAtItsStart(run.Route, stop, env) && TryResolvePid(stop.Endpoint, env, out uint pid))
                    pids.Add(pid);
            return pids;
        }

        private static bool LoadsAtItsStart(Route route, RouteStop stop, IRouteRuntimeEnvironment env) =>
            RouteRunCargo.OriginPays(route) && TryResolvePid(stop.Endpoint, env, out uint pid)
                && TryResolvePid(route.Origin, env, out uint origin) && pid == origin;
    }
}
