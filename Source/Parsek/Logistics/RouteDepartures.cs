using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>Which ships of a route left, as the route's own launch check has it (<see cref="RouteLaunchGate"/>), for whoever
    /// tells them on. Writes nothing.</summary>
    internal static class RouteDepartures
    {
        /// <summary>Whether <paramref name="route"/> goes on sending ships, as far as its last launch says: that one left, and no
        /// pause is waiting for a run to end.</summary>
        internal static bool SendsOn(Route route, double ut)
            => RouteStatusPolicy.GhostDriving(route.Status) && !route.PauseAfterCurrentCycle && !RouteLaunchGate.ShowsNoShip(route, ut);

        /// <summary>The launches of <paramref name="route"/> up to <paramref name="ut"/> that did not leave, the newest ones.</summary>
        internal static List<LaunchAtHome> StayedHome(Route route, double ut)
        {
            var home = new List<LaunchAtHome>();
            // Those that were held when the game was saved. Before its first tick after a load the route has no unit.
            double within = route.CachedLoopUnit.HasValue ? MissionLoopUnitBuilder.HeldLaunchTolerance(route.CachedLoopUnit.Value)
                : 0.25 * Math.Min(route.DispatchInterval, route.RunSeconds);
            foreach (HeldLaunch held in route.HeldLaunches ?? new List<HeldLaunch>())
                home.Add(new LaunchAtHome { LaunchUT = held.LaunchUT, LastLaunchUT = held.LaunchUT, WithinSeconds = within });
            if (route.NextLaunchHeld && ut >= route.NextLaunchUT)
                home.Add(new LaunchAtHome { LaunchUT = route.NextLaunchUT, LastLaunchUT = route.NextLaunchUT, WithinSeconds = within });
            home.AddRange(route.LaunchesHomeToTell ?? new List<LaunchAtHome>());
            home.RemoveAll(h => !(h.LaunchUT <= ut));
            return home;
        }
    }
}
