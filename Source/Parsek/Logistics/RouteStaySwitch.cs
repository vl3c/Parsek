using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>What <see cref="RouteStaySwitch"/> remembers about one route (never saved).</summary>
    internal sealed class RouteStaySwitchState
    {
        /// <summary>A paused route was looked at since the load, the create or the trim.</summary>
        public bool IdleChecked;

        /// <summary>The launch of the run that was already flying when the switch first saw the
        /// route: that run ends on the old timing. NaN when no switch is waiting.</summary>
        public double WaitLaunchUT = double.NaN;

        /// <summary>The launch of the ship in the air that a new interval would have moved
        /// (<see cref="RouteIntervalSwitch"/>); the next run is asked again. NaN when none is waiting.</summary>
        public double IntervalWaitLaunchUT = double.NaN;

        /// <summary>The loop unit and plan the last dry build answered for, and its answer.</summary>
        public string ProbeKey;
        public bool ProbeTakesCuts;
    }

    /// <summary>
    /// Moves a supply route to the run its loop can really play
    /// (docs/dev/plans/plan-route-instant-docks.md, rulings O1 and O8): the recorded run less the
    /// docked time beyond the pause at each stop, or back to the recorded run when the loop no
    /// longer takes the cuts. The run length and the interval (same multiple) are written only
    /// after a dry build of the loop unit took the cuts, or the relaunch schedule the route runs on
    /// can take them, so the clock, the ghosts and every number the player reads change together.
    ///
    /// <para>A route with no run on the way switches at once. A running one is looked at when
    /// the tick has flown every owed window, and switches in a later run than the one it was
    /// first seen in, before that run reaches its first dock and its first cut: the loop restarts
    /// at that run's own launch, so the ghost does not jump, no delivery is owed for the time
    /// before it and none is lost. A route timed to a launch window (a relaunch schedule, or docked
    /// time left out before the flight, which starts the run later) has no launch to restart at in
    /// the middle of a run: it switches before its first run or parked between two.</para>
    /// </summary>
    internal static class RouteStaySwitch
    {
        private const string Tag = "Route";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // Two launches this close are the same launch: a launch is recomputed as
        // anchor + n * cadence at every tick.
        private const double SameLaunchSeconds = 1e-3;

        // Two run lengths this close are the same run (an UT difference, not a player's choice).
        private const double SameRunSeconds = 1e-6;

        /// <summary>The end of a route tick: every loop route that may switch now does.</summary>
        internal static void AfterTick(IReadOnlyList<Route> routes, double currentUT)
        {
            for (int i = 0; i < routes.Count; i++)
            {
                Route route = routes[i];
                if (route == null || !route.IsLoopRoute)
                    continue;
                RouteIntervalSwitch.AfterTick(route, currentUT);
                try
                {
                    if (route.Status == RouteStatus.Paused)
                    {
                        if (route.StaySwitch == null || !route.StaySwitch.IdleChecked)
                            SwitchIdle(route, currentUT, "paused");
                    }
                    else if (RouteStatusPolicy.GhostDriving(route.Status))
                    {
                        SwitchRunning(route, currentUT);
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.WarnRateLimited(Tag, "stay-switch-failed-" + route.Id,
                        $"Route run length: route {RouteIds.Short(route.Id)} switch failed: " +
                        $"{ex.GetType().Name}: {ex.Message}", 60.0);
                }
            }
        }

        /// <summary>
        /// Switches a route with no run on the way (just created, trimmed or restarted, or
        /// paused). Its cursors are untouched: a restart just reset them, and a paused route
        /// restarts at its next Activate or Send. Returns true when the run length changed.
        /// </summary>
        internal static bool SwitchIdle(Route route, double currentUT, string site)
        {
            if (route == null || !route.IsLoopRoute || RouteOrchestrator.IsRunUnderWay(route))
                return false;
            RouteStaySwitchState state = StateOf(route);
            if (!TryResolveRunLength(route, currentUT, out double runLength))
                return false;
            state.IdleChecked = true;
            state.WaitLaunchUT = double.NaN;
            if (SameRun(route.RunLengthSeconds, runLength))
                return false;
            Write(route, runLength, currentUT, site);
            return true;
        }

        private static void SwitchRunning(Route route, double currentUT)
        {
            // Most routes leave nothing out: the plan the tick's own look at the unit made says so, and
            // asking for the unit again costs a whole signature per tick.
            if (route.StayCutPlan != null && route.StayCutPlan.Cuts.Count == 0 && !route.HasCutRun)
            {
                StateOf(route).WaitLaunchUT = double.NaN;
                return;
            }
            GhostPlaybackLogic.LoopUnit? unitOpt = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
            if (!unitOpt.HasValue || !TryResolveRunLength(route, unitOpt.Value, currentUT, out double runLength))
                return;
            RouteStaySwitchState state = StateOf(route);
            if (SameRun(route.RunLengthSeconds, runLength))
            {
                state.WaitLaunchUT = double.NaN;
                return;
            }
            GhostPlaybackLogic.LoopUnit unit = unitOpt.Value;
            // Only a flat clock has launches this can restart at in the middle of a run, and only
            // while the launch itself stays where it is.
            bool flat = !unit.Launches.IsListed && !unit.ReaimPlan.HasValue;
            // A flat unit that refused the cuts flies the recorded run already, with no pause to park in.
            bool launchMoves = flat && route.StayCutPlan.LeadCuts > 0
                && (!route.HasCutRun || GhostPlaybackLogic.CarriesStaticCuts(unit));
            bool betweenRunsOnly = !flat || launchMoves;
            bool started = RouteLoopClock.TryGetRouteLoopState(
                unit, currentUT, out double loopUT, out long cycle, out bool inTail);
            double launchUT = started ? LaunchUT(unit, flat, cycle) : double.NaN;
            // Time went back past the remembered launch: the run flying now is another one.
            if (started && flat && !(launchUT >= state.WaitLaunchUT - SameLaunchSeconds))
                state.WaitLaunchUT = launchUT;

            string wait = null;
            double anchorUT = currentUT;
            if (route.CursorSeedPending || unit.EarlierRun != null || RouteOrchestrator.IsRunUnderWay(route)
                || RouteOrchestrator.NextOwedWindow(route, unit, currentUT, out _))
                wait = "run-under-way";
            else if (!started)
                anchorUT = Math.Max(route.LoopAnchorUT, unit.PhaseAnchorUT);
            else if (betweenRunsOnly && !inTail)
                wait = "mid-run";
            else if (!unit.ReaimPlan.HasValue && inTail)
                // Parked between runs: the next launch keeps its distance from the last one.
                anchorUT = Math.Max(currentUT, launchUT + Interval(route, runLength));
            else if (flat && Math.Abs(launchUT - state.WaitLaunchUT) <= SameLaunchSeconds)
                wait = "run-on-old-timing";
            else if (flat && loopUT >= FirstEventUT(route, unit))
                wait = "past-first-dock";
            else if (flat)
                anchorUT = launchUT;
            if (wait != null)
            {
                ParsekLog.VerboseRateLimited(Tag, "stay-switch-wait-" + route.Id,
                    $"Route run length: route {RouteIds.Short(route.Id)} waits ({wait}) to move from " +
                    $"{Format(route, route.RunLengthSeconds)} to {Format(route, runLength)} " +
                    $"launchUT={launchUT.ToString("R", IC)} at ut={currentUT.ToString("R", IC)}", 30.0);
                return;
            }

            state.WaitLaunchUT = double.NaN;
            Write(route, runLength, currentUT, "running");
            RouteOrchestrator.RestartLoopObservation(route, anchorUT, shipsFlyOn: anchorUT < currentUT);
            // The restarted cursors count the new unit's clock from here.
            GhostPlaybackLogic.LoopUnit? restarted = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
            if (restarted.HasValue)
                RouteOrchestrator.StampCursorClock(route, restarted.Value);
            ParsekLog.Info(Tag,
                $"Route run length: route {RouteIds.Short(route.Id)} loop restarted at " +
                $"loopAnchorUT={anchorUT.ToString("R", IC)} at ut={currentUT.ToString("R", IC)} - nothing owed before it");
        }

        // The launch of the run the clock is in, or parked after; NaN on a re-aimed clock.
        private static double LaunchUT(GhostPlaybackLogic.LoopUnit unit, bool flat, long cycle)
        {
            return flat || unit.Launches.IsListed ? unit.Launches.LaunchUT(cycle) : double.NaN;
        }

        // The first recorded instant of a run after which a restart at its launch would deliver a
        // dock again or move the ghost: the first stop's dock or the first stretch left out.
        private static double FirstEventUT(Route route, GhostPlaybackLogic.LoopUnit unit)
        {
            double first = RouteLoopClock.IsDockUTInSpan(unit, route.RecordedDockUT)
                ? route.RecordedDockUT
                : unit.SpanEndUT;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
            {
                if (route.Stops[i] != null && RouteLoopClock.IsDockUTInSpan(unit, route.Stops[i].RecordedDockUT))
                    first = Math.Min(first, route.Stops[i].RecordedDockUT);
            }
            RouteStayCutPlan plan = route.StayCutPlan;
            return plan != null && plan.Cuts.Count > 0 ? Math.Min(first, plan.Cuts[0].StartUT) : first;
        }

        /// <summary>
        /// The run length the route's loop can play now: the recorded run less its planned cuts
        /// when the loop unit takes them, else NaN (the recorded run). False when nothing is
        /// known yet: no source tree, no body, or no unit.
        /// </summary>
        internal static bool TryResolveRunLength(Route route, double currentUT, out double runLength)
        {
            runLength = double.NaN;
            GhostPlaybackLogic.LoopUnit? current = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
            return current.HasValue && TryResolveRunLength(route, current.Value, currentUT, out runLength);
        }

        private static bool TryResolveRunLength(
            Route route, in GhostPlaybackLogic.LoopUnit current, double currentUT, out double runLength)
        {
            runLength = double.NaN;
            RouteStayCutPlan plan = route.StayCutPlan;
            if (plan == null)
                return false;
            double cutRun = route.TransitDuration - plan.CutSeconds;
            if (plan.Cuts.Count == 0 || !(cutRun > 0.0))
                return true;
            if (route.HasCutRun)
            {
                if (GhostPlaybackLogic.LeavesOutDockedTime(current))
                    runLength = cutRun;
                return true;
            }
            RouteStaySwitchState state = StateOf(route);
            string key = (route.LoopUnitBuilderSignature ?? "") + "|" + route.StayCutPlanSignature;
            // A scheduled unit is asked, never built dry: a dry build would announce its launches at
            // the cut spacing under this route's name, and the live build would then find none of
            // the launches it has flown or announced.
            if (current.Launches.IsListed)
            {
                if (ScheduleTakesCuts(route, plan, current, state, key))
                    runLength = cutRun;
                return true;
            }
            if (!string.Equals(state.ProbeKey, key, StringComparison.Ordinal))
            {
                if (!TryProbe(route, cutRun, currentUT, out bool takes))
                    return false;
                state.ProbeKey = key;
                state.ProbeTakesCuts = takes;
                ParsekLog.Info(Tag,
                    $"Route run length: route {RouteIds.Short(route.Id)} dry loop build " +
                    $"{(takes ? "takes" : "refuses")} the docked stay cuts (recorded run " +
                    $"{route.TransitDuration.ToString("0.###", IC)}s, cut run {cutRun.ToString("0.###", IC)}s)");
            }
            if (state.ProbeTakesCuts)
                runLength = cutRun;
            return true;
        }

        // The loop builder's own rule for the schedule the route runs on, read off the unit that
        // still plays the recorded run.
        private static bool ScheduleTakesCuts(Route route, RouteStayCutPlan plan,
            GhostPlaybackLogic.LoopUnit unit, RouteStaySwitchState state, string key)
        {
            string refusal = unit.Launches.RefuseStayCuts(route.StayLoopCuts, plan.LeadCuts);
            if (!string.Equals(state.ProbeKey, key, StringComparison.Ordinal))
            {
                state.ProbeKey = key;
                state.ProbeTakesCuts = refusal == null;
                ParsekLog.Info(Tag,
                    $"Route run length: route {RouteIds.Short(route.Id)} launch schedule " +
                    $"{(refusal == null ? "takes" : "refuses (" + refusal + ")")} the docked stay cuts " +
                    $"(leadCuts={plan.LeadCuts.ToString(IC)} startsLater={plan.LeadSeconds.ToString("0.###", IC)}s " +
                    $"recorded run {route.TransitDuration.ToString("0.###", IC)}s)");
            }
            return refusal == null;
        }

        // Builds the loop unit as the route would run it with the cuts, then puts the route and
        // its cached unit back. The live inputs are the ones every tick builds with, so the
        // answer is the live unit's own. False when no unit was built.
        private static bool TryProbe(Route route, double cutRun, double currentUT, out bool takes)
        {
            takes = false;
            double interval = route.DispatchInterval;
            GhostPlaybackLogic.LoopUnit? cachedUnit = route.CachedLoopUnit;
            string builderSignature = route.LoopUnitBuilderSignature;
            string topologySignature = route.LoopUnitTopologySignature;
            int readingsEpoch = route.LoopUnitStationReadingsEpoch;
            string inputsInPlace = route.LoopUnitInputsInPlace;
            try
            {
                route.RunLengthSeconds = cutRun;
                route.DispatchInterval = Interval(route, cutRun);
                GhostPlaybackLogic.LoopUnit? unit = RouteOrchestrator.ResolveLoopUnit(route, currentUT);
                if (!unit.HasValue)
                    return false;
                takes = GhostPlaybackLogic.CarriesStaticCuts(unit.Value);
                return true;
            }
            finally
            {
                route.RunLengthSeconds = double.NaN;
                route.DispatchInterval = interval;
                route.CachedLoopUnit = cachedUnit;
                route.LoopUnitBuilderSignature = builderSignature;
                route.LoopUnitTopologySignature = topologySignature;
                route.LoopUnitStationReadingsEpoch = readingsEpoch;
                route.LoopUnitInputsInPlace = inputsInPlace;
            }
        }

        private static void Write(Route route, double runLength, double currentUT, string site)
        {
            double fromInterval = route.DispatchInterval;
            string from = Format(route, route.RunLengthSeconds);
            route.RunLengthSeconds = runLength;
            route.DispatchInterval = Interval(route, runLength);
            ParsekLog.Info(Tag,
                $"Route run length: route {RouteIds.Short(route.Id)} {from} -> {Format(route, runLength)} " +
                $"interval {fromInterval.ToString("R", IC)}->{route.DispatchInterval.ToString("R", IC)} " +
                $"cadence={route.CadenceMultiplier.ToString(IC)} site={site} at ut={currentUT.ToString("R", IC)}");
        }

        private static double Interval(Route route, double runLength)
        {
            return RouteCadence.DeriveDispatchInterval(
                route.CadenceMultiplier, double.IsNaN(runLength) ? route.TransitDuration : runLength);
        }

        private static string Format(Route route, double runLength)
        {
            return double.IsNaN(runLength)
                ? "recorded=" + route.TransitDuration.ToString("R", IC)
                : "cut=" + runLength.ToString("R", IC);
        }

        private static bool SameRun(double a, double b)
        {
            return double.IsNaN(a) || double.IsNaN(b)
                ? double.IsNaN(a) && double.IsNaN(b)
                : Math.Abs(a - b) <= SameRunSeconds;
        }

        private static RouteStaySwitchState StateOf(Route route)
        {
            return route.StaySwitch ?? (route.StaySwitch = new RouteStaySwitchState());
        }
    }
}
