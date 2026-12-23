using System;

namespace Parsek.Logistics
{
    /// <summary>
    /// Reads the room a run's stops have right now from the live vessels, for the dispatch gate,
    /// the pickups and the reservations (<see cref="RouteRunCargo.Forecast"/>). Each vessel is
    /// read through the same probe and own-part scope as the delivery that will fill it.
    /// </summary>
    internal static class RouteRunRoomReader
    {
        /// <summary>
        /// The rest of a run from <paramref name="fromStop"/> on, with the room of this moment.
        /// </summary>
        internal static RouteRunForecast Forecast(
            Route route, RouteRunCargo cargo, int fromStop, IRouteRuntimeEnvironment env, string siteTag)
        {
            var seam = RouteOrchestrator.RunRoomForTesting;
            return cargo.Forecast(fromStop, seam != null
                ? seam(route, cargo, fromStop)
                : ReadLive(route, cargo, fromStop, env, siteTag));
        }

        private static RouteRunRoom ReadLive(
            Route route, RouteRunCargo cargo, int fromStop, IRouteRuntimeEnvironment env, string siteTag)
        {
            // One probe per vessel AND own-part scope: stops at one station share its tanks and
            // slots, while two stops on one docked composite can own disjoint halves of it, and
            // each stop's writer fills only its own half.
            var probes = new EndpointScopedCache<IDeliveryCapacityProbe>();

            // Null when the vessel does not resolve: the endpoint checks own that case.
            IDeliveryCapacityProbe ProbeOf(RouteEndpoint endpoint)
            {
                Vessel vessel;
                try
                {
                    if (!env.TryResolveEndpointVessel(endpoint, out vessel, out _) || vessel == null)
                        return null;
                }
                catch (Exception ex)
                {
                    ParsekLog.Verbose(RouteOrchestrator.Tag,
                        $"RunRoom: route {RouteIds.Short(route)} site={siteTag} endpoint resolve threw " +
                        $"{ex.GetType().Name}: {ex.Message} - no limit read");
                    return null;
                }
                bool isLoaded = RouteOrchestrator.EndpointStoreIsLiveParts(vessel);
                EndpointPartScope scope = RouteEndpointPartScope.ForEndpoint(route, endpoint, vessel, isLoaded, siteTag);
                return probes.GetOrAdd(vessel.persistentId, scope,
                    () => new LiveDeliveryCapacityProbe(vessel, isLoaded, scope));
            }

            return RouteRunRoom.Read(
                route, cargo, fromStop,
                stop => ProbeOf(route.Stops[stop].Endpoint),
                RouteRunCargo.OriginPays(route) && cargo.StopCount > 1 ? ProbeOf(route.Origin) : null);
        }
    }
}
