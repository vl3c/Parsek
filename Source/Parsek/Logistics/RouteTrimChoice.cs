namespace Parsek.Logistics
{
    /// <summary>
    /// Where a supply route's loop starts (plan-route-loop-start-choice.md 2.1).
    /// Persisted as its integer value on <see cref="Route.StartKind"/>, so the
    /// numbers are append-only.
    /// </summary>
    internal enum RouteStartKind
    {
        /// <summary>The automatic origin: KSC launch, start-docked proof, the
        /// mid-tree lift for a non-KSC root, harvest origin or pickup origin.
        /// Exactly today's analysis and build.</summary>
        Default = 0,

        /// <summary>The loop starts at the UNDOCK of a chosen docking-port cargo
        /// window, which becomes the route origin (plan 2.2).</summary>
        Stop = 1,

        /// <summary>The loop starts at the first contributing harvest window
        /// (plan 2.4). Not built yet: the analysis refuses it.</summary>
        Harvest = 2
    }

    /// <summary>The start half of a <see cref="RouteTrimChoice"/>.</summary>
    internal sealed class RouteStartChoice
    {
        public RouteStartKind Kind;

        /// <summary>The cargo window whose undock starts the loop; Stop only.</summary>
        public string WindowId;
    }

    /// <summary>
    /// A player's trim of a route's loop. A null choice, or a Default start with
    /// no end window, is the untrimmed route.
    /// </summary>
    internal sealed class RouteTrimChoice
    {
        public RouteStartChoice Start;

        /// <summary>
        /// The cargo window whose stop ends the loop: windows after it are not
        /// part of the route and the span ends at its dock. Null or empty keeps
        /// every window (the loop ends at the last stop).
        /// </summary>
        public string EndWindowId;

        /// <summary>The start kind of <paramref name="choice"/>; Default for null.</summary>
        internal static RouteStartKind StartKindOf(RouteTrimChoice choice)
        {
            return choice?.Start?.Kind ?? RouteStartKind.Default;
        }

        /// <summary>
        /// True when <paramref name="choice"/> asks for the untrimmed route: null,
        /// or a Default start with no end window. Such a choice takes exactly
        /// today's code path.
        /// </summary>
        internal static bool IsDefaultChoice(RouteTrimChoice choice)
        {
            return StartKindOf(choice) == RouteStartKind.Default
                && string.IsNullOrEmpty(choice?.EndWindowId);
        }

        /// <summary>A compact log form, e.g. <c>start=Stop:w-dock2 end=w-dock3</c>;
        /// the end part only when an end window is set.</summary>
        internal static string Describe(RouteTrimChoice choice)
        {
            RouteStartKind kind = StartKindOf(choice);
            string start = kind == RouteStartKind.Stop
                ? "Stop:" + (string.IsNullOrEmpty(choice?.Start?.WindowId) ? "<none>" : choice.Start.WindowId)
                : kind.ToString();
            string described = "start=" + start;
            if (!string.IsNullOrEmpty(choice?.EndWindowId))
                described += " end=" + choice.EndWindowId;
            return described;
        }
    }
}
