using System;

namespace Parsek.Logistics
{
    internal static class RouteLaunchGate
    {
        internal static Func<Route, double, bool> ShowsNoShipForTesting;

        /// <summary>True when no ship of <paramref name="route"/> flies at <paramref name="ut"/>: the
        /// scenes then draw none (<see cref="RouteGhostDriverSelector"/>).</summary>
        internal static bool ShowsNoShip(Route route, double ut)
        {
            if (ShowsNoShipForTesting != null)
                return ShowsNoShipForTesting(route, ut);
            if (route == null)
                return false;
            if (ut >= route.NextLaunchUT)
                return route.NextLaunchHeld;
            // One ship at a time: the newest launch says it for the route.
            int held = route.HeldLaunches?.Count ?? 0;
            return held > 0 && !route.HeldLaunches[held - 1].Passed
                && ut >= route.HeldLaunches[held - 1].LaunchUT;
        }
    }
}
