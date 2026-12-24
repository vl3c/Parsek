using System;

namespace Parsek.Logistics
{
    /// <summary>
    /// Reads the room a run's stops have right now from the live vessels, for the launch check, the
    /// dispatch gate, the pickups and the reservations (<see cref="RouteRunCargo.Forecast"/>). Each
    /// vessel is read through the same probe and own-part scope as the delivery that will fill it.
    /// </summary>
    internal static class RouteRunRoomReader
    {
        /// <summary>
        /// The rest of a run from <paramref name="fromStop"/> on, with the room of this moment, less
        /// the room <paramref name="claims"/> gives to other ships (null = that of the launch being
        /// checked, <see cref="Route.PendingRoomClaims"/>, or else all of it).
        /// </summary>
        internal static RouteRunForecast Forecast(
            Route route, RouteRunCargo cargo, int fromStop, IRouteRuntimeEnvironment env, string siteTag,
            RouteRoomClaims claims = null)
        {
            var seam = RouteOrchestrator.RunRoomForTesting;
            return cargo.Forecast(fromStop, seam != null
                ? seam(route, cargo, fromStop)
                : ReadLive(route, cargo, fromStop, env, siteTag, claims ?? route.PendingRoomClaims));
        }

        /// <summary>
        /// Adds to <paramref name="claims"/> what the stops of <paramref name="forecast"/> receive.
        /// A stop whose vessel does not resolve claims nothing.
        /// </summary>
        internal static void ClaimDeliveries(
            Route route, RouteRunForecast forecast, IRouteRuntimeEnvironment env, RouteRoomClaims claims,
            string siteTag)
        {
            for (int stop = forecast.FromStop; stop < forecast.Cargo.StopCount; stop++)
            {
                RouteCargoAmounts lands = forecast.DeliveredAt(stop);
                RouteEndpoint endpoint = route.Stops[stop].Endpoint;
                if (lands.IsEmpty || !TryResolve(route, endpoint, env, siteTag, out Vessel vessel))
                    continue;
                EndpointPartScope scope = RouteEndpointPartScope.ForEndpoint(
                    route, endpoint, vessel, RouteOrchestrator.EndpointStoreIsLiveParts(vessel), siteTag);
                claims.Add(vessel.persistentId, scope, lands);
            }
        }

        // False when the vessel does not resolve: the endpoint checks own that case.
        private static bool TryResolve(
            Route route, RouteEndpoint endpoint, IRouteRuntimeEnvironment env, string siteTag, out Vessel vessel)
        {
            vessel = null;
            try
            {
                return env != null && env.TryResolveEndpointVessel(endpoint, out vessel, out _) && vessel != null;
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(RouteOrchestrator.Tag,
                    $"RunRoom: route {RouteIds.Short(route)} site={siteTag} endpoint resolve threw " +
                    $"{ex.GetType().Name}: {ex.Message} - no limit read");
                return false;
            }
        }

        private static RouteRunRoom ReadLive(
            Route route, RouteRunCargo cargo, int fromStop, IRouteRuntimeEnvironment env, string siteTag,
            RouteRoomClaims claims)
        {
            // One probe per vessel AND own-part scope: stops at one station share its tanks and
            // slots, while two stops on one docked composite can own disjoint halves of it, and
            // each stop's writer fills only its own half.
            var probes = new EndpointScopedCache<IDeliveryCapacityProbe>();

            IDeliveryCapacityProbe ProbeOf(RouteEndpoint endpoint)
            {
                if (!TryResolve(route, endpoint, env, siteTag, out Vessel vessel))
                    return null;
                bool isLoaded = RouteOrchestrator.EndpointStoreIsLiveParts(vessel);
                EndpointPartScope scope = RouteEndpointPartScope.ForEndpoint(route, endpoint, vessel, isLoaded, siteTag);
                return probes.GetOrAdd(vessel.persistentId, scope, () =>
                {
                    var probe = new LiveDeliveryCapacityProbe(vessel, isLoaded, scope);
                    return claims == null ? probe : claims.Limit(vessel.persistentId, scope, probe);
                });
            }

            return RouteRunRoom.Read(
                route, cargo, fromStop,
                stop => ProbeOf(route.Stops[stop].Endpoint),
                RouteRunCargo.OriginPays(route) && cargo.StopCount > 1 ? ProbeOf(route.Origin) : null);
        }
    }
}
