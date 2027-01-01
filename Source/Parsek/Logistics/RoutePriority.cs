using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The Logistics window's Priority stepper, without IMGUI. The player reads the number with the
    /// sign turned: a higher one is more important, while <see cref="Route.DispatchPriority"/> counts
    /// the other way, as saves of 1.0 do.
    /// </summary>
    internal static class RoutePriority
    {
        /// <summary>The number the player sees: above 0 is more important than the default.</summary>
        internal static int Shown(Route route) => -Route.ClampPriority(route.DispatchPriority);

        /// <summary>"+1", "0", "-1".</summary>
        internal static string Format(int shown) =>
            (shown > 0 ? "+" : string.Empty) + shown.ToString(CultureInfo.InvariantCulture);

        /// <summary>The stored number one click away: <paramref name="delta"/> +1 makes the route more
        /// important. Stays within <see cref="Route.MaxPriority"/>.</summary>
        internal static int Step(int dispatchPriority, int delta)
        {
            return Route.ClampPriority(dispatchPriority - delta);
        }

        /// <summary>
        /// Sets <see cref="Route.DispatchPriority"/>, clamped. It counts from the next launch or loading
        /// on and moves no clock. No-op (logs + returns false) for a null route or an unchanged value.
        /// </summary>
        internal static bool Apply(Route route, int newPriority)
        {
            if (route == null)
            {
                ParsekLog.Verbose("Route", "RoutePriority.Apply: null route, ignored");
                return false;
            }

            int clamped = Route.ClampPriority(newPriority);
            if (clamped == route.DispatchPriority)
            {
                ParsekLog.Verbose("Route",
                    $"RoutePriority.Apply: route {RouteIds.Short(route.Id)} priority unchanged={Number(clamped)} - no-op");
                return false;
            }

            int oldPriority = route.DispatchPriority;
            route.DispatchPriority = clamped;

            ParsekLog.Info("Route",
                $"RoutePriority: route {RouteIds.Short(route.Id)} priority " +
                $"{Number(oldPriority)}->{Number(clamped)} shown={Format(Shown(route))} (stored: lower is more important)");
            return true;
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
