using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    // A run due after its ship came back, asked for before the ship stands in the world: a time warp in
    // flight puts ships back only when it ends. At normal speed the run would have found the ship
    // (owner ruling R1, 2026-12-16), so it stays owed until the ship is there.
    internal static partial class RouteOrchestrator
    {
        /// <summary>Game seconds at normal speed after a warp, a time jump or a load in which a ship that is due
        /// back may still be missing because of it. After them its return is blocked, and runs are held as at normal
        /// speed.</summary>
        internal const double ReturnWaitGraceSeconds = 5.0;

        // The first tick at normal speed since the clock ran fast; NaN while it does, and after a load. Not the last
        // fast tick: one step of a high warp is longer than the wait, and the warp can end inside it.
        private static double normalSpeedSinceUT = double.NaN;

        // The last tick in which no run could wait: up to it every run was flown or held.
        private static double lastTickWithoutWaitUT = double.NaN;

        // Route id -> how many ships had been put back when the route was last looked at
        // (RouteEndpointChainHold.ReturnCount). The route's clock can change when its station is back
        // (PrepareLoopRoute); what it owes is then counted from the return on, as at normal speed.
        private static readonly Dictionary<string, int> returnsSeen = new Dictionary<string, int>(StringComparer.Ordinal);

        // The ends and the ids of the routes that wait in this tick: whatever shares one waits too, or it would
        // read tanks that an earlier run has not filled or emptied yet.
        private static readonly HashSet<ulong> waitingEnds = new HashSet<ulong>();
        private static readonly HashSet<string> waitingRoutes = new HashSet<string>(StringComparer.Ordinal);

        private static void BeginReturnWaits(double currentUT)
        {
            waitingEnds.Clear();
            waitingRoutes.Clear();
            if (clockRate > 1.0)
                normalSpeedSinceUT = double.NaN;
            else if (double.IsNaN(normalSpeedSinceUT) || currentUT < normalSpeedSinceUT)
                normalSpeedSinceUT = currentUT;
            if (!RunsMayWait(currentUT) || currentUT < lastTickWithoutWaitUT)
                lastTickWithoutWaitUT = currentUT;
        }

        private static bool RunsMayWait(double currentUT)
        {
            return !(currentUT - normalSpeedSinceUT > ReturnWaitGraceSeconds);
        }

        private static void ForgetReturnWaits()
        {
            normalSpeedSinceUT = lastTickWithoutWaitUT = double.NaN;
            returnsSeen.Clear();
        }

        /// <summary>The route was looked at, or does not run: a later change of its clock is not made by a ship
        /// put back before now.</summary>
        private static void NoteReturnsSeen(Route route)
        {
            returnsSeen[route.Id ?? string.Empty] = RouteEndpointChainHold.ReturnCount;
        }

        /// <summary>The UT at which the clock of <paramref name="route"/> changed, if it did: now, or the return
        /// of its ship when that was put back since the route was last looked at. A <paramref name="unit"/> that
        /// starts after the return counts from its first launch, which at normal speed is where its cursors begin.
        /// </summary>
        private static double ClockChangeUT(
            Route route, in GhostPlaybackLogic.LoopUnit unit, double clockUT, IRouteRuntimeEnvironment env)
        {
            double changedUT = ReturnSinceLastLook(route, env);
            if (!(changedUT < clockUT))
                return clockUT;
            if (RouteLoopClock.TryGetRouteLoopState(unit, changedUT, out _, out _, out _))
                return changedUT;
            double firstUT = unit.Launches.LaunchUT(0);
            return firstUT > changedUT && firstUT < clockUT
                && RouteLoopClock.TryGetRouteLoopState(unit, firstUT, out _, out _, out _)
                    ? firstUT : clockUT;
        }

        // Since when the route's ship is back, if it was put there since the route was last looked at; NaN otherwise.
        // Not before the last tick in which nothing waited, whose runs are settled.
        private static double ReturnSinceLastLook(Route route, IRouteRuntimeEnvironment env)
        {
            double latestUT = double.NaN;
            if (env is IRouteShipAwayProbe probe
                && returnsSeen.TryGetValue(route.Id ?? string.Empty, out int seen) && RouteEndpointChainHold.ReturnCount > seen)
                foreach (RouteEndpoint end in ShipsOf(route))
                    if (probe.CameBackSince(end, seen, out double returnUT) && !(returnUT <= latestUT))
                        latestUT = returnUT;
            return latestUT < lastTickWithoutWaitUT ? lastTickWithoutWaitUT : latestUT;
        }

        /// <summary>Does the run's next launch follow a run that waits? It is judged by what that run leaves.</summary>
        private static bool LaunchFollowsAWait(LoopRouteRun run)
        {
            if (waitingRoutes.Count == 0 || !SharesWithAWait(run.Route))
                return false;
            AddWait(run.Route);
            return true;
        }

        private static bool SharesWithAWait(Route route)
        {
            if (waitingRoutes.Count == 0)
                return false;
            if (route.LinkedRouteId != null && waitingRoutes.Contains(route.LinkedRouteId))
                return true;
            foreach (RouteEndpoint end in ShipsOf(route))
                if (waitingEnds.Contains(end.VesselPersistentId)
                    || (end.RootPartUId != 0u && waitingEnds.Contains(RootKey(end))))
                    return true;
            return false;
        }

        private static void AddWait(Route route)
        {
            waitingRoutes.Add(route.Id);
            foreach (RouteEndpoint end in ShipsOf(route))
            {
                if (end.VesselPersistentId != 0u)
                    waitingEnds.Add(end.VesselPersistentId);
                if (end.RootPartUId != 0u)
                    waitingEnds.Add(RootKey(end));
            }
        }

        /// <summary>
        /// Does the run's window have to wait for a ship that is due back (<see cref="RouteEndpointChainHold.IsReturnOutstanding"/>),
        /// or for a route that waits? Asked in time order, so a later window finds the ones it follows.
        /// </summary>
        private static bool WaitsForAReturn(LoopRouteRun run, double currentUT, IRouteRuntimeEnvironment env)
        {
            if (!RunsMayWait(currentUT))
                return false;
            Route route = run.Route;
            bool own = AnyEndHeld(run, env) && AnyReturnOutstanding(run, env);
            if (!own && !SharesWithAWait(route))
                return false;
            AddWait(route);
            ParsekLog.InfoRateLimited(Tag, "return-wait-" + route.Id,
                $"Route catch-up: route {ShortIdForLog(route)} waits at runUT={run.Window.InstantUT.ToString("R", IC)} " +
                (own ? "for its ship, which is due back" : "for a run before it that waits for a ship") +
                $"; nothing is left out, ut={currentUT.ToString("R", IC)}", 30.0);
            return true;
        }

        // One look per tick finds the routes with no ship outstanding, which is nearly all.
        private static bool AnyEndHeld(LoopRouteRun run, IRouteRuntimeEnvironment env)
        {
            if (run.MayWaitForAReturn == null)
            {
                run.MayWaitForAReturn = false;
                foreach (RouteEndpoint end in ShipsOf(run.Route))
                    if (!env.TryResolveEndpoint(end, out string reason) && RouteEndpointChainHold.IsHold(reason))
                        run.MayWaitForAReturn = true;
            }
            return run.MayWaitForAReturn == true;
        }

        private static bool AnyReturnOutstanding(LoopRouteRun run, IRouteRuntimeEnvironment env)
        {
            foreach (RouteEndpoint end in ShipsOf(run.Route))
                if (RouteEndpointChainHold.IsReturnOutstanding(env, end, run.Window.InstantUT))
                    return true;
            return false;
        }

        private static ulong RootKey(RouteEndpoint end) => (1UL << 32) | end.RootPartUId;

        private static IEnumerable<RouteEndpoint> ShipsOf(Route route)
        {
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                if (route.Stops[i] != null)
                    yield return route.Stops[i].Endpoint;
            if (!route.IsKscOrigin && !route.IsHarvestOrigin)
                yield return route.Origin;
        }
    }
}
