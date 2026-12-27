using System;
using System.Collections.Generic;
using Parsek.Logistics;

namespace Parsek
{
    // A supply route is shared as the loop its ship flies, launch by launch: never what it carries, what a station holds or
    // why it waits (design 4.3).
    internal sealed partial class RaceExportSource
    {
        /// <summary>By flight, for every flight that a route flies: the launches that did not leave.</summary>
        private Dictionary<string, LoopDepartures> AtHome(double nowUT)
        {
            var home = new Dictionary<string, LoopDepartures>(StringComparer.Ordinal);
            foreach (Route route in RouteStore.CommittedRoutes)
            {
                if (string.IsNullOrEmpty(route?.BackingMissionTreeId) || home.ContainsKey(route.BackingMissionTreeId))
                    continue;
                var of = new LoopDepartures(RouteDepartures.SendsOn(route, nowUT));
                foreach (LaunchAtHome held in RouteDepartures.StayedHome(route, nowUT))
                    of.Add(held.LaunchUT, Math.Min(held.LastLaunchUT, nowUT), held.WithinSeconds);
                home[route.BackingMissionTreeId] = of;
            }
            foreach (LaunchList list in loopReader.Lists)
            {
                if (!list.IsOfARoute)
                    home.Remove(list.TreeId);
            }
            return home;
        }

        private static StandingLoop Left(Dictionary<string, LoopDepartures> home, StandingLoop row, double nowUT)
            => row != null && home.TryGetValue(row.TreeId, out LoopDepartures of) ? of.Without(row, nowUT) : row;
    }
}
