using System;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Moves a supply route to the interval of its "every N runs"
    /// (<see cref="Route.CadenceMultiplier"/>) without touching the run under way: the loop starts over
    /// at the launch of the run that is flying, or flew last, so that ship stays where it is, a dock it
    /// has made stays paid once, a dock still ahead is paid when it docks, and the next launch keeps the
    /// new distance from it. A route whose interval cannot move yet keeps the old one beside the new N
    /// (<see cref="IntervalIsStale"/>, also in its save) and is asked again at the end of every tick.
    /// </summary>
    internal static class RouteIntervalSwitch
    {
        private const string Tag = "Route";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // Two launches this close are the same launch: a schedule finds a launch again from its period.
        private const double SameLaunchSeconds = 1.0;

        // How far an interval may be from a whole number of runs, as a share of one run.
        private const double WholeRunsTolerance = 1e-6;

        /// <summary>True when the route's interval is that of another N than its own. Pure.</summary>
        internal static bool IntervalIsStale(Route route)
            => route != null && route.IsLoopRoute
                && IsIntervalOfAnotherN(route.DispatchInterval, route.RunSeconds, route.CadenceMultiplier);

        /// <summary>True for an interval of a whole number of runs that is not <paramref name="multiplier"/>
        /// of them. Any other interval is no player's choice and is left alone. Pure.</summary>
        internal static bool IsIntervalOfAnotherN(double interval, double runSeconds, int multiplier)
        {
            return IsWholeRuns(interval, runSeconds)
                && Math.Round(interval / runSeconds) != Route.ClampCadenceMultiplier(multiplier);
        }

        /// <summary>True for an interval of one or more whole runs. Pure.</summary>
        internal static bool IsWholeRuns(double interval, double runSeconds)
        {
            double runs = interval / runSeconds;
            return runSeconds > 0.0 && runs > 0.5 && !double.IsInfinity(runs)
                && Math.Abs(runs - Math.Round(runs)) <= WholeRunsTolerance;
        }

        /// <summary>How many runs an interval is: its own whole number, or <paramref name="multiplier"/> when
        /// it is none. Pure.</summary>
        internal static int RunsOf(double interval, double runSeconds, int multiplier)
            => IsIntervalOfAnotherN(interval, runSeconds, multiplier)
                ? Route.ClampCadenceMultiplier((int)Math.Min(int.MaxValue, Math.Round(interval / runSeconds)))
                : Route.ClampCadenceMultiplier(multiplier);

        /// <summary>The end of a route tick, every owed window flown: a running route whose interval waited
        /// moves now if it can. Never throws.</summary>
        internal static void AfterTick(Route route, double currentUT)
        {
            if (!IntervalIsStale(route) || !RouteStatusPolicy.GhostDriving(route.Status))
                return;
            try
            {
                TryMove(route, currentUT);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "interval-switch-failed-" + route.Id,
                    $"Route interval: route {RouteIds.Short(route.Id)} switch failed: " +
                    $"{ex.GetType().Name}: {ex.Message}", 60.0);
            }
        }

        /// <summary>
        /// Moves <paramref name="route"/> to the interval of its N at <paramref name="currentUT"/>. False,
        /// with nothing changed, while it has no loop unit, finishes a run on an earlier timing
        /// (<c>RouteOrchestrator.SettleHandOver</c> sets the interval then), still owes a window, or the
        /// new clock would not keep the ship that is in the air.
        /// </summary>
        internal static bool TryMove(Route route, double currentUT)
        {
            GhostPlaybackLogic.LoopUnit? unitOpt = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
            if (!unitOpt.HasValue)
                return Wait(route, "no-loop-unit", currentUT);
            GhostPlaybackLogic.LoopUnit unit = unitOpt.Value;
            if (unit.EarlierRun != null)
                return Wait(route, "timing-hand-over", currentUT);
            if (unit.Launches.StationLadder != null)
            {
                RouteCadence.MoveLadderInterval(route, unit.Launches.StationLadder, currentUT);
                return true;
            }
            double fromInterval = route.DispatchInterval;
            double toInterval = RouteCadence.DeriveDispatchInterval(route.CadenceMultiplier, route.RunSeconds);
            if (RouteLoopClock.DeriveWindowBasis(unit) == RouteWindowBasis.ReaimWindows)
            {
                // Transfer windows are counted, not timed: N picks every Nth of them, and the first one
                // after the change is the new count's first.
                route.DispatchInterval = toInterval;
                route.WindowAnchorCycleIndex = -1;
                Log(route, fromInterval, "transfer windows counted by N", currentUT);
                return true;
            }

            if (RouteOrchestrator.WaitsForItsLaunches(route, unit, currentUT))
                return Wait(route, "launches-worked-out", currentUT);
            RouteOrchestrator.SeedPendingCursors(route, unit, currentUT);
            if (RouteOrchestrator.NextOwedWindow(route, unit, currentUT, out _))
                return Wait(route, "owes-a-window", currentUT);
            if (!RouteLoopClock.TryGetRouteLoopState(unit, currentUT, out _, out long cycle, out bool parked))
            {
                // Nothing has launched on this clock. A launch list built again for the new interval may have a
                // launch before now, when its station flies another orbit since: only those from now on count.
                route.DispatchInterval = toInterval;
                RouteOrchestrator.RestartLoopObservation(route, Math.Max(route.LoopAnchorUT, currentUT));
                Log(route, fromInterval, "before the first launch", currentUT);
                return true;
            }

            // A route paused in the middle of a run finishes that one when it is sent on, however long ago
            // it launched.
            bool pausedMidRun = route.Status == RouteStatus.Paused && RouteOrchestrator.IsRunUnderWay(route);
            long kept = pausedMidRun ? Math.Min(cycle, NewestFired(route)) : cycle;
            double launchUT = unit.Launches.LaunchUT(kept);
            if (!pausedMidRun && !parked && route.StaySwitch != null
                && Math.Abs(route.StaySwitch.IntervalWaitLaunchUT - launchUT) <= SameLaunchSeconds)
                return false;

            double fromAnchor = route.LoopAnchorUT, fromRules = route.LoopRules107FromUT;
            route.DispatchInterval = toInterval;
            if (TryStartAt(route, launchUT, launchUT, pausedMidRun, currentUT, out GhostPlaybackLogic.LoopUnit moved, out long newCycle))
            {
                CountFrom(route, kept, newCycle);
                RouteOrchestrator.StampCursorClock(route, moved);
                Log(route, fromInterval,
                    $"counted from the launch at {launchUT.ToString("R", IC)} (cycle {kept.ToString(IC)}->{newCycle.ToString(IC)}, " +
                    $"{(parked ? "landed" : "in the air")}) loopAnchorUT {fromAnchor.ToString("R", IC)}->" +
                    $"{route.LoopAnchorUT.ToString("R", IC)}", currentUT);
                return true;
            }
            if (parked && !pausedMidRun)
            {
                // The last ship is down and the new clock has no launch where it left: the next one keeps its
                // distance from it, or goes now when that is over.
                RouteOrchestrator.RestartLoopObservation(route, Math.Max(currentUT, launchUT + toInterval));
                Log(route, fromInterval,
                    $"next launch from {route.LoopAnchorUT.ToString("R", IC)} on (the last one left at " +
                    $"{launchUT.ToString("R", IC)})", currentUT);
                return true;
            }
            route.DispatchInterval = fromInterval;
            route.LoopAnchorUT = fromAnchor;
            route.LoopRules107FromUT = fromRules;
            if (route.StaySwitch == null)
                route.StaySwitch = new RouteStaySwitchState();
            route.StaySwitch.IntervalWaitLaunchUT = launchUT;
            return Wait(route, "ship-in-the-air-would-move", currentUT);
        }

        // Anchors the loop so that its clock has a launch at launchUT which is the one up now (or, for a
        // paused run, the one it had left on). A run that leaves out its start is anchored that much earlier.
        private static bool TryStartAt(Route route, double anchorUT, double launchUT, bool pausedMidRun,
            double currentUT, out GhostPlaybackLogic.LoopUnit unit, out long cycle)
        {
            unit = default(GhostPlaybackLogic.LoopUnit);
            cycle = -1;
            if (double.IsNaN(launchUT) || double.IsInfinity(launchUT))
                return false;
            for (int tries = 0; tries < 2; tries++)
            {
                route.MoveLoopAnchor(anchorUT);
                GhostPlaybackLogic.LoopUnit? built = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
                if (!built.HasValue || built.Value.EarlierRun != null)
                    return false;
                unit = built.Value;
                double atUT = pausedMidRun ? Math.Min(currentUT, launchUT + SameLaunchSeconds) : currentUT;
                if (RouteLoopClock.TryGetRouteLoopState(unit, atUT, out _, out cycle, out _)
                    && Math.Abs(unit.Launches.LaunchUT(cycle) - launchUT) <= SameLaunchSeconds)
                    return true;
                double late = unit.Launches.LaunchUT(0) - launchUT;
                if (!(late > 0.0) || double.IsInfinity(late))
                    return false;
                anchorUT -= late;
            }
            return false;
        }

        // Every dock passed so far is paid: a cursor at the kept run has it, one behind it still has it ahead.
        private static void CountFrom(Route route, long kept, long cycle)
        {
            RouteOrchestrator.RunShift runs = RouteOrchestrator.RunsBeforeShift(route);
            for (int i = 0; runs != null && i < runs.Cycles.Length; i++)
                runs.Cycles[i] += cycle - kept;
            route.LastObservedLoopCycleIndex = route.LastObservedLoopCycleIndex >= kept ? cycle : cycle - 1;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
            {
                RouteStop stop = route.Stops[i];
                if (stop != null)
                    stop.LastFiredCycleIndex = stop.LastFiredCycleIndex >= kept ? cycle : cycle - 1;
            }
            RouteOrchestrator.KeepRuns(route, runs);
            route.WindowAnchorCycleIndex = -1;
            route.ClearLadderBase();
        }

        private static long NewestFired(Route route)
        {
            long newest = -1;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                if (route.Stops[i] != null)
                    newest = Math.Max(newest, route.Stops[i].LastFiredCycleIndex);
            return newest;
        }

        private static bool Wait(Route route, string why, double currentUT)
        {
            ParsekLog.VerboseRateLimited(Tag, "interval-switch-wait-" + route.Id + "-" + why,
                $"Route interval: route {RouteIds.Short(route.Id)} keeps {route.DispatchInterval.ToString("R", IC)} " +
                $"for now ({why}), cadence={route.CadenceMultiplier.ToString(IC)}x at ut={currentUT.ToString("R", IC)}", 30.0);
            return false;
        }

        private static void Log(Route route, double fromInterval, string how, double currentUT)
        {
            if (route.StaySwitch != null)
                route.StaySwitch.IntervalWaitLaunchUT = double.NaN;
            ParsekLog.Info(Tag,
                $"Route interval: route {RouteIds.Short(route.Id)} {fromInterval.ToString("R", IC)}->" +
                $"{route.DispatchInterval.ToString("R", IC)} cadence={route.CadenceMultiplier.ToString(IC)}x " +
                $"lastObserved={route.LastObservedLoopCycleIndex.ToString(IC)} {how} at ut={currentUT.ToString("R", IC)}");
        }
    }
}
