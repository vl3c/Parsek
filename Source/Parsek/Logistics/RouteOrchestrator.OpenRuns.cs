using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>A run of a route with several stops that has flown its first window and not its last.</summary>
    internal struct OpenRouteRun
    {
        /// <summary>The launch it flies, in the numbers the route's cursors count.</summary>
        internal long Cycle;
        /// <summary>The id its rows carry.</summary>
        internal string CycleId;
    }

    // The runs under way of a route with several stops (Route.OpenRuns), oldest first. Several ships of one
    // flight can be between their stops at once, so the stops' cursors alone do not say which runs are: a stop
    // cursor counts every launch that has passed the stop, and only an open run brings something there.
    internal static partial class RouteOrchestrator
    {
        /// <summary>The id of the run being flown, or else of the one the route sends next: that of a run the loop's
        /// restart dropped, before a new one.</summary>
        internal static string NextCycleId(Route route) =>
            route.FlyingRunId ?? (route.DroppedRunIds != null ? route.DroppedRunIds[0] : NewCycleId(route));

        /// <summary>An id no run has had: every run that began or was held has taken one number.</summary>
        private static string NewCycleId(Route route) =>
            "cycle-" + (route.CompletedCycles + route.SkippedCycles
                + (route.OpenRuns?.Count ?? 0) + (route.DroppedRunIds?.Count ?? 0)).ToString(IC);

        /// <summary>
        /// The ids of the runs under way, oldest first; for a route none is noted on, the id it uses next, which is
        /// that of the run a save from before the list has under way. With <paramref name="dropped"/> the runs the
        /// loop's restart dropped come first. Pure.
        /// </summary>
        internal static List<string> OpenRunIds(Route route, bool dropped = false)
        {
            var ids = new List<string>();
            if (dropped && route.DroppedRunIds != null)
                ids.AddRange(route.DroppedRunIds);
            for (int i = 0; route.OpenRuns != null && i < route.OpenRuns.Count; i++)
                ids.Add(route.OpenRuns[i].CycleId);
            if (ids.Count == 0)
                ids.Add(NextCycleId(route));
            return ids;
        }

        private static bool HasOpenRuns(Route route) => route.OpenRuns != null && route.OpenRuns.Count > 0;

        private static int IndexOfOpenRun(Route route, long cycle)
        {
            for (int i = 0; route.OpenRuns != null && i < route.OpenRuns.Count; i++)
                if (route.OpenRuns[i].Cycle == cycle)
                    return i;
            return -1;
        }

        private static void OpenRun(Route route, long cycle, string cycleId)
        {
            (route.OpenRuns = route.OpenRuns ?? new List<OpenRouteRun>()).Add(
                new OpenRouteRun { Cycle = cycle, CycleId = cycleId });
            if (route.DroppedRunIds != null && route.DroppedRunIds.Remove(cycleId) && route.DroppedRunIds.Count == 0)
                route.DroppedRunIds = null;
        }

        /// <summary>The loop starts over: no run is under way any more, and the next ones take the ids of those that
        /// were. Asked before the cursors are reset.</summary>
        internal static void DropOpenRuns(Route route)
        {
            AdoptOpenRun(route);
            if (HasOpenRuns(route))
            {
                ParsekLog.Info(Tag, $"Route runs: route {ShortIdForLog(route)} starts over, the next runs go on with " +
                    FormatOpenRuns(route));
                (route.DroppedRunIds = route.DroppedRunIds ?? new List<string>()).AddRange(OpenRunIds(route));
            }
            route.OpenRuns = null;
        }

        // The last window of the run is flown. With no run left under way nothing is owed behind the first stop.
        private static void CloseRun(GhostPlaybackLogic.LoopUnit unit, Route route, long cycle)
        {
            int index = IndexOfOpenRun(route, cycle);
            if (index >= 0)
                route.OpenRuns.RemoveAt(index);
            if (!HasOpenRuns(route))
                route.OpenRuns = null;
            int first = FirstStopInSpan(route, unit);
            SnapCycleCursors(route, first < 0 ? cycle : Math.Max(cycle, route.Stops[first].LastFiredCycleIndex));
        }

        /// <summary>
        /// Notes the run a route has under way that was loaded from a save without the list, or whose fields a test
        /// set: such a route had one at the most (<see cref="IsLoneCycleUnderWay"/>). True when it did.
        /// </summary>
        internal static bool AdoptOpenRun(Route route)
        {
            if (route == null || HasOpenRuns(route) || !IsLoneCycleUnderWay(route))
                return false;
            long cycle = HighestFiredCycle(route);
            string cycleId = NextCycleId(route);
            OpenRun(route, cycle, cycleId);
            ParsekLog.Verbose(Tag,
                $"Route runs: route {ShortIdForLog(route)} has {cycleId} under way (loopCycle={cycle.ToString(IC)}), " +
                "read from its stops");
            return true;
        }

        /// <summary>
        /// Raises every stop cursor not yet past <paramref name="cycle"/>, and the route marker, to it (never lowers
        /// one): a run skipped whole, or done. A run under way keeps the windows it still has ahead: no stop passes
        /// one it has not flown there, and the marker none at all. Returns how many cursors moved.
        /// </summary>
        private static int SnapCycleCursors(Route route, long cycle)
        {
            int raised = 0;
            for (int j = 0; j < route.Stops.Count; j++)
            {
                RouteStop s = route.Stops[j];
                if (s == null)
                    continue;
                long to = cycle;
                for (int i = 0; route.OpenRuns != null && i < route.OpenRuns.Count; i++)
                    if (route.OpenRuns[i].Cycle > s.LastFiredCycleIndex)
                    {
                        to = Math.Min(to, route.OpenRuns[i].Cycle - 1L);
                        break;
                    }
                if (s.LastFiredCycleIndex < to)
                {
                    s.LastFiredCycleIndex = to;
                    raised++;
                }
            }
            long marker = HasOpenRuns(route) ? Math.Min(cycle, route.OpenRuns[0].Cycle - 1L) : cycle;
            if (route.LastObservedLoopCycleIndex < marker)
            {
                route.LastObservedLoopCycleIndex = marker;
                raised++;
            }
            return raised;
        }

        /// <summary>The runs under way while the cursors move to other numbers (<see cref="KeepRuns"/>).</summary>
        internal sealed class RunShift
        {
            /// <summary>Each run's launch, oldest first: the caller sets it to the new number.</summary>
            internal long[] Cycles;
            /// <summary>How many of the runs each stop has seen: they pass it in order.</summary>
            internal int[] Seen;
        }

        /// <summary>Asked before the route's cursors move to other numbers; null when no run is under way.</summary>
        internal static RunShift RunsBeforeShift(Route route)
        {
            AdoptOpenRun(route);
            if (!HasOpenRuns(route))
                return null;
            List<OpenRouteRun> runs = route.OpenRuns;
            var shift = new RunShift { Cycles = new long[runs.Count], Seen = new int[route.Stops.Count] };
            for (int i = 0; i < runs.Count; i++)
                shift.Cycles[i] = runs[i].Cycle;
            for (int s = 0; s < shift.Seen.Length; s++)
                while (route.Stops[s] != null && shift.Seen[s] < runs.Count
                    && runs[shift.Seen[s]].Cycle <= route.Stops[s].LastFiredCycleIndex)
                    shift.Seen[s]++;
            return shift;
        }

        /// <summary>
        /// Puts the runs under way on their new numbers after the cursors have moved: at or below
        /// <paramref name="newestPassed"/> where there is room, since each has passed the first stop, and no two on
        /// one. Every run then still owes exactly the stops it owed before.
        /// </summary>
        internal static void KeepRuns(Route route, RunShift shift, long newestPassed = long.MaxValue)
        {
            if (shift == null)
                return;
            List<OpenRouteRun> runs = route.OpenRuns;
            int count = runs.Count;
            string before = FormatOpenRuns(route);
            var to = new long[count];
            for (int i = count - 1; i >= 0; i--)
                to[i] = Math.Min(shift.Cycles[i],
                    i == count - 1 ? Math.Max(newestPassed, 0L) : to[i + 1] - 1L);
            for (int i = 0; i < count; i++)
            {
                OpenRouteRun run = runs[i];
                run.Cycle = Math.Max(to[i], i == 0 ? 0L : runs[i - 1].Cycle + 1L);
                runs[i] = run;
            }
            for (int s = 0; s < shift.Seen.Length; s++)
            {
                RouteStop stop = route.Stops[s];
                int seen = shift.Seen[s];
                if (stop == null)
                    continue;
                if (seen > 0)
                    stop.LastFiredCycleIndex = Math.Max(stop.LastFiredCycleIndex, runs[seen - 1].Cycle);
                if (seen < count)
                    stop.LastFiredCycleIndex = Math.Min(stop.LastFiredCycleIndex, runs[seen].Cycle - 1L);
            }
            route.LastObservedLoopCycleIndex = Math.Min(route.LastObservedLoopCycleIndex, runs[0].Cycle - 1L);
            string after = FormatOpenRuns(route);
            if (after != before)
                ParsekLog.Info(Tag, $"Route runs: route {ShortIdForLog(route)} under way {before} -> {after}");
        }

        /// <summary>The runs under way as <c>id@launch</c>, for the log. Pure.</summary>
        internal static string FormatOpenRuns(Route route) => route.OpenRuns == null ? "[]"
            : "[" + string.Join(" ", route.OpenRuns.ConvertAll(r => r.CycleId + "@" + r.Cycle.ToString(IC))) + "]";

        // The stop every run comes to first; -1 when no stop's dock lies in the span.
        private static int FirstStopInSpan(Route route, in GhostPlaybackLogic.LoopUnit unit)
        {
            int first = -1;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                if (route.Stops[i] != null && RouteLoopClock.IsDockUTInSpan(unit, route.Stops[i].RecordedDockUT)
                    && (first < 0 || route.Stops[i].RecordedDockUT < route.Stops[first].RecordedDockUT))
                    first = i;
            return first;
        }
    }
}
