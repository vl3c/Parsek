using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    // A run due after its ship came back, asked for before the ship stands in the world: a time warp in
    // flight puts ships back only when it ends. At normal speed the run would have found the ship
    // (owner ruling R1, 2026-12-16), so it stays owed until the ship is there.
    internal static partial class RouteOrchestrator
    {
        /// <summary>Game seconds after a warp, a time jump or a load in which a ship that is due back may still
        /// be missing because of it. After them its return is blocked, and runs are held as at normal speed.</summary>
        internal const double ReturnWaitGraceSeconds = 5.0;

        // The last UT at which the clock ran fast. NaN until the first tick after a load, which counts as one.
        private static double clockLastFastUT = double.NaN;

        // The ends and the ids of the routes that wait in this tick: whatever shares one waits too, or it would
        // read tanks that an earlier run has not filled or emptied yet.
        private static readonly HashSet<ulong> waitingEnds = new HashSet<ulong>();
        private static readonly HashSet<string> waitingRoutes = new HashSet<string>(StringComparer.Ordinal);

        private static void BeginReturnWaits(double currentUT)
        {
            waitingEnds.Clear();
            waitingRoutes.Clear();
            if (double.IsNaN(clockLastFastUT) || clockRate > 1.0 || currentUT < clockLastFastUT)
                clockLastFastUT = currentUT;
        }

        /// <summary>
        /// Does the run's window have to wait for a ship that is due back (<see cref="RouteEndpointChainHold.IsReturnOutstanding"/>),
        /// or for a route that waits? Asked in time order, so a later window finds the ones it follows.
        /// </summary>
        private static bool WaitsForAReturn(LoopRouteRun run, double currentUT, IRouteRuntimeEnvironment env)
        {
            if (currentUT - clockLastFastUT > ReturnWaitGraceSeconds)
                return false;
            Route route = run.Route;
            bool follows = route.LinkedRouteId != null && waitingRoutes.Contains(route.LinkedRouteId);
            bool own = false;
            foreach (RouteEndpoint end in ShipsOf(route))
            {
                follows |= waitingEnds.Count > 0 && (waitingEnds.Contains(end.VesselPersistentId)
                    || (end.RootPartUId != 0u && waitingEnds.Contains(RootKey(end))));
                // One look per tick finds the routes with no ship outstanding, which is nearly all.
                if (run.MayWaitForAReturn != false
                    && RouteEndpointChainHold.IsReturnOutstanding(env, end, run.Window.InstantUT))
                    own = true;
            }
            if (run.MayWaitForAReturn == null)
                run.MayWaitForAReturn = own || AnyEndHeld(route, env);
            if (!own && !follows)
                return false;
            waitingRoutes.Add(route.Id);
            foreach (RouteEndpoint end in ShipsOf(route))
            {
                if (end.VesselPersistentId != 0u)
                    waitingEnds.Add(end.VesselPersistentId);
                if (end.RootPartUId != 0u)
                    waitingEnds.Add(RootKey(end));
            }
            ParsekLog.InfoRateLimited(Tag, "return-wait-" + route.Id,
                $"Route catch-up: route {ShortIdForLog(route)} waits at runUT={run.Window.InstantUT.ToString("R", IC)} " +
                (own ? "for its ship, which is due back" : "for a run before it that waits for a ship") +
                $"; nothing is left out, ut={currentUT.ToString("R", IC)}", 30.0);
            return true;
        }

        private static bool AnyEndHeld(Route route, IRouteRuntimeEnvironment env)
        {
            foreach (RouteEndpoint end in ShipsOf(route))
                if (!env.TryResolveEndpoint(end, out string reason) && RouteEndpointChainHold.IsHold(reason))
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
