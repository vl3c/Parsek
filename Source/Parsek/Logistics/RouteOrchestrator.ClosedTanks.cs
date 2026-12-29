using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek.Logistics
{
    /// <summary>One closed tank at a route's end: a tank of a resource the route could move,
    /// which the player has closed.</summary>
    internal struct RouteClosedTank
    {
        /// <summary>Less than this in a tank (or of room) is nothing.</summary>
        internal const double MinUnits = 0.01;

        internal string Title;
        internal double Amount;
        internal double Free;

        /// <summary>On the tank a hold names: how many more closed tanks there are.</summary>
        internal int Others;
    }

    // Closed tanks: names the closed tank behind a resource hold (owner, 2026-12-29). A route
    // leaves closed tanks alone in both directions (ShouldDeliverToResource), so a depot with a
    // full closed tank read as "out of fuel" and a station with an empty closed one as "full".
    // Display only: it reads the live tanks when the hold is shown, and neither the gate nor the
    // recorded hold knows about it.
    internal static partial class RouteOrchestrator
    {

        /// <summary>Reads one end: the resolved vessel's pid, its closed tanks of the resource and
        /// the room left in its open ones. False when the end cannot be found.</summary>
        internal delegate bool ClosedTankProbe(Route route, RouteEndpoint endpoint, string resource,
            out uint vesselPid, out List<RouteClosedTank> closed, out double openRoom);

        /// <summary>
        /// The closed tank to name: the one with the most cargo (or, for a delivery, the most
        /// room), and how many others there are. False when opening them would not help: they
        /// hold less than <paramref name="needed"/> (0 = not measured), or have no room.
        /// </summary>
        internal static bool TryPickClosedTank(IList<RouteClosedTank> closed, bool forDelivery, double needed,
            out RouteClosedTank tank)
        {
            tank = default(RouteClosedTank);
            double total = 0.0, best = 0.0;
            int useful = 0;
            for (int i = 0; i < (closed?.Count ?? 0); i++)
            {
                double units = forDelivery ? closed[i].Free : closed[i].Amount;
                if (!(units >= RouteClosedTank.MinUnits)) continue;
                useful++;
                total += units;
                if (units > best)
                {
                    best = units;
                    tank = closed[i];
                }
            }
            if (useful == 0 || !forDelivery && needed > 0.0 && total + RouteClosedTank.MinUnits < needed)
            {
                tank = default(RouteClosedTank);
                return false;
            }
            tank.Others = useful - 1;
            return true;
        }

        /// <summary>
        /// The closed tank that explains the route's recorded hold. False when the hold is not a
        /// resource short or no closed tank explains it; the hold's ordinary clause stands then.
        /// </summary>
        internal static bool TryFindClosedTank(Route route, ClosedTankProbe probe, out RouteClosedTank tank)
        {
            tank = default(RouteClosedTank);
            if (route == null || probe == null
                || !RouteDispatchEvaluator.TryGetShortResource(route.LastHoldKind, route.LastHoldDetail,
                    out bool delivery, out uint sourcePid, out string resource))
                return false;

            bool found = false;
            if (!delivery && sourcePid == 0u)
            {
                found = !route.IsKscOrigin && !route.IsHarvestOrigin
                    && probe(route, route.Origin, resource, out _, out List<RouteClosedTank> closed, out _)
                    && TryPickClosedTank(closed, false, route.LastHoldShortfall, out tank);
            }
            else
            {
                for (int i = 0; i < (route.Stops?.Count ?? 0) && !found; i++)
                {
                    RouteStop stop = route.Stops[i];
                    Dictionary<string, double> manifest = delivery
                        ? RouteCargoSettings.DeliveredResources(stop) : stop?.PickupManifest;
                    if (manifest == null || !manifest.ContainsKey(resource))
                        continue;
                    if (!probe(route, stop.Endpoint, resource, out uint pid, out List<RouteClosedTank> closed, out double openRoom))
                        continue;
                    // The room came back since the hold, or this is not the short source.
                    if (delivery ? openRoom >= RouteClosedTank.MinUnits : pid != sourcePid)
                        continue;
                    found = TryPickClosedTank(closed, delivery, delivery ? 0.0 : route.LastHoldShortfall, out tank);
                }
            }
            if (!found)
                return false;
            ParsekLog.VerboseRateLimited(Tag, "closed-tank-" + route.Id,
                $"Hold names a closed tank: route={route.Id} kind={route.LastHoldKind} detail={route.LastHoldDetail} " +
                $"tank='{tank.Title ?? "<none>"}' others={tank.Others.ToString(CultureInfo.InvariantCulture)}",
                30.0);
            return true;
        }

        /// <summary><see cref="TryFindClosedTank"/> over the live vessels. A read that throws names
        /// no tank: the hold's own clause stands.</summary>
        internal static bool TryFindClosedTankLive(Route route, out RouteClosedTank tank)
        {
            try
            {
                return TryFindClosedTank(route, ProbeClosedTanksLive, out tank);
            }
            catch (Exception ex)
            {
                tank = default(RouteClosedTank);
                ParsekLog.VerboseRateLimited(Tag, "closed-tank-threw",
                    $"Closed tank lookup threw {ex.GetType().Name}: {ex.Message}; the hold keeps its own words", 30.0);
                return false;
            }
        }

        // Out of line: it reads FlightGlobals (through the resolver).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ProbeClosedTanksLive(Route route, RouteEndpoint endpoint, string resource,
            out uint vesselPid, out List<RouteClosedTank> closed, out double openRoom)
        {
            vesselPid = 0u;
            closed = null;
            openRoom = 0.0;
            if (!RouteEndpointResolver.TryResolveEndpoint(endpoint, out Vessel vessel, out _) || vessel == null)
                return false;
            bool isLoaded = EndpointStoreIsLiveParts(vessel);
            vesselPid = vessel.persistentId;
            // The end's own parts, as the gate counts them: a docked visitor's tank is not named.
            EndpointPartScope scope = RouteEndpointPartScope.ForEndpoint(
                route, endpoint, vessel, isLoaded, "closed-tank");
            closed = CollectClosedTanks(vessel, isLoaded, scope, resource);
            openRoom = new LiveDeliveryCapacityProbe(vessel, isLoaded, scope).ProbeResourceFreeCapacity(resource);
            return true;
        }

        /// <summary>
        /// The closed tanks of <paramref name="resource"/> among the parts
        /// <paramref name="scope"/> admits: those the routes' own rule refuses for being closed
        /// alone, so a resource that never flows (solid fuel) is not one opening helps.
        /// </summary>
        internal static List<RouteClosedTank> CollectClosedTanks(
            Vessel vessel, bool isLoaded, EndpointPartScope scope, string resource)
        {
            var closed = new List<RouteClosedTank>();
            if (vessel == null || string.IsNullOrEmpty(resource)
                || !ShouldDeliverToResource(true, LookupResourceFlowMode(resource)))
                return closed;
            if (isLoaded)
            {
                for (int i = 0; i < (vessel.parts?.Count ?? 0); i++)
                {
                    Part part = EndpointPartScope.Includes(scope, i) ? vessel.parts[i] : null;
                    PartResource tank = part?.Resources?.Get(resource);
                    if (tank != null && !tank.flowState)
                        closed.Add(ClosedTankOf(part.partInfo, tank.amount, tank.maxAmount));
                }
                return closed;
            }
            List<ProtoPartSnapshot> parts = vessel.protoVessel?.protoPartSnapshots;
            for (int i = 0; i < (parts?.Count ?? 0); i++)
            {
                if (!EndpointPartScope.Includes(scope, i) || parts[i]?.resources == null)
                    continue;
                foreach (ProtoPartResourceSnapshot tank in parts[i].resources)
                    if (tank != null && !tank.flowState
                        && string.Equals(tank.resourceName, resource, StringComparison.Ordinal))
                        closed.Add(ClosedTankOf(parts[i].partInfo, tank.amount, tank.maxAmount));
            }
            return closed;
        }

        private static RouteClosedTank ClosedTankOf(AvailablePart info, double amount, double maxAmount)
        {
            return new RouteClosedTank
            {
                Title = info?.title,
                Amount = Math.Max(0.0, amount),
                Free = Math.Max(0.0, maxAmount - amount),
            };
        }
    }
}
