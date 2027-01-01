using System;

namespace Parsek.Logistics
{
    /// <summary>What the route detail's "Warp to next..." button needs to know now.</summary>
    internal struct RouteRunWarpFacts
    {
        internal double NowUT;
        /// <summary>The route's next launch (<see cref="RouteOrchestrator.TryGetNextLaunchUT"/>), NaN for none.</summary>
        internal double NextLaunchUT;
        /// <summary>A warp to this route's next run is running, or starts with the next update.</summary>
        internal bool Running;
        /// <summary>Why the player's own ship or an alarm lets no such warp start now; null when they do.</summary>
        internal string BlockedReason;
    }

    /// <summary>
    /// The entry points of the warp to a route's next run
    /// (docs/parsek-logistics-supply-routes-design.md, "Warp to next..."), installed by its driver's
    /// static initialiser (<c>RouteRunWarp</c>, ticked by <c>ParsekScenario.Update</c>). The Logistics
    /// window reaches the driver only through here, by route id. Each call is a no-op until it is installed.
    /// </summary>
    internal static class RouteRunWarpHooks
    {
        private static Func<string, RouteRunWarpFacts> readFacts;
        private static Func<string, string> press;

        internal static void Install(Func<string, RouteRunWarpFacts> facts, Func<string, string> pressed)
        {
            readFacts = facts;
            press = pressed;
        }

        internal static RouteRunWarpFacts ReadFacts(string routeId)
        {
            return readFacts != null ? readFacts(routeId)
                : new RouteRunWarpFacts { NowUT = double.NaN, NextLaunchUT = double.NaN };
        }

        /// <summary>The button's press, from a GUI draw or the command seam: stops this route's running warp,
        /// else asks for one. Either takes effect with the driver's next update. Answers what was asked
        /// (<c>start</c> or <c>stop</c>), null when nothing is installed.</summary>
        internal static string Press(string routeId)
        {
            return press?.Invoke(routeId);
        }
    }
}
