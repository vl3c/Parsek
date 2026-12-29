using System;
using System.Collections.Generic;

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
            // One ship at a time: the newest launch says it for the route. Several under way: HoldsBack.
            int held = route.HeldLaunches?.Count ?? 0;
            return held > 0 && !route.HeldLaunches[held - 1].Passed
                && ut >= route.HeldLaunches[held - 1].LaunchUT;
        }

        /// <summary>
        /// Tells <paramref name="mission"/> which launches of <paramref name="route"/> stayed home, each by its
        /// <see cref="LaunchTimings.WindowUT"/>, for a flight with several ships under way: every ship is drawn or not for its own launch
        /// (<see cref="Mission.StayedHome"/>).
        /// </summary>
        internal static void HoldsBack(Route route, Mission mission, double ut)
        {
            mission.HeldLaunchUTs = null;
            mission.LaunchesAtHome = route?.LaunchesAtHome;
            mission.HeldFromUT = route != null && route.NextLaunchHeld && ut >= route.NextLaunchUT
                ? route.NextLaunchUT + route.NextLaunchWaitSeconds : double.NaN;
            if (route?.HeldLaunches == null || route.HeldLaunches.Count == 0)
                return;
            mission.HeldLaunchUTs = new List<double>(route.HeldLaunches.Count);
            foreach (HeldLaunch held in route.HeldLaunches)
                mission.HeldLaunchUTs.Add(held.WindowUT);
        }
    }
}
