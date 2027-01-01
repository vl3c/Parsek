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

        // Route id -> the return of the ship it waits for. The route's clock can change when its station is back
        // (PrepareLoopRoute), and what it owes is then counted from the return on, as at normal speed.
        private static readonly Dictionary<string, double> returnWaitedForUT =
            new Dictionary<string, double>(StringComparer.Ordinal);

        // The route tick before this one and this one; NaN after a load. A ship that came back between them was
        // never waited for (a time jump can put it into the world before the routes look).
        private static double previousTickUT = double.NaN;
        private static double thisTickUT = double.NaN;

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
        }

        private static void ForgetReturnWaits()
        {
            normalSpeedSinceUT = previousTickUT = thisTickUT = double.NaN;
            returnWaitedForUT.Clear();
        }

        private static void NoteTickForReturns(double currentUT)
        {
            previousTickUT = thisTickUT;
            thisTickUT = currentUT;
        }

        /// <summary>A route that stopped running waits for nothing.</summary>
        private static void ForgetReturnWait(Route route)
        {
            if (returnWaitedForUT.Count > 0)
                returnWaitedForUT.Remove(route.Id ?? string.Empty);
        }

        /// <summary>The UT at which the clock of <paramref name="route"/> changed, if it did: now, or the return
        /// of the ship it waited for. A <paramref name="unit"/> that starts after the return counts from its first
        /// launch, which at normal speed is where its cursors begin.</summary>
        private static double ClockChangeUT(
            Route route, in GhostPlaybackLogic.LoopUnit unit, double clockUT, IRouteRuntimeEnvironment env)
        {
            double changedUT = ReturnSinceTheLastRun(route, env);
            if (!(changedUT < clockUT))
                return clockUT;
            if (RouteLoopClock.TryGetRouteLoopState(unit, changedUT, out _, out _, out _))
                return changedUT;
            double firstUT = unit.Launches.LaunchUT(0);
            return firstUT > changedUT && firstUT < clockUT
                && RouteLoopClock.TryGetRouteLoopState(unit, firstUT, out _, out _, out _)
                    ? firstUT : clockUT;
        }

        // The return of a ship of the route after the last run it looked at; NaN when there is none.
        private static double ReturnSinceTheLastRun(Route route, IRouteRuntimeEnvironment env)
        {
            if (returnWaitedForUT.TryGetValue(route.Id ?? string.Empty, out double waitedForUT))
                return waitedForUT;
            double latestUT = double.NaN;
            if (env is IRouteShipAwayProbe probe && previousTickUT < thisTickUT)
                foreach (RouteEndpoint end in ShipsOf(route))
                    if (probe.WasAwayAt(end, previousTickUT, true, out _, out double returnUT))
                        latestUT = double.IsNaN(latestUT) ? returnUT : Math.Max(latestUT, returnUT);
            return latestUT;
        }

        /// <summary>Does the run's next launch follow a run that waits? It is judged by what that run leaves. The
        /// route's own runs after it are not looked at then, so the return they wait for is noted here.</summary>
        private static bool LaunchFollowsAWait(LoopRouteRun run, double currentUT, IRouteRuntimeEnvironment env)
        {
            if (waitingRoutes.Count == 0 || !SharesWithAWait(run.Route))
                return false;
            OwnReturnOutstanding(run, currentUT, env);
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
            if (currentUT - normalSpeedSinceUT > ReturnWaitGraceSeconds)
                return false;
            Route route = run.Route;
            bool own = OwnReturnOutstanding(run, run.Window.InstantUT, env);
            if (!own && !SharesWithAWait(route))
                return false;
            AddWait(route);
            ParsekLog.InfoRateLimited(Tag, "return-wait-" + route.Id,
                $"Route catch-up: route {ShortIdForLog(route)} waits at runUT={run.Window.InstantUT.ToString("R", IC)} " +
                (own ? "for its ship, which is due back" : "for a run before it that waits for a ship") +
                $"; nothing is left out, ut={currentUT.ToString("R", IC)}", 30.0);
            return true;
        }

        // Is a ship of the route itself due back before runUT but not there yet? Notes the return.
        private static bool OwnReturnOutstanding(LoopRouteRun run, double runUT, IRouteRuntimeEnvironment env)
        {
            bool own = false;
            double returnUT = double.NaN;
            // One look per tick finds the routes with no ship outstanding, which is nearly all.
            if (run.MayWaitForAReturn == null)
                run.MayWaitForAReturn = AnyEndHeld(run.Route, env);
            if (run.MayWaitForAReturn == true)
                foreach (RouteEndpoint end in ShipsOf(run.Route))
                    if (RouteEndpointChainHold.IsReturnOutstanding(env, end, runUT, out double endReturnUT))
                    {
                        own = true;
                        returnUT = double.IsNaN(returnUT) ? endReturnUT : Math.Max(returnUT, endReturnUT);
                    }
            if (!double.IsNaN(returnUT))
                returnWaitedForUT[run.Route.Id] = returnUT;
            return own;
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
