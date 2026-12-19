using System;

namespace Parsek.Logistics
{
    /// <summary>
    /// One window a loop route owes (docs/dev/plans/plan-route-warp-catch-up.md 4.2): the
    /// cycle, the stop it belongs to and the moment the ghost docks there.
    /// </summary>
    internal readonly struct OwedWindow
    {
        internal OwedWindow(
            long cycle, int stopIndex, double instantUT,
            DockInstantMethod method, DockInstantRefusal refusal)
        {
            Cycle = cycle;
            StopIndex = stopIndex;
            InstantUT = instantUT;
            Method = method;
            Refusal = refusal;
        }

        /// <summary>The loop cycle (run) the window belongs to.</summary>
        internal long Cycle { get; }

        /// <summary>The stop index on a multi-stop route; -1 on a single-stop route, whose
        /// window is the route-level <c>RecordedDockUT</c> under
        /// <c>LastObservedLoopCycleIndex</c>.</summary>
        internal int StopIndex { get; }

        /// <summary>The game UT the ghost docks there: the run's time for its checks and its
        /// <c>runUT</c>. The tick UT when <see cref="IsInstantApproximate"/>.</summary>
        internal double InstantUT { get; }

        /// <summary>How the instant was found; <see cref="DockInstantMethod.None"/> when it
        /// fell back to the tick UT.</summary>
        internal DockInstantMethod Method { get; }

        /// <summary>Why the instant fell back to the tick UT (None otherwise).</summary>
        internal DockInstantRefusal Refusal { get; }

        /// <summary>True when the instant could not be resolved and is the tick UT: the run
        /// is still owed and flown, only its moment is approximate (plan 4.1 fail-safe).</summary>
        internal bool IsInstantApproximate => Method == DockInstantMethod.None;
    }

    // Warp catch-up (docs/dev/plans/plan-route-warp-catch-up.md, step 1): which windows a loop
    // route owes and when, and the cursor seed of a reset that keeps the anchor. Pure over the
    // route and its resolved unit; nothing in the live tick calls this yet (step 2 does).
    internal static partial class RouteOrchestrator
    {
        /// <summary>Most doublings of the backward step that brackets an owed window's
        /// instant on a unit that needs a bisection.</summary>
        internal const int OwedWindowBracketMaxDoublings = 64;

        /// <summary>
        /// The earliest window <paramref name="route"/> owes at <paramref name="tickUT"/>, or
        /// false when it owes none (plan 4.2). Owed is recomputed from the persisted cursors and
        /// the clock, never stored:
        /// <list type="bullet">
        ///   <item>single-stop: cycle <c>LastObservedLoopCycleIndex + 1</c> at the route-level
        ///     <c>RecordedDockUT</c>;</item>
        ///   <item>multi-stop: for every stop, cycle <c>LastFiredCycleIndex + 1</c> at the stop's
        ///     <c>RecordedDockUT</c>; the earliest instant wins, ties by dock UT then stop
        ///     order.</item>
        /// </list>
        /// A window is owed when its dock lies in the span and the clock's dock cycle index at
        /// <paramref name="tickUT"/> has reached its cycle: the same test as today's crossing
        /// detector (<see cref="RouteLoopClock.TryGetOwedDockCrossing"/>), one cycle at a time
        /// instead of collapsed to the newest. A route that is not ghost-driving owes nothing.
        /// The instant comes from <see cref="RouteLoopClock.TryGetDockInstant"/>; when that
        /// refuses an owed window (a descent-trigger unit, todo
        /// REAIM-S4-DELIVERY-OFFSET-COLD-CACHE, or a clock that is not monotonic) the window is
        /// still owed and its instant is the tick UT, with one rate-limited log line.
        /// </summary>
        internal static bool NextOwedWindow(
            Route route, GhostPlaybackLogic.LoopUnit unit, double tickUT, out OwedWindow window)
        {
            window = default(OwedWindow);
            if (route == null || !RouteStatusPolicy.GhostDriving(route.Status))
                return false;

            if (route.Stops == null || route.Stops.Count <= 1)
            {
                long cycle = NextCycleAfter(route.LastObservedLoopCycleIndex);
                if (!IsWindowOwed(unit, route.RecordedDockUT, cycle, tickUT))
                    return false;
                window = ResolveOwedWindow(route, unit, route.RecordedDockUT, cycle, -1, tickUT);
                return true;
            }

            bool found = false;
            double bestDockUT = double.PositiveInfinity;
            for (int i = 0; i < route.Stops.Count; i++)
            {
                RouteStop stop = route.Stops[i];
                if (stop == null)
                    continue;
                long cycle = NextCycleAfter(stop.LastFiredCycleIndex);
                if (!IsWindowOwed(unit, stop.RecordedDockUT, cycle, tickUT))
                    continue;
                OwedWindow candidate = ResolveOwedWindow(route, unit, stop.RecordedDockUT, cycle, i, tickUT);
                if (!found || IsEarlierWindow(candidate, stop.RecordedDockUT, window, bestDockUT))
                {
                    window = candidate;
                    bestDockUT = stop.RecordedDockUT;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>The cycle after a cursor; a cursor below -1 owes from cycle 0.</summary>
        internal static long NextCycleAfter(long cursor)
        {
            return cursor < -1 ? 0L : cursor + 1;
        }

        /// <summary>True when the window of <paramref name="cycle"/> at
        /// <paramref name="recordedDockUT"/> is owed at <paramref name="tickUT"/>: its dock lies
        /// in the span and the clock has reached it. Pure.</summary>
        internal static bool IsWindowOwed(
            GhostPlaybackLogic.LoopUnit unit, double recordedDockUT, long cycle, double tickUT)
        {
            if (cycle < 0 || !RouteLoopClock.IsDockUTInSpan(unit, recordedDockUT))
                return false;
            return RouteLoopClock.DockCycleIndexAt(unit, recordedDockUT, tickUT) >= cycle;
        }

        /// <summary>Earlier instant first; then the earlier dock (dock order), then the lower
        /// stop index.</summary>
        private static bool IsEarlierWindow(
            OwedWindow candidate, double candidateDockUT, OwedWindow best, double bestDockUT)
        {
            if (candidate.InstantUT != best.InstantUT)
                return candidate.InstantUT < best.InstantUT;
            if (candidateDockUT != bestDockUT)
                return candidateDockUT < bestDockUT;
            return candidate.StopIndex < best.StopIndex;
        }

        /// <summary>
        /// The instant of an OWED window (the caller checked it is owed at
        /// <paramref name="tickUT"/>). A closed-form unit needs no bracket; any other unit
        /// brackets the instant by stepping back from the tick in doubling steps until the
        /// clock has not yet reached the cycle, then bisects. A refusal falls back to the tick
        /// UT and logs one rate-limited line naming the reason.
        /// </summary>
        private static OwedWindow ResolveOwedWindow(
            Route route, GhostPlaybackLogic.LoopUnit unit, double recordedDockUT, long cycle,
            int stopIndex, double tickUT)
        {
            double loUT = double.NegativeInfinity;
            if (!RouteLoopClock.IsClosedFormDockInstantUnit(unit) && !unit.HasDescentTrigger)
                loUT = BracketOwedInstantLow(unit, recordedDockUT, cycle, tickUT);

            // The window is owed at the tick, so its instant is at or before it; widen the
            // high end by the bisection tolerance so a closed-form instant that rounds a
            // hair past the tick is still placed (and then clamped back to the tick).
            double hiUT = tickUT + RouteLoopClock.DockInstantToleranceSeconds;
            if (RouteLoopClock.TryGetDockInstant(
                    unit, recordedDockUT, cycle, loUT, hiUT,
                    out double instant, out DockInstantMethod method, out DockInstantRefusal refusal))
            {
                if (instant > tickUT)
                    instant = tickUT;
                return new OwedWindow(cycle, stopIndex, instant, method, refusal);
            }

            LogOwedInstantFallback(route, cycle, stopIndex, tickUT, refusal);
            return new OwedWindow(cycle, stopIndex, tickUT, DockInstantMethod.None, refusal);
        }

        /// <summary>
        /// A low bracket for an owed window's instant: the first UT, stepping back from
        /// <paramref name="tickUT"/> by one span or cadence and doubling the step, at which the
        /// dock cycle index is still below <paramref name="cycle"/>. Before the first launch
        /// the index reads -1, so the walk ends at the latest there. Returns the last UT tried
        /// when the doublings run out (the bisection then refuses it). Pure.
        /// </summary>
        internal static double BracketOwedInstantLow(
            GhostPlaybackLogic.LoopUnit unit, double recordedDockUT, long cycle, double tickUT)
        {
            double step = Math.Max(
                Math.Max(unit.CadenceSeconds, unit.SpanEndUT - unit.SpanStartUT), 1.0);
            double lo = tickUT - step;
            for (int i = 0; i < OwedWindowBracketMaxDoublings
                && RouteLoopClock.DockCycleIndexAt(unit, recordedDockUT, lo) >= cycle; i++)
            {
                step *= 2.0;
                lo = tickUT - step;
            }
            return lo;
        }

        private static void LogOwedInstantFallback(
            Route route, long cycle, int stopIndex, double tickUT, DockInstantRefusal refusal)
        {
            string message =
                $"Route catch-up: route {ShortIdForLog(route)} owed window cycle={cycle.ToString(IC)} " +
                $"stop={stopIndex.ToString(IC)} instant unresolved ({refusal}); " +
                $"using tick ut={tickUT.ToString("R", IC)}";
            string key = "owed-instant-fallback-" + (route.Id ?? string.Empty) + "-" + refusal;
            if (refusal == DockInstantRefusal.DescentTriggerColdCache)
            {
                // A designed refusal while REAIM-S4-DELIVERY-OFFSET-COLD-CACHE is open.
                ParsekLog.InfoRateLimited(Tag, key,
                    message + " (descent-trigger unit: waits for REAIM-S4-DELIVERY-OFFSET-COLD-CACHE)");
            }
            else
            {
                // The clock disagreed with itself (not monotonic, or the bracket ran out).
                ParsekLog.WarnRateLimited(Tag, key, message + " (clock not monotonic or bracket exhausted)");
            }
        }

        /// <summary>
        /// The kind-2 cursor reset of plan 4.2: a reset that KEEPS the loop anchor (a cadence
        /// change, a rewind whose save cursors are not restored, the tick that finds no loop
        /// unit) asks for a seed, so the time before it owes no backlog. The kind-1 reset
        /// (<see cref="RestartLoopObservation"/>: Activate, Send once, endpoint rescan) moves
        /// the anchor and clears the request instead. Logs one line when the flag changes.
        /// </summary>
        internal static void MarkCursorSeedPending(Route route, string reason)
        {
            if (route == null || route.CursorSeedPending)
                return;
            route.CursorSeedPending = true;
            ParsekLog.Info(Tag,
                $"Route cursor seed: route {ShortIdForLog(route)} seed pending ({reason ?? "<none>"}) " +
                $"lastObserved={route.LastObservedLoopCycleIndex.ToString(IC)}");
        }

        /// <summary>
        /// Applies a pending cursor seed (<see cref="Route.CursorSeedPending"/>) at the first
        /// tick with a resolved <paramref name="unit"/>, and clears the flag: every loop cursor
        /// is raised to the newest passed dock cycle minus one, so that newest crossing is the
        /// one owed (today's first-observation result) and nothing before it.
        ///
        /// <para>On a multi-stop route "the newest passed dock cycle" is the newest cycle whose
        /// FIRST window (the stop with the lowest in-span dock UT) has passed, and every stop
        /// and the route cursor get it minus one: the seed never splits a cycle, so a tick
        /// between two docks of a cycle owes that cycle whole (the first window now, the later
        /// ones as the clock reaches them).</para>
        ///
        /// <para>A cursor is never lowered: a cursor already past the seed keeps its value, so a
        /// flag that outlives its reason cannot replay a delivered run. Returns true when the
        /// flag was set (and is now cleared). Pure apart from the route fields and one Info
        /// line.</para>
        /// </summary>
        internal static bool SeedPendingCursors(
            Route route, GhostPlaybackLogic.LoopUnit unit, double tickUT)
        {
            if (route == null || !route.CursorSeedPending)
                return false;

            long newest;
            int raised = 0;
            long prevObserved = route.LastObservedLoopCycleIndex;
            if (route.Stops == null || route.Stops.Count <= 1)
            {
                newest = RouteLoopClock.IsDockUTInSpan(unit, route.RecordedDockUT)
                    ? RouteLoopClock.DockCycleIndexAt(unit, route.RecordedDockUT, tickUT)
                    : -1L;
                long seed = Math.Max(-1L, newest - 1);
                if (route.LastObservedLoopCycleIndex < seed)
                {
                    route.LastObservedLoopCycleIndex = seed;
                    raised++;
                }
            }
            else
            {
                double firstDockUT = double.PositiveInfinity;
                for (int i = 0; i < route.Stops.Count; i++)
                {
                    RouteStop s = route.Stops[i];
                    if (s != null && RouteLoopClock.IsDockUTInSpan(unit, s.RecordedDockUT)
                        && s.RecordedDockUT < firstDockUT)
                        firstDockUT = s.RecordedDockUT;
                }
                newest = double.IsPositiveInfinity(firstDockUT)
                    ? -1L
                    : RouteLoopClock.DockCycleIndexAt(unit, firstDockUT, tickUT);
                long seed = Math.Max(-1L, newest - 1);
                for (int i = 0; i < route.Stops.Count; i++)
                {
                    RouteStop s = route.Stops[i];
                    if (s != null && s.LastFiredCycleIndex < seed)
                    {
                        s.LastFiredCycleIndex = seed;
                        raised++;
                    }
                }
                if (route.LastObservedLoopCycleIndex < seed)
                {
                    route.LastObservedLoopCycleIndex = seed;
                    raised++;
                }
            }

            route.CursorSeedPending = false;
            ParsekLog.Info(Tag,
                $"Route cursor seed: route {ShortIdForLog(route)} seeded at ut={tickUT.ToString("R", IC)} " +
                $"newestDockCycle={newest.ToString(IC)} lastObserved {prevObserved.ToString(IC)}->" +
                $"{route.LastObservedLoopCycleIndex.ToString(IC)} cursorsRaised={raised.ToString(IC)} " +
                $"stops={(route.Stops?.Count ?? 0).ToString(IC)}");
            return true;
        }
    }
}
