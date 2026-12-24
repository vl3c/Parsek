using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    // "Every N loops" changed on a route that runs on a flat clock or a launch list, whose launches are numbered
    // from the loop anchor and spaced by the interval.
    internal static partial class RouteCadence
    {
        // A launch counts as the same one within this: a station read again moves a listed launch by milliseconds.
        private const double SameLaunchSeconds = 0.5;

        /// <summary>
        /// Changes the interval of a running route without touching what has flown: the new interval counts from
        /// the last launch. Between two runs the loop anchor moves to the earliest next launch, never into the
        /// past, where launches nobody flew would be owed. With a run in the air the clock starts again at that
        /// run's own launch, so the ship stays where it is, the docks it has made stay consumed and the others
        /// deliver when it gets there. Before the first launch only the interval changes.
        /// <para>A launch list may not name that launch as its first one again (it took it as the best of a longer
        /// search). The clock then keeps the interval the run was started with
        /// (<see cref="Route.FlownIntervalSeconds"/>) until <see cref="SettleFlownInterval"/>.</para>
        /// False when the clock says nothing about the route (no length, no launch): the caller resets.
        /// </summary>
        private static bool ChangeIntervalFromLastLaunch(
            Route route, int multiplier, in GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (unit.EarlierRun != null || RouteOrchestrator.IsDegenerateLoopSpan(unit))
                return false;
            bool started = RouteLoopClock.TryGetRouteLoopState(unit, currentUT, out _, out long cycle, out bool parked);
            double launchUT = started ? unit.Launches.LaunchUT(cycle) : double.NaN;
            if (started && (double.IsNaN(launchUT) || double.IsInfinity(launchUT)))
                return false;

            route.ClearLadderBase(); // these launches are no chain
            int oldN = route.CadenceMultiplier;
            double flownInterval = route.ClockIntervalSeconds, oldAnchor = route.LoopAnchorUT;
            long observed = route.LastObservedLoopCycleIndex;
            route.CadenceMultiplier = multiplier;
            route.DispatchInterval = DeriveDispatchInterval(multiplier, route.RunSeconds);
            route.FlownIntervalSeconds = double.NaN;
            string how;
            if (route.DispatchInterval.Equals(flownInterval))
                how = "the clock runs that interval";
            else if (!started || (parked && !RouteOrchestrator.NextOwedWindow(route, unit, currentUT, out _)))
            {
                // Parked since an earlier change: that run is still the last one.
                double lastUT = started ? launchUT : route.SpacedFromLaunchUT;
                bool flown = !double.IsNaN(lastUT);
                how = flown ? "between runs, the next launch not before the anchor" : "before the first launch";
                RestartLoop(route, flown ? Math.Max(currentUT, lastUT + route.DispatchInterval) : oldAnchor, currentUT);
                route.SpacedFromLaunchUT = lastUT;
            }
            else if (TryRestartAtLaunch(route, unit, launchUT, cycle, currentUT))
                how = "the run launched at " + FormatR(launchUT) + " flies on";
            else
            {
                route.FlownIntervalSeconds = flownInterval;
                route.FlownIntervalTriedLaunchUT = launchUT;
                how = "the run launched at " + FormatR(launchUT) + " is finished on interval " + FormatR(flownInterval);
            }

            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info("Route",
                $"RouteCadence: route {ShortId(route.Id)} cadence {oldN.ToString(ic)}x->{multiplier.ToString(ic)}x " +
                $"interval {FormatR(flownInterval)}->{FormatR(route.DispatchInterval)} span={FormatR(route.RunSeconds)} " +
                $"counted from the last launch at ut={FormatR(currentUT)}: {how}, " +
                $"loopAnchorUT {FormatR(oldAnchor)}->{FormatR(route.LoopAnchorUT)} " +
                $"lastObservedLoopCycleIndex {observed.ToString(ic)}->{route.LastObservedLoopCycleIndex.ToString(ic)}");
            return true;
        }

        /// <summary>
        /// Puts a route whose clock still runs the interval an earlier run was started with
        /// (<see cref="Route.FlownIntervalSeconds"/>) on its own interval as soon as that costs no run: at once when
        /// the clock can be started again at the launch of the run in the air (asked once for each launch, since
        /// every try builds the unit), else between two runs. True when the clock changed: its unit must be resolved
        /// again.
        /// </summary>
        internal static bool SettleFlownInterval(Route route, in GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (double.IsNaN(route.FlownIntervalSeconds) || unit.EarlierRun != null)
                return false;
            // A chain and transfer windows do not number their launches by the interval.
            if (unit.Launches.StationLadder != null
                || RouteLoopClock.DeriveWindowBasis(unit) == RouteWindowBasis.ReaimWindows)
            {
                route.FlownIntervalSeconds = double.NaN;
                return true;
            }
            if (RouteLoopClock.TryGetRouteLoopState(unit, currentUT, out _, out long cycle, out bool parked)
                && (!parked || RouteOrchestrator.NextOwedWindow(route, unit, currentUT, out _))
                && Math.Abs(unit.Launches.LaunchUT(cycle) - route.FlownIntervalTriedLaunchUT) <= SameLaunchSeconds)
                return false;
            return ChangeIntervalFromLastLaunch(route, route.CadenceMultiplier, unit, currentUT)
                && double.IsNaN(route.FlownIntervalSeconds);
        }

        // Starts the loop again at the launch of the run in the air, or just before it: a list whose windows moved by a
        // hair would otherwise take the one after. False, with the route as it was, unless the new clock has that
        // launch as its first one, is in it now and ends it when it would have ended.
        private static bool TryRestartAtLaunch(
            Route route, in GhostPlaybackLogic.LoopUnit unit, double launchUT, long cycle, double currentUT)
        {
            // A dock of an earlier run still owed is on a launch the new clock would not have.
            if (OldestCursor(route) < cycle - 1)
                return false;
            double oldAnchor = route.LoopAnchorUT;
            foreach (double anchorUT in new[] { launchUT, launchUT - 1.0 })
            {
                route.LoopAnchorUT = anchorUT;
                GhostPlaybackLogic.LoopUnit? again = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
                route.LoopAnchorUT = oldAnchor;
                if (!again.HasValue
                    || !(Math.Abs(again.Value.Launches.LaunchUT(0) - launchUT) <= SameLaunchSeconds)
                    || !(Math.Abs(again.Value.Launches.EndUT(0) - unit.Launches.EndUT(cycle)) <= SameLaunchSeconds)
                    || !RouteLoopClock.TryGetRouteLoopState(again.Value, currentUT, out _, out long now, out _) || now != 0)
                    continue;
                long routeCursor = route.LastObservedLoopCycleIndex >= cycle ? 0 : -1;
                var stops = new List<long>();
                for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                    stops.Add(route.Stops[i] != null && route.Stops[i].LastFiredCycleIndex >= cycle ? 0 : -1);
                RestartLoop(route, anchorUT, currentUT);
                route.LastObservedLoopCycleIndex = routeCursor;
                for (int i = 0; i < stops.Count; i++)
                    if (route.Stops[i] != null)
                        route.Stops[i].LastFiredCycleIndex = stops[i];
                return true;
            }
            // The builds asked for here must not decide which launches the running clock keeps.
            MissionRelaunchSchedule list = unit.RelaunchSchedule;
            if (list != null && list.IsStationLocked)
                StationLaunchCommitment.Publish(
                    RouteBackingMission.MissionIdFor(route), list.MinSpacingSeconds, list.ResolvedStationLaunches);
            return false;
        }

        private static void RestartLoop(Route route, double anchorUT, double currentUT)
        {
            RouteOrchestrator.RestartLoopObservation(route, anchorUT);
            GhostPlaybackLogic.LoopUnit? unit = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
            if (unit.HasValue)
                RouteOrchestrator.StampCursorClock(route, unit.Value);
        }

        private static long OldestCursor(Route route)
        {
            if (route.Stops == null || route.Stops.Count <= 1)
                return route.LastObservedLoopCycleIndex;
            long oldest = long.MaxValue;
            for (int i = 0; i < route.Stops.Count; i++)
                if (route.Stops[i] != null)
                    oldest = Math.Min(oldest, route.Stops[i].LastFiredCycleIndex);
            return oldest;
        }
    }
}
