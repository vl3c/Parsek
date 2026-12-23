using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Which running route has LOST an end (todo DESIGN-REVIEW-2026-12-23 S7-G3 / S8-G3). A loop
    /// route whose origin or stop is missing when a run comes due does not stop: the run is held
    /// and the status stays Active, so the status alone never says that the route cannot run until
    /// the player acts. The hold does: an
    /// <see cref="RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost"/> hold is an end held
    /// back for a saved flight (<see cref="RouteEndpointChainHold"/>, it comes back by itself), a
    /// station off its recorded orbit (<see cref="RouteStationOrbitGate"/>, the player can put it
    /// back), or a lost end.
    ///
    /// <para>It never looks for a vessel, because a look-up may rebind the route
    /// (<see cref="RouteEndpointTransfer.ApplyTransfers"/>, which drops a loss the rebind answers)
    /// and the main window asks on every draw.</para>
    /// </summary>
    internal static class RouteLostEnd
    {
        private const string OriginPrefix = "origin-";
        private const string StopPrefix = "stop-";

        /// <summary>True when a hold says an end is lost: not one that comes back by itself and not
        /// a station that is still there, off its orbit. Pure.</summary>
        internal static bool IsLoss(RouteDispatchEvaluator.EligibilityFailureKind kind, string detail)
        {
            if (kind != RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost
                || RouteEndpointChainHold.IsHold(detail))
                return false;
            if (!RouteStationOrbitGate.IsStationOffOrbitHold(detail))
                return true;
            return RouteStationOrbitGate.TryParseStationCause(detail, out StationOrbitClass cls, out _)
                && cls == StationOrbitClass.Gone;
        }

        /// <summary>True when an EndpointLost detail names the route's origin. Pure.</summary>
        internal static bool IsOriginDetail(string detail)
        {
            return detail != null && detail.StartsWith(OriginPrefix, StringComparison.Ordinal);
        }

        /// <summary>True when an EndpointLost detail names the origin
        /// (<paramref name="origin"/>) or the stop <paramref name="stopIndex"/>. Pure.</summary>
        internal static bool NamesEnd(string detail, bool origin, int stopIndex)
        {
            return origin
                ? IsOriginDetail(detail)
                : detail != null && detail.StartsWith(
                    StopPrefix + stopIndex.ToString(CultureInfo.InvariantCulture) + "-", StringComparison.Ordinal);
        }

        /// <summary>
        /// True when the running <paramref name="route"/> has lost an end: its last run was held for
        /// one, or its station reads as gone now. <paramref name="detail"/> is the hold detail that
        /// says so. An end that is held back for a saved flight now is not lost, whatever an older
        /// run recorded. A paused or stopped route runs nothing and is never answered here.
        /// </summary>
        internal static bool TryGet(Route route, double currentUT, out string detail)
        {
            detail = null;
            if (route == null || !RouteStatusPolicy.GhostDriving(route.Status))
                return false;
            if (IsLoss(route.LastHoldKind, route.LastHoldDetail))
                detail = route.LastHoldDetail ?? string.Empty;
            else if (!RouteStationOrbitGate.TryGetHold(route, out detail, out _, out _)
                || !IsLoss(RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost, detail))
                detail = null;
            if (detail != null && TryGetEnd(route, detail, out RouteEndpoint end)
                && RouteEndpointChainHold.IsEndpointHeldLive(end, currentUT, out _))
                detail = null;
            return detail != null;
        }

        /// <summary>True when any of <paramref name="routes"/> has lost an end
        /// (<see cref="TryGet"/>).</summary>
        internal static bool Any(IReadOnlyList<Route> routes, double currentUT)
        {
            for (int i = 0; routes != null && i < routes.Count; i++)
                if (TryGet(routes[i], currentUT, out _)) return true;
            return false;
        }

        private static bool TryGetEnd(Route route, string detail, out RouteEndpoint end)
        {
            end = route.Origin;
            if (IsOriginDetail(detail)) return true;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
            {
                if (route.Stops[i] == null || !NamesEnd(detail, origin: false, stopIndex: i)) continue;
                end = route.Stops[i].Endpoint;
                return true;
            }
            return false;
        }
    }
}
