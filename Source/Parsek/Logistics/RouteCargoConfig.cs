using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The edits of a route's cargo settings (<see cref="RouteCargoSettings"/>): the one click body
    /// of the Logistics window's cargo rows and of the command seam's <c>RouteCommand
    /// action=cargo</c>. A change applies from the next dock on, also for a ship already under way:
    /// the planner reads the settings at each dock, and nothing is stored on the run.
    /// </summary>
    internal static class RouteCargoConfig
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Delivers the recorded item at stop <paramref name="stopIndex"/>, or leaves it out.
        /// False, with nothing changed, for a stop or item the route does not have and for the
        /// value it already has.
        /// </summary>
        internal static bool SetDelivers(Route route, int stopIndex, string item, bool isPart, bool deliver)
        {
            if (!TryGetStop(route, stopIndex, item, isPart, out RouteStop stop)
                || !RouteCargoSettings.SetDelivers(stop, item, isPart, deliver))
                return false;
            LogChange(route, stopIndex, item, isPart, "deliver", (!deliver).ToString(), deliver.ToString());
            return true;
        }

        /// <summary>
        /// Sets how many inventory spaces the part type may fill at stop
        /// <paramref name="stopIndex"/>, clamped to the range. False as
        /// <see cref="SetDelivers"/>.
        /// </summary>
        internal static bool SetSpaces(Route route, int stopIndex, string partName, int spaces)
        {
            if (!TryGetStop(route, stopIndex, partName, true, out RouteStop stop))
                return false;
            int before = RouteCargoSettings.SpacesFor(stop, partName);
            if (!RouteCargoSettings.SetSpaces(stop, partName, spaces))
                return false;
            LogChange(route, stopIndex, partName, true, "spaces", before.ToString(IC),
                RouteCargoSettings.SpacesFor(stop, partName).ToString(IC));
            return true;
        }

        /// <summary>True when stop <paramref name="stopIndex"/> of the route recorded a delivery
        /// of the item.</summary>
        internal static bool HasItem(Route route, int stopIndex, string item, bool isPart) =>
            TryGetStop(route, stopIndex, item, isPart, out _);

        /// <summary>What is set on the route's stops, comma-joined
        /// (<see cref="RouteCargoSettings.Describe"/>); empty while nothing is set.</summary>
        internal static string Describe(Route route)
        {
            var entries = new List<string>();
            for (int i = 0; route?.Stops != null && i < route.Stops.Count; i++)
                RouteCargoSettings.Describe(route.Stops[i], i, entries);
            return string.Join(",", entries);
        }

        private static bool TryGetStop(Route route, int stopIndex, string item, bool isPart, out RouteStop stop)
        {
            stop = route?.Stops != null && stopIndex >= 0 && stopIndex < route.Stops.Count
                ? route.Stops[stopIndex] : null;
            if (stop == null || string.IsNullOrEmpty(item))
                return false;
            return isPart
                ? stop.InventoryDeliveryManifest != null
                    && stop.InventoryDeliveryManifest.Exists(part => part?.PartName == item)
                : stop.DeliveryManifest != null && stop.DeliveryManifest.ContainsKey(item);
        }

        private static void LogChange(
            Route route, int stopIndex, string item, bool isPart, string what, string from, string to)
        {
            ParsekLog.Info("Route",
                $"RouteCargo: route {RouteIds.Short(route)} stop={stopIndex.ToString(IC)} " +
                $"{(isPart ? "part" : "resource")}={item} {what} {from}->{to}");
        }
    }
}
