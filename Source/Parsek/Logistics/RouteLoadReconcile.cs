using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>What <see cref="RouteLoadReconcile.ReconcileAtInSessionLoad(LoadKind, double, double, IReadOnlyList{Route})"/> did.</summary>
    internal enum RouteLoadReconcileOutcome
    {
        /// <summary>Route rows after the cutoff retired, the route store reconciled at it.</summary>
        Reconciled,
        /// <summary>Not this hook's load: the cold path reads routes from the save,
        /// <c>HandleRewindOnLoad</c> reconciles a plain rewind, the Re-Fly bundle a Re-Fly start.</summary>
        SkippedOwnedElsewhere,
        /// <summary>No finite positive cutoff UT to key the reconcile to.</summary>
        SkippedNoUsableCutoff,
        /// <summary>An in-session load with no route state after the loaded save: a forward or
        /// same-instant scene change.</summary>
        SkippedNothingAfterCutoff,
    }

    /// <summary>
    /// What a loaded save written inside a go-back rewind's lead-time window says about the
    /// rows and routes in (its own clock, the floor it carries] (todo
    /// ROUTE-WINDOW-SAVE-LOAD-KEEPS-WINDOW-ACTIONS): the save's own clock, the floor, and the
    /// save's own route event log and committed route copy. Built by
    /// <see cref="RouteLoadReconcile.TryBuildSaveWindow"/>; null for every other load.
    /// </summary>
    internal sealed class RouteSaveWindow
    {
        internal double SaveUT;
        internal double FloorUT;
        internal IReadOnlyList<RouteEvent> SavedEvents;
        internal IReadOnlyList<Route> SavedRoutes;
    }

    /// <summary>
    /// The in-session load route reconcile (owner ruling 2026-10-07, todo
    /// ROUTE-STATE-NOT-RECONCILED-ON-F9-REVERT-DISCARD). <see cref="RouteStore"/> and the
    /// <see cref="RouteEventLog"/> are loaded from the save on a cold load only, so a load that
    /// goes back in time keeps the abandoned future's route events and loop cursors: the
    /// re-flown crossings are swallowed by the cursor and the UT-blind dispatch dedup while
    /// their events survive. An F9 quickload, a stock revert and the Esc-menu Discard Re-fly
    /// load therefore run the SAME reconcile the go-back rewind exit runs
    /// (<see cref="RouteEventLog.RetireFutureRouteActionsAtRewind"/> +
    /// <see cref="RouteRewindClassifier.ReconcileStoreAtRewind"/>) keyed to the loaded save's UT.
    /// Every other in-session load runs it only when route state lies after the loaded save
    /// (an F9 at the Space Center or Tracking Station), so a forward scene change is untouched.
    ///
    /// <para>The shared reconcile's cursor reset (-1) makes the next tick fire the crossing whose
    /// dock instant most recently passed, under a fresh cycle id the dispatch dedup cannot match;
    /// that crossing was dispatched before the cutoff and its cargo is in the loaded world, so it
    /// would be delivered twice. So each kept route then takes its loop position back
    /// from the loaded save's own route copy (loop anchor, route and per-stop cursors, window
    /// anchor, partner alternation cursor, cycle counters; <see cref="RestoreLoopPositionFromSave"/>),
    /// and with it whether the route ran and which vessels it served
    /// (<see cref="RestorePlayerStateFromSave"/>, <see cref="RestoreEndpointIdentitiesFromSave"/>). An in-session
    /// load reads that copy from its OnLoad node, Discard Re-fly from the copy its handler took
    /// (<see cref="ResolveSavedRouteNode"/>); the two rewind exits run the same restore
    /// through <see cref="RestoreLoopPositionAtRewindExit"/>.</para>
    ///
    /// <para>OnLoad-safe: removes route events and mutates Route instances only, never
    /// <c>RouteEventLog.Add</c>, so it runs inside <c>ParsekScenario.OnLoad</c>, as the
    /// go-back exit does.</para>
    /// </summary>
    internal static partial class RouteLoadReconcile
    {
        internal const string LogTag = "LoadPolicy";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>A finite positive UT (a UT-0 save has no route history to reconcile).</summary>
        internal static bool IsUsableCutoffUT(double ut)
        {
            return !double.IsNaN(ut) && !double.IsInfinity(ut) && ut > 0.0;
        }

        /// <summary>
        /// The UT a loaded route copy describes, and so the UT its load retires route rows after:
        /// <paramref name="ut"/> (the load's own cutoff or its save's clock), raised to the route
        /// state floor the save carries (<see cref="RouteStore.StateFloorUT"/>,
        /// <paramref name="floorUT"/>) when that lies ahead of it. A save written in the
        /// lead-time window after a go-back rewind holds the loop positions as of the rewind
        /// save's own UT, so the rows up to that UT are part of what it restores, not a future to
        /// retire. An unusable <paramref name="ut"/> stays as it is.
        /// </summary>
        internal static double ApplyRouteStateFloor(double ut, double floorUT)
        {
            if (!IsUsableCutoffUT(ut) || !IsUsableCutoffUT(floorUT))
                return ut;
            return floorUT > ut ? floorUT : ut;
        }

        /// <summary>
        /// The route state floor to keep in memory after a load whose save's clock is
        /// <paramref name="loadedClockUT"/> and which carried <paramref name="loadedFloorUT"/>:
        /// the carried floor while the clock is still behind it, NaN otherwise (no floor, or the
        /// clock has passed it). A save without one is a load back past any window, so it clears
        /// the floor in memory.
        /// </summary>
        internal static double ResolveFloorAfterLoad(double loadedClockUT, double loadedFloorUT)
        {
            if (!IsUsableCutoffUT(loadedClockUT) || !IsUsableCutoffUT(loadedFloorUT))
                return double.NaN;
            return loadedFloorUT > loadedClockUT ? loadedFloorUT : double.NaN;
        }

        /// <summary>
        /// Sets <see cref="RouteStore.StateFloorUT"/> after a load and logs a change.
        /// </summary>
        internal static void InstallFloorAfterLoad(double loadedClockUT, double loadedFloorUT, string logTag, string site)
        {
            double before = RouteStore.StateFloorUT;
            double after = ResolveFloorAfterLoad(loadedClockUT, loadedFloorUT);
            RouteStore.StateFloorUT = after;
            bool beforeSet = !double.IsNaN(before);
            bool afterSet = !double.IsNaN(after);
            if (beforeSet || afterSet)
            {
                ParsekLog.Info(logTag,
                    site + ": route state floor " +
                    (beforeSet ? before.ToString("R", IC) : "none") + " -> " +
                    (afterSet ? after.ToString("R", IC) : "none") +
                    " (loaded clock " + loadedClockUT.ToString("R", IC) +
                    ", carried " + (double.IsNaN(loadedFloorUT) ? "none" : loadedFloorUT.ToString("R", IC)) + ")");
            }
        }

        /// <summary>
        /// The UT the loaded world sits at: the loaded save's own clock
        /// (<c>flightState.universalTime</c>, <paramref name="loadedSaveUT"/>). That holds for both
        /// stock reverts too: a revert to launch loads the game captured at the flight's start, and
        /// a revert to the editor writes the pre-launch game to persistent.sfs, which the editor's
        /// start loads. The revert prune's launch boundary
        /// (<paramref name="revertPruneCutoffUT"/>, <c>ParsekScenario.ResolveRevertPruneCutoff</c>)
        /// stands in only for a revert whose save clock is unreadable: it can fall back to an
        /// older launch, whose UT would retire rows the loaded world holds and leave the save's
        /// route copy unread. NaN when neither is usable.
        /// </summary>
        internal static double ResolveCutoffUT(LoadKind kind, double loadedSaveUT, double revertPruneCutoffUT)
        {
            if (IsUsableCutoffUT(loadedSaveUT))
                return loadedSaveUT;
            return kind == LoadKind.StockRevert && IsUsableCutoffUT(revertPruneCutoffUT)
                ? revertPruneCutoffUT
                : double.NaN;
        }

        /// <summary>
        /// The node an in-session load's reconcile reads the save's routes from: the load's own
        /// (<paramref name="loadedNode"/>), except on Discard Re-fly. The file that load reads
        /// carries the rewind point's world around the abandoned session's Parsek node
        /// (<see cref="RevertInterceptor.SpliceLiveParsekScenarioNode"/>), so its routes are the
        /// session's; <paramref name="discardReFlyRouteState"/> is the copy the discard took of the
        /// routes that belong to the world it lands in. Null (no copy) restores nothing from a
        /// save: the kept rows and the cursor reset decide. Pure.
        /// </summary>
        internal static ConfigNode ResolveSavedRouteNode(
            LoadKind kind, ConfigNode loadedNode, ConfigNode discardReFlyRouteState)
        {
            return kind == LoadKind.DiscardReFly ? discardReFlyRouteState : loadedNode;
        }

        /// <summary>
        /// Whether this load runs the reconcile. The kinds the classifier already knows went back
        /// in time (QuickloadFlight, StockRevert, DiscardReFly) always run: a cursor that advanced
        /// after the save leaves no UT stamp to find, and the revert prune has already removed the
        /// rows. InSessionOther runs only on evidence (<paramref name="routeStateAfterCutoff"/>).
        /// Cold, PlainRewind and ReFlyStart are owned by the cold load, <c>HandleRewindOnLoad</c>
        /// and the Re-Fly bundle.
        /// </summary>
        internal static RouteLoadReconcileOutcome Decide(LoadKind kind, double cutoffUT, bool routeStateAfterCutoff)
        {
            switch (kind)
            {
                case LoadKind.Cold:
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                    return RouteLoadReconcileOutcome.SkippedOwnedElsewhere;
                case LoadKind.QuickloadFlight:
                case LoadKind.StockRevert:
                case LoadKind.DiscardReFly:
                    return IsUsableCutoffUT(cutoffUT)
                        ? RouteLoadReconcileOutcome.Reconciled
                        : RouteLoadReconcileOutcome.SkippedNoUsableCutoff;
                case LoadKind.InSessionOther:
                    if (!IsUsableCutoffUT(cutoffUT))
                        return RouteLoadReconcileOutcome.SkippedNoUsableCutoff;
                    return routeStateAfterCutoff
                        ? RouteLoadReconcileOutcome.Reconciled
                        : RouteLoadReconcileOutcome.SkippedNothingAfterCutoff;
            }
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown LoadKind");
        }

        /// <summary>
        /// True when anything that HAPPENED on a route lies strictly after
        /// <paramref name="cutoffUT"/>: a route event
        /// (<paramref name="logHasFutureEvents"/>), a route created after it, or a route's
        /// cycle start, hold or partial delivery stamped after it. Scheduled
        /// UTs (next dispatch, next eligibility check, pending delivery) are the future by design
        /// and do not count. <paramref name="evidence"/> names the first hit, or "none".
        /// </summary>
        internal static bool HasRouteStateAfterUT(
            double cutoffUT, IReadOnlyList<Route> committedRoutes, bool logHasFutureEvents, out string evidence)
        {
            if (logHasFutureEvents)
            {
                evidence = "route-events";
                return true;
            }
            if (committedRoutes != null)
            {
                for (int i = 0; i < committedRoutes.Count; i++)
                {
                    Route r = committedRoutes[i];
                    if (r == null)
                        continue;
                    string field = null;
                    if (r.CreatedUT > cutoffUT)
                        field = "created";
                    else if (r.CurrentCycleStartUT.HasValue && r.CurrentCycleStartUT.Value > cutoffUT)
                        field = "cycle-start";
                    else if (r.LastHoldUT > cutoffUT)
                        field = "hold";
                    else if (r.LastPartialDeliveryUT > cutoffUT)
                        field = "partial-delivery";
                    if (field != null)
                    {
                        evidence = "route-" + field + ":" + RouteIds.Short(r.Id);
                        return true;
                    }
                }
            }
            evidence = "none";
            return false;
        }

        /// <summary>
        /// The window context of a load whose save clock is <paramref name="saveUT"/> (the load's
        /// cutoff before the floor raise) and which carries <paramref name="floorUT"/>, or null
        /// when the save was not written inside a go-back's window
        /// (<see cref="RouteEventRetire.IsInSaveWindow"/>). Pure over its inputs.
        /// </summary>
        internal static RouteSaveWindow TryBuildSaveWindow(
            double saveUT, double floorUT,
            IReadOnlyList<RouteEvent> savedEvents, IReadOnlyList<Route> savedRoutes)
        {
            if (!RouteEventRetire.IsInSaveWindow(saveUT, floorUT))
                return null;
            return new RouteSaveWindow
            {
                SaveUT = saveUT,
                FloorUT = floorUT,
                SavedEvents = savedEvents ?? (IReadOnlyList<RouteEvent>)Array.Empty<RouteEvent>(),
                SavedRoutes = savedRoutes ?? (IReadOnlyList<Route>)Array.Empty<Route>(),
            };
        }

        /// <summary>
        /// The committed routes a load of a save written inside a go-back's window sends dormant
        /// although the floor-raised cutoff keeps them: created after the save
        /// (<see cref="Route.CreatedUT"/> known and strictly after <paramref name="saveUT"/>) and
        /// missing from the save's own committed route copy. Such a route is part of a future
        /// the load abandons; kept committed with a reset cursor, its window crossing would run
        /// a second time. It comes back Paused when the clock reaches its creation again, as a
        /// route created after any other load's save does. A route the copy holds (the go-back's
        /// own routes, created before the floor) stays. Pure; returns the ids.
        /// </summary>
        internal static HashSet<string> SelectRoutesCreatedAfterTheSave(
            IReadOnlyList<Route> committedRoutes, IReadOnlyList<Route> savedRoutes, double saveUT)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (committedRoutes == null || !IsUsableCutoffUT(saveUT))
                return ids;
            var saved = new HashSet<string>(StringComparer.Ordinal);
            if (savedRoutes != null)
            {
                for (int i = 0; i < savedRoutes.Count; i++)
                {
                    if (savedRoutes[i] != null && !string.IsNullOrEmpty(savedRoutes[i].Id))
                        saved.Add(savedRoutes[i].Id);
                }
            }
            for (int i = 0; i < committedRoutes.Count; i++)
            {
                Route r = committedRoutes[i];
                if (r == null || string.IsNullOrEmpty(r.Id) || saved.Contains(r.Id))
                    continue;
                if (r.CreatedUT >= 0.0 && r.CreatedUT > saveUT)
                    ids.Add(r.Id);
            }
            return ids;
        }

        /// <summary>
        /// The window half of the in-session evidence: true when a load of a save written inside
        /// a go-back's window finds route state the save does not hold in (its clock, the floor]
        /// (an event it does not hold, <paramref name="unheldWindowRows"/>, or a route created
        /// after it, <paramref name="routesCreatedAfterTheSave"/>), which the floor-raised
        /// <see cref="HasRouteStateAfterUT"/> cannot see. <paramref name="evidence"/> names the
        /// first hit, or "none".
        /// </summary>
        internal static bool HasWindowStateAfterSave(
            int unheldWindowRows, ICollection<string> routesCreatedAfterTheSave, out string evidence)
        {
            if (unheldWindowRows > 0)
            {
                evidence = "window-route-events:" + unheldWindowRows.ToString(IC);
                return true;
            }
            if (routesCreatedAfterTheSave != null && routesCreatedAfterTheSave.Count > 0)
            {
                var ids = new List<string>(routesCreatedAfterTheSave);
                ids.Sort(StringComparer.Ordinal);
                evidence = "window-route-created:" + RouteIds.Short(ids[0]);
                return true;
            }
            evidence = "none";
            return false;
        }

        /// <summary>
        /// True when the loop index space of <paramref name="live"/> is the one
        /// <paramref name="saved"/>'s cursors were counted in: same backing mission, cadence,
        /// dispatch interval, transit span, run length, recorded dock UT, loop start (kind,
        /// start window, origin undock UT), loop end window and per-stop dock UTs. A cadence change rebases the
        /// cursors (<c>RouteCadence</c>) and a trim moves the span start, so a saved index taken
        /// before either would stall or jump the live clock. The window basis is no part of it: the marker
        /// (<see cref="Route.ReaimWindowBasisEngaged"/>) says which space the cursors count in, so it goes
        /// back to the save's with them and the next tick re-baselines, as after a cold load.
        /// </summary>
        internal static bool ClockDefinitionMatches(Route live, Route saved)
            => ClockDefinitionMatches(live, saved, sameInterval: true);

        // A launch chain counts its own launches, which the interval only spaces: a change of the interval
        // alone leaves its cursors good, as it does when the player makes it (RouteCadence.ApplyMultiplier).
        private static bool OnlyTheIntervalChanged(Route live, Route saved)
            => saved != null && saved.CountsLaunchChain && !ClockDefinitionMatches(live, saved)
                && ClockDefinitionMatches(live, saved, sameInterval: false);

        private static bool ClockDefinitionMatches(Route live, Route saved, bool sameInterval)
        {
            if (live == null || saved == null)
                return false;
            if (!string.Equals(live.BackingMissionTreeId, saved.BackingMissionTreeId, StringComparison.Ordinal))
                return false;
            if ((sameInterval && (live.CadenceMultiplier != saved.CadenceMultiplier
                    || live.DispatchInterval != saved.DispatchInterval))
                || live.TransitDuration != saved.TransitDuration
                || !live.RunLengthSeconds.Equals(saved.RunLengthSeconds)
                || live.RecordedDockUT != saved.RecordedDockUT
                || live.RecordedOriginUndockUT != saved.RecordedOriginUndockUT
                || live.SpanStartFloorUT != saved.SpanStartFloorUT
                || live.StartKind != saved.StartKind
                || !string.Equals(live.StartWindowId, saved.StartWindowId, StringComparison.Ordinal)
                || !string.Equals(live.EndWindowId, saved.EndWindowId, StringComparison.Ordinal))
            {
                return false;
            }
            return StopsMatch(live, saved);
        }

        /// <summary>
        /// Gives a kept route back the run length the save's cursors were counted on, with its
        /// interval, when that is all that differs: a route that moved to the shorter run after
        /// the save (<see cref="RouteStaySwitch"/>, no player edit) goes back to the run it was
        /// flying there and moves again by the same rules. A route edited after the save keeps
        /// its own. Either way the switch forgets which run it was waiting for: time moved.
        /// </summary>
        private static void RestoreRunLengthFromSave(Route kept, Route saved, string logTag)
        {
            kept.StaySwitch = null;
            if (kept.RunLengthSeconds.Equals(saved.RunLengthSeconds)
                && kept.DispatchInterval.Equals(saved.DispatchInterval))
                return;
            double runLength = kept.RunLengthSeconds;
            double interval = kept.DispatchInterval;
            kept.RunLengthSeconds = saved.RunLengthSeconds;
            kept.DispatchInterval = saved.DispatchInterval;
            bool restored = ClockDefinitionMatches(kept, saved);
            if (!restored)
            {
                kept.RunLengthSeconds = runLength;
                kept.DispatchInterval = interval;
            }
            ParsekLog.Info(logTag,
                $"Route reconcile: route {RouteIds.Short(kept.Id)} run length {runLength.ToString("R", IC)} " +
                $"interval={interval.ToString("R", IC)}, the save has {saved.RunLengthSeconds.ToString("R", IC)} " +
                $"interval={saved.DispatchInterval.ToString("R", IC)}: " +
                (restored ? "back to the save's" : "kept, the route was edited after the save"));
        }

        // "Every Nth window" pressed after a save whose cursors count the clock from before today's launch
        // timing: the run under way in that save is still finished on that clock, whose interval N does not
        // move (RouteCadence.ApplyMultiplier), so the save's cursors hold. True when only N differs. The
        // route ran today's windows or a launch chain since, or was still finishing that run (the interval).
        private static bool TakesTheSavesEarlierClock(Route kept, Route saved)
        {
            if (!kept.IsLoopRoute || saved.HasBackingClock || kept.CadenceMultiplier == saved.CadenceMultiplier
                || !(kept.ReaimWindowBasisEngaged || kept.CountsLaunchChain || kept.ForgotLaunchChain
                    || kept.DispatchInterval.Equals(saved.DispatchInterval)))
                return false;
            int multiplier = kept.CadenceMultiplier;
            double interval = kept.DispatchInterval;
            kept.CadenceMultiplier = saved.CadenceMultiplier;
            kept.DispatchInterval = saved.DispatchInterval;
            bool matches = ClockDefinitionMatches(kept, saved);
            kept.CadenceMultiplier = multiplier;
            if (!matches)
                kept.DispatchInterval = interval;
            return matches;
        }

        // N changed after the save, nothing else: the save's cursors count launches spaced by its interval,
        // which goes back with them beside the player's N. The next tick moves the route to the new interval
        // around the run under way there (RouteIntervalSwitch), so no dock paid before the save is paid again.
        // A route that stood still in the save has no run to keep: it starts over on its own N.
        private static bool TakesTheSavesInterval(Route kept, Route saved)
        {
            if (!kept.IsLoopRoute || kept.CadenceMultiplier == saved.CadenceMultiplier
                || (saved.Status == RouteStatus.Paused && !RouteOrchestrator.IsRunUnderWay(saved)))
                return false;
            double interval = kept.DispatchInterval, runLength = kept.RunLengthSeconds;
            kept.DispatchInterval = saved.DispatchInterval;
            kept.RunLengthSeconds = saved.RunLengthSeconds;
            if (ClockDefinitionMatches(kept, saved, sameInterval: false)
                && RouteIntervalSwitch.IsWholeRuns(kept.DispatchInterval, kept.RunSeconds))
            {
                ParsekLog.Info(LogTag,
                    $"Route reconcile: route {RouteIds.Short(kept.Id)} takes the save's interval " +
                    $"{interval.ToString("R", IC)}->{kept.DispatchInterval.ToString("R", IC)} until its next tick, " +
                    $"cadence {kept.CadenceMultiplier.ToString(IC)}x kept (the save has {saved.CadenceMultiplier.ToString(IC)}x)");
                return true;
            }
            kept.DispatchInterval = interval;
            kept.RunLengthSeconds = runLength;
            return false;
        }

        /// <summary>Same number of stops, each with the same recorded dock UT.</summary>
        private static bool StopsMatch(Route live, Route saved)
        {
            int liveStops = live.Stops?.Count ?? 0;
            int savedStops = saved.Stops?.Count ?? 0;
            if (liveStops != savedStops)
                return false;
            for (int i = 0; i < liveStops; i++)
            {
                RouteStop ls = live.Stops[i];
                RouteStop ss = saved.Stops[i];
                if (ls == null || ss == null)
                {
                    if (ls != ss)
                        return false;
                    continue;
                }
                if (ls.RecordedDockUT != ss.RecordedDockUT)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Routes just read from a save: today's launch timing counts from the loaded clock, so a run under way
        /// there is finished on the clock it was started with
        /// (<see cref="Route.TrueWindowsFromUT"/>). An unreadable clock leaves the routes on today's timing.
        /// </summary>
        internal static void CountTodaysTimingFrom(IReadOnlyList<Route> routes, double loadedSaveUT)
        {
            int count = 0;
            if (IsUsableCutoffUT(loadedSaveUT))
                for (int i = 0; i < routes.Count; i++)
                    if (routes[i] != null && routes[i].IsLoopRoute)
                    {
                        routes[i].TrueWindowsFromUT = loadedSaveUT;
                        routes[i].LoopRules107FromUT = RulesOf107From(routes[i], loadedSaveUT);
                        count++;
                    }
            ParsekLog.Verbose(LogTag,
                $"Route timing hand-over: {count.ToString(IC)} loop route(s) count today's timing from " +
                loadedSaveUT.ToString("R", IC));
        }

        /// <summary>From when the rules of 1.0.7 hold for a route as <paramref name="saved"/>: its own date, or the loaded
        /// clock when it has none (a save of 1.0.6) or one ahead of the clock (a load that went back), as a loop's
        /// (<see cref="MissionStore.RestampLoopsAheadOfClock"/>). A route that has not started counting yet has no run from
        /// before them: they hold from its loop anchor. One without a date that counts several ships stays without: only a loop
        /// of one ship can be told from its saved clock, so its ships could not end their runs on the old path. Pure.</summary>
        internal static double RulesOf107From(Route saved, double loadedSaveUT)
        {
            double fromUT = saved.LoopRules107FromUT;
            if (double.IsNaN(fromUT) && !double.IsNaN(saved.ShipsFromUT))
                return double.NaN;
            if (!IsUsableCutoffUT(loadedSaveUT) || fromUT == saved.LoopAnchorUT || (fromUT > saved.LoopAnchorUT && fromUT <= loadedSaveUT))
                return fromUT;
            return Math.Max(loadedSaveUT, saved.LoopAnchorUT);
        }

        /// <summary>
        /// After the shared reconcile, gives each kept route back the loop position the loaded
        /// save carries for it: <see cref="Route.LoopAnchorUT"/> (the index space) always, then
        /// <see cref="Route.LastObservedLoopCycleIndex"/>, <see cref="Route.WindowAnchorCycleIndex"/>
        /// and every stop's <see cref="RouteStop.LastFiredCycleIndex"/>, with the cycle counters
        /// (<see cref="RestoreCycleCountersFromSave"/>), when
        /// <see cref="ClockDefinitionMatches"/>; <see cref="Route.LastConsumedPartnerCycle"/> when
        /// the route is linked to the same partner. The other inputs of the loop span (excluded
        /// interval keys, source refs, creation members) change only with the loop start, which
        /// <see cref="ClockDefinitionMatches"/> compares, so when it matches the live copy already
        /// equals the save's.
        /// The player state and the endpoint vessels come back whether or not the clock definition
        /// matches (<see cref="RestorePlayerStateFromSave"/>,
        /// <see cref="RestoreEndpointIdentitiesFromSave"/>): a route edited after the save still ran,
        /// or did not, as the save says. <paramref name="newerPlayerStateRows"/>
        /// (<see cref="SelectPlayerStateRowsNewerThanTheSave"/>) names the kept pause / resume rows
        /// that win over the save. The route's cargo escrow, which belongs to the abandoned run, is
        /// dropped; the tick rebuilds it for a run under way at the save.
        /// Restores nothing when the save is newer than the cutoff (its position is not the
        /// position at the cutoff) or unknown. A route missing from the save keeps the reset.
        /// Touches the Route instances handed in and the escrow only (<paramref name="logTag"/>
        /// only tags its log lines with the calling exit). Returns the loop positions restored.
        /// </summary>
        internal static int RestoreLoopPositionFromSave(
            IReadOnlyList<Route> keptRoutes, IReadOnlyList<Route> savedRoutes,
            double cutoffUT, double loadedSaveUT,
            out int definitionChanged, out int missingFromSave,
            string logTag = LogTag, ICollection<string> keepRebuiltCountersRouteIds = null,
            IReadOnlyDictionary<string, RouteEvent> newerPlayerStateRows = null)
        {
            definitionChanged = 0;
            missingFromSave = 0;
            if (keptRoutes == null || keptRoutes.Count == 0 || savedRoutes == null)
                return 0;
            if (!IsUsableCutoffUT(loadedSaveUT) || !IsUsableCutoffUT(cutoffUT) || loadedSaveUT > cutoffUT)
                return 0;

            var savedById = new Dictionary<string, Route>(StringComparer.Ordinal);
            for (int i = 0; i < savedRoutes.Count; i++)
            {
                Route s = savedRoutes[i];
                if (s != null && !string.IsNullOrEmpty(s.Id) && !savedById.ContainsKey(s.Id))
                    savedById.Add(s.Id, s);
            }

            int restored = 0;
            int anchorsRestored = 0;
            int partnerCursorsRestored = 0;
            int countersRestored = 0;
            int countersKeptRebuilt = 0;
            int playerStateRestored = 0;
            var changes = new StringBuilder();
            for (int i = 0; i < keptRoutes.Count; i++)
            {
                Route kept = keptRoutes[i];
                if (kept == null || string.IsNullOrEmpty(kept.Id))
                    continue;
                if (!savedById.TryGetValue(kept.Id, out Route saved))
                {
                    missingFromSave++;
                    continue;
                }

                // The loop anchor is the cursors' index space: BuildMission copies it into the
                // backing mission and the loop builder takes the phase anchor as
                // max(LoopAnchorUT, spanEnd). TryActivate after the save moved it to the
                // activation UT, which would hold the clock (or offset every saved index) on the
                // abandoned future's anchor. It goes back even when the cursors stay reset.
                if (kept.LoopAnchorUT != saved.LoopAnchorUT)
                {
                    ParsekLog.Verbose(logTag,
                        $"Route reconcile: route {RouteIds.Short(kept.Id)} loop anchor " +
                        $"{kept.LoopAnchorUT.ToString("R", IC)} -> {saved.LoopAnchorUT.ToString("R", IC)} (saved)");
                    kept.LoopAnchorUT = saved.LoopAnchorUT;
                    anchorsRestored++;
                }

                kept.LoopRules107FromUT = RulesOf107From(saved, loadedSaveUT);

                // A linked pair alternates on LastConsumedPartnerCycle against the partner's
                // CompletedCycles, which the shared reconcile rebuilds from the kept rows; left at
                // the abandoned future's value it holds both routes. Only for the same partner.
                if (string.Equals(kept.LinkedRouteId, saved.LinkedRouteId, StringComparison.Ordinal)
                    && kept.LastConsumedPartnerCycle != saved.LastConsumedPartnerCycle)
                {
                    kept.LastConsumedPartnerCycle = saved.LastConsumedPartnerCycle;
                    partnerCursorsRestored++;
                }

                RestoreRunLengthFromSave(kept, saved, logTag);
                bool chainRespaced = OnlyTheIntervalChanged(kept, saved);
                bool earlierClockOnly = !chainRespaced && TakesTheSavesEarlierClock(kept, saved);
                bool respacedAtTheTick = !chainRespaced && !earlierClockOnly && TakesTheSavesInterval(kept, saved);
                bool clockMatches = chainRespaced || earlierClockOnly || respacedAtTheTick
                    || ClockDefinitionMatches(kept, saved);
                RouteEvent newerRow = null;
                newerPlayerStateRows?.TryGetValue(kept.Id, out newerRow);
                changes.Length = 0;
                RestorePlayerStateFromSave(kept, saved, newerRow, clockMatches, changes);
                RestoreEndpointIdentitiesFromSave(kept, saved, changes);
                if (changes.Length > 0)
                {
                    playerStateRestored++;
                    ParsekLog.Info(logTag,
                        $"Route reconcile: route {RouteIds.Short(kept.Id)} back to the loaded save:{changes}" +
                        (newerRow != null
                            ? $" (status from the kept {newerRow.Type} row at ut={newerRow.UT.ToString("R", IC)}, newer than the save)"
                            : string.Empty));
                }
                if (RouteStore.HasEscrow(kept.Id))
                    RouteStore.DropRouteEscrow(kept.Id);

                // The kept resume restarted the loop clock at its press, after the save's cursors
                // were counted: on the save's older anchor the route would owe every run since.
                if (kept.IsLoopRoute && newerRow != null && newerRow.Type == RouteEventType.RouteResumed)
                {
                    RouteOrchestrator.RestartLoopObservation(kept, newerRow.UT);
                    // Its ships since that press were checked in the time that went on, not at this load.
                    kept.ClearLaunchChecks();
                    continue;
                }

                if (!clockMatches)
                {
                    definitionChanged++;
                    ParsekLog.Verbose(logTag,
                        $"Route reconcile: route {RouteIds.Short(kept.Id)} clock definition changed after the save; " +
                        "loop cursors stay reset (next crossing fires)");
                    continue;
                }

                kept.LastObservedLoopCycleIndex = saved.LastObservedLoopCycleIndex;
                kept.ReaimWindowBasisEngaged = saved.ReaimWindowBasisEngaged;
                // A save written while the loop stood at the old launch cap brings its parked
                // cursor back, so the next tick looks for it again.
                kept.OldLaunchCapChecked = false;
                kept.WindowAnchorCycleIndex = earlierClockOnly || respacedAtTheTick ? -1 : saved.WindowAnchorCycleIndex;
                // The save's warp catch-up seed request goes with the save's cursors.
                kept.CursorSeedPending = saved.CursorSeedPending;
                kept.CursorSeedFromUT = saved.CursorSeedFromUT;
                // Which ships of the save had left, and which were held, goes with them too.
                kept.CopyLaunchChecksFrom(saved);
                // Broken at the save, so its cursors stood still there and the time owes nothing;
                // healthy now, so no recovery (RouteStore.RevalidateSources) will ask for the seed.
                if (kept.IsLoopRoute && RouteStore.IsSourceProblemStatus(saved.Status)
                    && !RouteStore.IsSourceProblemStatus(kept.Status))
                    RouteOrchestrator.MarkCursorSeedPending(kept, "source-missing-at-save");
                // The clock the save's cursors count travels with them (W1 landings PR M), so the
                // next tick converts them if the unit's clock is another.
                kept.BackingCadenceSeconds = saved.BackingCadenceSeconds;
                kept.BackingPhaseAnchorUT = saved.BackingPhaseAnchorUT;
                kept.BackingLaunches = saved.BackingLaunches;
                kept.ShipsFromUT = saved.ShipsFromUT;
                kept.OpenRuns = saved.OpenRuns == null ? null : new List<OpenRouteRun>(saved.OpenRuns);
                kept.DroppedRunIds = saved.DroppedRunIds == null ? null : new List<string>(saved.DroppedRunIds);
                kept.CountedLaunch = saved.CountedLaunch;
                kept.CountedLaunchUT = saved.CountedLaunchUT;
                kept.CountedDock = saved.CountedDock;
                kept.CountedUntilUT = saved.CountedUntilUT;
                kept.RunsTodaysTiming = saved.RunsTodaysTiming;
                if (kept.IsLoopRoute)
                    kept.TrueWindowsFromUT = loadedSaveUT;
                // So does the ladder chain those cursors count in (lock plan 4.6 item 4).
                kept.CopyLadderBaseFrom(saved);
                if (chainRespaced && kept.HasLadderBase)
                    kept.ClearLadderNext();
                int stops = kept.Stops?.Count ?? 0;
                for (int s = 0; s < stops; s++)
                {
                    if (kept.Stops[s] != null && saved.Stops[s] != null)
                        kept.Stops[s].LastFiredCycleIndex = saved.Stops[s].LastFiredCycleIndex;
                }
                if (keepRebuiltCountersRouteIds != null && keepRebuiltCountersRouteIds.Contains(kept.Id))
                {
                    countersKeptRebuilt++;
                    ParsekLog.Verbose(logTag,
                        $"Route reconcile: route {RouteIds.Short(kept.Id)} cycle counters stay rebuilt " +
                        $"(completed={kept.CompletedCycles.ToString(IC)} skipped={kept.SkippedCycles.ToString(IC)}, " +
                        $"saved completed={saved.CompletedCycles.ToString(IC)} skipped={saved.SkippedCycles.ToString(IC)}): " +
                        "rows kept after the save's own clock that the save does not hold");
                }
                else if (RestoreCycleCountersFromSave(kept, saved, logTag))
                    countersRestored++;
                restored++;
            }
            ParsekLog.Verbose(logTag,
                $"Route reconcile: restored from the save cursors={restored.ToString(IC)} " +
                $"anchors={anchorsRestored.ToString(IC)} partnerCursors={partnerCursorsRestored.ToString(IC)} " +
                $"counters={countersRestored.ToString(IC)} countersKeptRebuilt={countersKeptRebuilt.ToString(IC)} " +
                $"playerState={playerStateRestored.ToString(IC)} " +
                $"clockChanged={definitionChanged.ToString(IC)} " +
                $"missingFromSave={missingFromSave.ToString(IC)}");
            return restored;
        }

        /// <summary>
        /// The routes whose cycle counters must stay as the reconcile rebuilt them from the kept
        /// rows instead of going back to the loaded save's: a route with a kept row stamped after
        /// the save's own clock (<paramref name="saveClockUT"/>, before any floor raise) and at or
        /// before the effective cutoff (<paramref name="cutoffUT"/>) that the save's own
        /// <c>ROUTE_EVENT_LOG</c> (<paramref name="savedEvents"/>) does not hold. That row was
        /// written after the save (a save inside a go-back's window, loaded by an exit that keys
        /// its cutoff to the floor and runs no window retire), so the save's counters do not
        /// count it: restoring them would reissue its cycle id and resume a dispatch the loaded
        /// world never paid for. Null <paramref name="savedEvents"/> counts every such row as
        /// not held. Empty when the cutoff is not above the save clock. Pure.
        /// </summary>
        internal static HashSet<string> SelectRoutesWithUnheldRowsAfterSaveClock(
            IReadOnlyList<RouteEvent> keptEvents, double saveClockUT, double cutoffUT,
            IReadOnlyList<RouteEvent> savedEvents)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            List<RouteEvent> unheld = RouteEventRetire.SelectUnheldWindowRows(
                keptEvents, saveClockUT, cutoffUT, savedEvents ?? new List<RouteEvent>());
            for (int i = 0; i < unheld.Count; i++)
                ids.Add(unheld[i].RouteId);
            return ids;
        }

        /// <summary>
        /// Gives a kept route the cycle counters the loaded save carries for it
        /// (<see cref="Route.CompletedCycles"/>, <see cref="Route.SkippedCycles"/>), together with
        /// the loop cursors (todo ROUTE-LOAD-MID-CYCLE-MULTISTOP-REDISPATCH). The next cycle id is
        /// <c>cycle-{Completed + Skipped}</c>, so the counters belong to the loop position: the
        /// counters the shared reconcile rebuilt from the kept rows count a multi-stop cycle that
        /// was part delivered at the save as completed, and its next window would then fire under
        /// a fresh id with a second dispatch (a second origin debit) instead of resuming the
        /// logged dispatch. The save's counters were written in the same tick as its rows, so
        /// they agree with the rows kept up to the save, as a cold load of that save would read
        /// them. Pure over the two Route instances. Returns true when a counter changed.
        /// </summary>
        internal static bool RestoreCycleCountersFromSave(Route kept, Route saved, string logTag = LogTag)
        {
            if (kept == null || saved == null)
                return false;
            if (kept.CompletedCycles == saved.CompletedCycles && kept.SkippedCycles == saved.SkippedCycles)
                return false;
            ParsekLog.Verbose(logTag,
                $"Route reconcile: route {RouteIds.Short(kept.Id)} cycle counters " +
                $"completed {kept.CompletedCycles.ToString(IC)}->{saved.CompletedCycles.ToString(IC)} " +
                $"skipped {kept.SkippedCycles.ToString(IC)}->{saved.SkippedCycles.ToString(IC)} (saved; " +
                $"next cycle id cycle-{(saved.CompletedCycles + saved.SkippedCycles).ToString(IC)})");
            kept.CompletedCycles = saved.CompletedCycles;
            kept.SkippedCycles = saved.SkippedCycles;
            return true;
        }

        /// <summary>
        /// Why <see cref="RestoreLoopPositionFromSave"/> would restore nothing for these inputs,
        /// or null when it runs: no-kept-routes, no-save-copy, no-usable-cutoff,
        /// no-loaded-save-clock, save-newer-than-cutoff.
        /// </summary>
        internal static string DescribeRestoreSkip(
            int keptRouteCount, IReadOnlyList<Route> savedRoutes, double cutoffUT, double loadedSaveUT)
        {
            if (keptRouteCount <= 0)
                return "no-kept-routes";
            if (savedRoutes == null)
                return "no-save-copy";
            if (!IsUsableCutoffUT(cutoffUT))
                return "no-usable-cutoff";
            if (!IsUsableCutoffUT(loadedSaveUT))
                return "no-loaded-save-clock";
            if (loadedSaveUT > cutoffUT)
                return "save-newer-than-cutoff";
            return null;
        }

        /// <summary>
        /// The rewind exits' half of the loop-position restore (todo
        /// ROUTE-REWIND-CURSOR-RESET-REFIRES-LATEST-CROSSING). The go-back rewind
        /// (<c>ParsekScenario.HandleRewindOnLoad</c>) and the Re-Fly start
        /// (<c>ReconciliationBundle.Restore(cutoff)</c>) call it right after the shared
        /// <see cref="RouteRewindClassifier.ReconcileStoreAtRewind"/> has installed the kept
        /// routes: it runs <see cref="RestoreLoopPositionFromSave"/> over
        /// <see cref="RouteStore.CommittedRoutes"/> with the loaded save's own route copy, so the
        /// reset does not re-fire the crossing that most recently passed before the cutoff.
        /// <paramref name="savedRoutes"/> null (no copy in hand) leaves the reset standing. Sets
        /// Route fields only, never a route event (both exits run inside OnLoad). One log line per call.
        /// </summary>
        internal static int RestoreLoopPositionAtRewindExit(
            IReadOnlyList<Route> savedRoutes, double cutoffUT, double loadedSaveUT,
            string logTag, string logPrefix, ICollection<string> keepRebuiltCountersRouteIds = null,
            IReadOnlyDictionary<string, RouteEvent> newerPlayerStateRows = null)
        {
            int keptCount = RouteStore.CommittedRoutes.Count;
            string cutoffText = cutoffUT.ToString("R", IC);
            string saveText = loadedSaveUT.ToString("R", IC);
            string skip = DescribeRestoreSkip(keptCount, savedRoutes, cutoffUT, loadedSaveUT);
            if (skip != null)
            {
                string line = logPrefix + ": loop position not restored from the loaded save: " +
                    $"reason={skip} cutoff={cutoffText} loadedSaveUT={saveText} " +
                    $"keptRoutes={keptCount.ToString(IC)}" +
                    (keptCount > 0 ? "; kept loop cursors stay reset (the next crossing fires)" : string.Empty);
                if (keptCount > 0)
                    ParsekLog.Info(logTag, line);
                else
                    ParsekLog.Verbose(logTag, line);
                return 0;
            }

            int restored = RestoreLoopPositionFromSave(
                RouteStore.CommittedRoutes, savedRoutes, cutoffUT, loadedSaveUT,
                out int definitionChanged, out int missingFromSave,
                logTag, keepRebuiltCountersRouteIds, newerPlayerStateRows);
            ParsekLog.Info(logTag,
                logPrefix + ": loop position restored from the loaded save at cutoff=" + cutoffText +
                $" loadedSaveUT={saveText} keptRoutes={keptCount.ToString(IC)} " +
                $"savedRoutes={savedRoutes.Count.ToString(IC)} loopPositionsRestored={restored.ToString(IC)} " +
                $"clockChanged={definitionChanged.ToString(IC)} " +
                $"missingFromSave={missingFromSave.ToString(IC)} " +
                $"countersKeptRebuilt={(keepRebuiltCountersRouteIds?.Count ?? 0).ToString(IC)}");
            return restored;
        }

        /// <summary>
        /// The rewind save's own UT for its route copy: the UT the save was written at, as
        /// <c>RewindLauncher.PreProcessRewindSave</c> read it before winding the clock back by the
        /// lead time (<paramref name="preWindbackSaveUT"/>), else the parsed save's clock
        /// (<paramref name="parsedClockUT"/>; a save loaded without the windback, such as the
        /// career-start snapshot, carries its own UT there).
        /// </summary>
        internal static double ResolveRewindSaveOwnUT(double preWindbackSaveUT, double parsedClockUT)
        {
            return IsUsableCutoffUT(preWindbackSaveUT) ? preWindbackSaveUT : parsedClockUT;
        }

        /// <summary>
        /// The go-back rewind's route cutoff: the rewind save's own UT
        /// (<paramref name="rewindSaveUT"/>, before the lead-time windback) when its route copy is
        /// in hand, else the wound-back clock (<paramref name="rewindAdjustedUT"/>). Every route
        /// state the exit restores (loop cursors, which routes exist) comes
        /// from that copy, so the route rows kept must be the rows up to the same moment: a
        /// crossing between the two UTs keeps its saved cursor and its rows. Without a copy nothing is restored, the reset stands, and the rows after the
        /// clock are retired so the reset re-fires them once. Only the route reconcile reads it;
        /// the career cutoff stays at the clock. <paramref name="source"/> names the choice.
        /// </summary>
        internal static double ResolveGoBackRouteCutoffUT(
            double rewindAdjustedUT, IReadOnlyList<Route> rewindSaveRoutes, double rewindSaveUT,
            out string source)
        {
            if (rewindSaveRoutes == null)
                source = "rewind-adjusted-ut:no-save-copy";
            else if (!IsUsableCutoffUT(rewindSaveUT))
                source = "rewind-adjusted-ut:no-save-ut";
            else if (rewindSaveUT < rewindAdjustedUT)
                source = "rewind-adjusted-ut:save-before-clock";
            else
            {
                source = "rewind-save-ut";
                return rewindSaveUT;
            }
            return rewindAdjustedUT;
        }

        /// <summary>
        /// The go-back rewind's route reconcile, run by <c>ParsekScenario.HandleRewindOnLoad</c>.
        /// Without it the abandoned future's route events survive (the UT-blind dispatch dedup
        /// then swallows re-played cycles), kept routes carry its loop cursors, and routes
        /// created after the cutoff stay committed. Retires route events after the cutoff in
        /// place, runs the shared store reconcile over the live route lists (RouteStore survives
        /// the in-session load, so they are the pre-rewind capture; snapshots because
        /// <c>InstallRoutesAtRewind</c> replaces the lists), then gives each kept route its loop
        /// position back from the rewind save's own copy. The cutoff is
        /// <see cref="ResolveGoBackRouteCutoffUT"/>. Writes no route event (it runs inside OnLoad).
        /// Returns the cutoff used. <paramref name="rewindSaveOwnClockUT"/> (the save's clock
        /// before its floor raise, NaN when unknown) and <paramref name="rewindSaveEvents"/> (its
        /// own route events) decide which routes keep their rebuilt cycle counters
        /// (<see cref="SelectRoutesWithUnheldRowsAfterSaveClock"/>).
        /// </summary>
        internal static double ReconcileAtGoBackRewind(
            double rewindAdjustedUT, IReadOnlyList<Route> rewindSaveRoutes, double rewindSaveUT,
            double rewindSaveOwnClockUT = double.NaN, IReadOnlyList<RouteEvent> rewindSaveEvents = null)
        {
            double cutoffUT = ResolveGoBackRouteCutoffUT(
                rewindAdjustedUT, rewindSaveRoutes, rewindSaveUT, out string cutoffSource);
            // The rows kept between the wound-back clock and the cutoff lie ahead of the clock:
            // every later load and save must know they are settled until the clock passes them.
            RouteStore.StateFloorUT = cutoffSource == "rewind-save-ut" && cutoffUT > rewindAdjustedUT
                ? cutoffUT
                : double.NaN;
            int retiredRouteRows = RouteEventLog.RetireFutureRouteActionsAtRewind(
                cutoffUT, out IReadOnlyList<RouteEvent> keptEvents);
            ParsekLog.Info("Rewind",
                "OnLoad: go-back route reconcile at cutoff=" + cutoffUT.ToString("R", IC) +
                " retiredRouteRows=" + retiredRouteRows.ToString(IC) +
                " committedRoutes=" + RouteStore.CommittedRoutes.Count.ToString(IC) +
                " dormantRoutes=" + RouteStore.DormantRoutes.Count.ToString(IC) +
                " cutoffSource=" + cutoffSource +
                " rewindAdjustedUT=" + rewindAdjustedUT.ToString("R", IC) +
                " rewindSaveUT=" + rewindSaveUT.ToString("R", IC) +
                " stateFloorUT=" + (double.IsNaN(RouteStore.StateFloorUT) ? "none" : RouteStore.StateFloorUT.ToString("R", IC)));
            RouteRewindClassifier.ReconcileStoreAtRewind(
                new List<Route>(RouteStore.CommittedRoutes),
                new List<Route>(RouteStore.DormantRoutes),
                cutoffUT,
                keptEvents,
                logTag: "Rewind",
                logPrefix: "OnLoad go-back");
            HashSet<string> keepRebuiltCounters = SelectRoutesWithUnheldRowsAfterSaveClock(
                keptEvents, rewindSaveOwnClockUT, cutoffUT, rewindSaveEvents);
            if (keepRebuiltCounters.Count > 0)
                ParsekLog.Info("Rewind",
                    "OnLoad go-back: rewind save written inside an earlier go-back window " +
                    $"ownClockUT={rewindSaveOwnClockUT.ToString("R", IC)} cutoff={cutoffUT.ToString("R", IC)} " +
                    $"savedEvents={(rewindSaveEvents == null ? "unknown" : rewindSaveEvents.Count.ToString(IC))}: " +
                    $"{keepRebuiltCounters.Count.ToString(IC)} route(s) keep rebuilt cycle counters " +
                    "(rows kept after the save's own clock that it does not hold)");
            RestoreLoopPositionAtRewindExit(
                rewindSaveRoutes, cutoffUT, rewindSaveUT,
                logTag: "Rewind",
                logPrefix: "OnLoad go-back",
                keepRebuiltCountersRouteIds: keepRebuiltCounters,
                newerPlayerStateRows: SelectPlayerStateRowsNewerThanTheSave(
                    keptEvents, rewindSaveOwnClockUT, cutoffUT, rewindSaveEvents));
            return cutoffUT;
        }

        /// <summary>
        /// The go-back rewind's capture of the loaded save's route copy, called from
        /// <c>RecordingStore.ExecuteRewindSaveLoad</c> right after <c>GamePersistence.LoadGame</c>
        /// parsed the rewind save and before the Space Center load. That OnLoad node is
        /// persistent.sfs as last written (<c>SpaceCenterMain.Start</c> reloads it and
        /// <c>Game.Load</c> hands its scenario protos to OnLoad), so the rewind save's own ROUTES
        /// exist only in <paramref name="scenarios"/>, the parsed game's scenario protos built
        /// from the file. Parses them into detached Route instances and parks them with the
        /// save's own UT (<paramref name="rewindSaveUT"/>, before the lead-time windback: the
        /// moment the copy describes, <see cref="ResolveRewindSaveOwnUT"/>) in
        /// <see cref="RewindContext"/> for <c>HandleRewindOnLoad</c>. A read that throws parks no
        /// copy (the reset then stands) instead of failing the rewind it runs inside.
        /// </summary>
        internal static void CaptureRewindSaveRoutes(
            IList<ProtoScenarioModule> scenarios, double rewindSaveUT, string label)
        {
            List<Route> saved;
            try
            {
                saved = RouteStore.ReadSavedCommittedRoutesFromScenarios(scenarios);
            }
            catch (Exception ex)
            {
                saved = null;
                ParsekLog.Warn("Rewind",
                    $"{label}: reading the rewind save's route copy threw {ex.GetType().Name}: {ex.Message}; " +
                    "route loop cursors will stay reset");
            }
            // A rewind save written inside an earlier go-back's window carries that floor: its
            // route copy describes the later moment.
            double carriedFloor = RouteStore.ReadSavedRouteStateFloorUTFromScenarios(scenarios);
            double routeStateUT = ApplyRouteStateFloor(rewindSaveUT, carriedFloor);
            IReadOnlyList<RouteEvent> savedEvents = null;
            if (saved != null)
            {
                try
                {
                    savedEvents = ReadSavedEventsFromScenarios(scenarios);
                }
                catch (Exception ex)
                {
                    savedEvents = null;
                    ParsekLog.Warn("Rewind",
                        $"{label}: reading the rewind save's route events threw {ex.GetType().Name}: {ex.Message}; " +
                        "every route row after its own clock counts as not held");
                }
            }
            RewindContext.SetRewindSaveRoutes(saved, routeStateUT, rewindSaveUT, savedEvents);
            ParsekLog.Info("Rewind",
                $"{label}: rewind save's own route copy read for the loop-position restore: " +
                $"routes={(saved == null ? "unknown (no ParsekScenario in the save)" : saved.Count.ToString(IC))} " +
                $"saveUT={rewindSaveUT.ToString("R", IC)} " +
                $"carriedFloor={(double.IsNaN(carriedFloor) ? "none" : carriedFloor.ToString("R", IC))} " +
                $"routeStateUT={routeStateUT.ToString("R", IC)} " +
                $"savedEvents={(savedEvents == null ? "none" : savedEvents.Count.ToString(IC))}");
        }

        /// <summary>
        /// <see cref="RouteEventLog.ReadSavedEvents"/> over a parsed game's own
        /// <c>ParsekScenario</c> proto (the go-back rewind's parsed save); null without one.
        /// </summary>
        internal static IReadOnlyList<RouteEvent> ReadSavedEventsFromScenarios(IList<ProtoScenarioModule> scenarios)
        {
            if (scenarios == null)
                return null;
            for (int i = 0; i < scenarios.Count; i++)
            {
                ProtoScenarioModule proto = scenarios[i];
                if (proto != null
                    && string.Equals(proto.moduleName, nameof(ParsekScenario), StringComparison.Ordinal))
                {
                    return RouteEventLog.ReadSavedEvents(proto.GetData());
                }
            }
            return null;
        }

        /// <summary>
        /// Runs the reconcile for one load. <paramref name="cutoffUT"/> comes from
        /// <see cref="ResolveCutoffUT"/>; <paramref name="loadedSaveUT"/> is the loaded save's own
        /// clock (it gates the loop-position restore); <paramref name="savedRoutes"/> is the loaded
        /// save's committed route copy (<see cref="RouteStore.ReadSavedCommittedRoutes"/>).
        /// Logs one line per call.
        /// </summary>
        internal static RouteLoadReconcileOutcome ReconcileAtInSessionLoad(
            LoadKind kind, double cutoffUT, double loadedSaveUT, IReadOnlyList<Route> savedRoutes)
        {
            return ReconcileAtInSessionLoad(kind, cutoffUT, loadedSaveUT, savedRoutes, window: null);
        }

        /// <summary>
        /// <see cref="ReconcileAtInSessionLoad(LoadKind, double, double, IReadOnlyList{Route})"/>
        /// for a load of a save written inside a go-back's window (<paramref name="window"/>, null
        /// otherwise; <paramref name="cutoffUT"/> is then the floor). Before the ordinary retire
        /// above the floor, it retires the events in (save clock, floor] the save does not hold
        /// (<see cref="RouteEventLog.RetireUnheldWindowRows"/>) and sends the routes created
        /// after the save dormant (<see cref="SelectRoutesCreatedAfterTheSave"/>). The cycle
        /// state reset and the loop-position restore stay keyed to the floor, so a cycle the
        /// save holds as dispatched resumes instead of being counted again. Both also count as
        /// evidence on an InSessionOther load.
        /// </summary>
        internal static RouteLoadReconcileOutcome ReconcileAtInSessionLoad(
            LoadKind kind, double cutoffUT, double loadedSaveUT, IReadOnlyList<Route> savedRoutes,
            RouteSaveWindow window)
        {
            string cutoffText = cutoffUT.ToString("R", IC);
            string saveText = loadedSaveUT.ToString("R", IC);

            int unheldWindowRows = 0;
            HashSet<string> createdAfterTheSave = null;
            if (window != null && kind != LoadKind.Cold && kind != LoadKind.PlainRewind
                && kind != LoadKind.ReFlyStart)
            {
                unheldWindowRows = RouteEventRetire.SelectUnheldWindowRows(
                    RouteEventLog.Events, window.SaveUT, window.FloorUT, window.SavedEvents).Count;
                createdAfterTheSave = SelectRoutesCreatedAfterTheSave(
                    RouteStore.CommittedRoutes, window.SavedRoutes, window.SaveUT);
                ParsekLog.Info(LogTag,
                    $"Route reconcile at in-session load: kind={kind} save written inside a go-back window " +
                    $"saveUT={window.SaveUT.ToString("R", IC)} floorUT={window.FloorUT.ToString("R", IC)} " +
                    $"savedEvents={window.SavedEvents.Count.ToString(IC)} savedRoutes={window.SavedRoutes.Count.ToString(IC)} " +
                    $"unheldWindowRows={unheldWindowRows.ToString(IC)} " +
                    $"routesCreatedAfterTheSave={createdAfterTheSave.Count.ToString(IC)}");
            }

            bool evidenceFound = false;
            string evidence = "not-read";
            if (kind == LoadKind.InSessionOther && IsUsableCutoffUT(cutoffUT))
            {
                evidenceFound = HasRouteStateAfterUT(
                    cutoffUT, RouteStore.CommittedRoutes,
                    RouteEventLog.HasEventsAfterUT(cutoffUT), out evidence);
                if (!evidenceFound && window != null)
                    evidenceFound = HasWindowStateAfterSave(unheldWindowRows, createdAfterTheSave, out evidence);
            }

            RouteLoadReconcileOutcome outcome = Decide(kind, cutoffUT, evidenceFound);
            if (outcome == RouteLoadReconcileOutcome.SkippedNothingAfterCutoff)
            {
                // Nothing to retire, but the load still branches the timeline at the cutoff: a
                // route row created from now on is in no chain tip snapshot committed before
                // this load, so each such snapshot captured after the cutoff gets its watermark
                // lowered to it. A forward or same-instant load touches no snapshot, and no row is
                // removed, so it is OnLoad-safe.
                ChainTipRouteCargo.CaptureRetiredRouteCargo(
                    null, cutoffUT, RouteStore.CommittedRoutes, RouteStore.DormantRoutes,
                    "in-session load " + kind);
            }
            if (outcome != RouteLoadReconcileOutcome.Reconciled)
            {
                ParsekLog.Verbose(LogTag,
                    $"Route reconcile skipped at in-session load: kind={kind} outcome={outcome} " +
                    $"cutoff={cutoffText} loadedSaveUT={saveText} evidence={evidence} " +
                    $"committedRoutes={RouteStore.CommittedRoutes.Count}");
                return outcome;
            }

            int windowRowsRetired = 0;
            if (window != null && unheldWindowRows > 0)
                windowRowsRetired = RouteEventLog.RetireUnheldWindowRows(
                    window.SaveUT, window.FloorUT, window.SavedEvents, out _);
            int retiredRouteRows = RouteEventLog.RetireFutureRouteActionsAtRewind(
                cutoffUT, out IReadOnlyList<RouteEvent> keptEvents);
            int dormantBefore = RouteStore.DormantRoutes.Count;
            RouteRewindClassifier.ReconcileStoreAtRewind(
                new List<Route>(RouteStore.CommittedRoutes),
                new List<Route>(RouteStore.DormantRoutes),
                cutoffUT,
                keptEvents,
                logTag: LogTag,
                logPrefix: "OnLoad in-session " + kind,
                forceDormantRouteIds: createdAfterTheSave,
                // A discard leaves the route as the Re-Fly's start would have: it may have come back
                // and be running by now, its mark used up.
                runningRoutesRunWhenBack: kind == LoadKind.DiscardReFly);

            int restored = RestoreLoopPositionFromSave(
                RouteStore.CommittedRoutes, savedRoutes, cutoffUT, loadedSaveUT,
                out int definitionChanged, out int missingFromSave);

            ParsekLog.Info(LogTag,
                $"Route reconcile at in-session load: kind={kind} cutoff={cutoffText} " +
                $"loadedSaveUT={saveText} evidence={evidence} retiredRouteRows={retiredRouteRows} " +
                $"committedRoutes={RouteStore.CommittedRoutes.Count} " +
                $"newlyDormant={RouteStore.DormantRoutes.Count - dormantBefore} " +
                $"savedRoutes={savedRoutes?.Count ?? 0} loopPositionsRestored={restored} " +
                $"clockChanged={definitionChanged} " +
                $"missingFromSave={missingFromSave}" +
                (window != null
                    ? $" windowSaveUT={window.SaveUT.ToString("R", IC)} windowRowsRetired={windowRowsRetired} " +
                      $"windowRoutesDormant={createdAfterTheSave?.Count ?? 0}"
                    : string.Empty));
            return outcome;
        }

        /// <summary>
        /// The OnLoad entry: reads the loaded save's committed routes from
        /// <paramref name="loadedNode"/> only when the load reconciles, then runs
        /// <see cref="ReconcileAtInSessionLoad(LoadKind, double, double, IReadOnlyList{Route})"/>.
        /// </summary>
        internal static RouteLoadReconcileOutcome ReconcileAtInSessionLoad(
            LoadKind kind, double cutoffUT, double loadedSaveUT, ConfigNode loadedNode)
        {
            // The loaded save's route state floor (a save written inside a go-back's lead-time
            // window, the outgoing node of a scene change in it included): its route copy is as
            // of the floor, so the cutoff and the copy's UT rise to it. Loads owned elsewhere
            // (cold, plain rewind, Re-Fly start) set the floor on their own paths.
            double carriedFloor = RouteStore.ReadSavedRouteStateFloorUT(loadedNode);
            double routeCutoffUT = ApplyRouteStateFloor(cutoffUT, carriedFloor);
            double routeStateUT = ApplyRouteStateFloor(loadedSaveUT, carriedFloor);
            if (routeCutoffUT != cutoffUT)
            {
                ParsekLog.Info(LogTag,
                    $"Route reconcile at in-session load: kind={kind} cutoff {cutoffUT.ToString("R", IC)} -> " +
                    $"{routeCutoffUT.ToString("R", IC)} (the loaded save's route state floor; its route copy " +
                    "is as of the floor)");
            }
            bool ownedHere = Decide(kind, cutoffUT, routeStateAfterCutoff: true)
                != RouteLoadReconcileOutcome.SkippedOwnedElsewhere;
            if (ownedHere)
                InstallFloorAfterLoad(loadedSaveUT, carriedFloor, LogTag, "In-session load " + kind);

            List<Route> saved = Decide(kind, routeCutoffUT, routeStateAfterCutoff: true)
                == RouteLoadReconcileOutcome.Reconciled
                ? RouteStore.ReadSavedCommittedRoutes(loadedNode)
                : null;
            // A save written inside the window holds the go-back's settled rows in (its clock,
            // floor] but not the rows and routes made after it; its own log and route copy say
            // which are which.
            RouteSaveWindow window = ownedHere && RouteEventRetire.IsInSaveWindow(cutoffUT, carriedFloor)
                ? TryBuildSaveWindow(cutoffUT, carriedFloor,
                    RouteEventLog.ReadSavedEvents(loadedNode),
                    saved ?? RouteStore.ReadSavedCommittedRoutes(loadedNode))
                : null;
            return ReconcileAtInSessionLoad(kind, routeCutoffUT, routeStateUT, saved, window);
        }

        /// <summary>
        /// The cold load of a persistent.sfs a Discard Re-fly wrote and no later save replaced (the
        /// game stopped before one): the routes just read from <paramref name="loadedNode"/> are
        /// the abandoned session's, so they go through the reconcile the discard's own load runs,
        /// keyed to the file's clock and the copy of the rewind point's routes the file carries
        /// (<see cref="RouteStore.SavedRouteStateNodeName"/>). A file without one is left alone. A
        /// throw keeps the routes as read. Returns whether it ran.
        /// </summary>
        internal static bool ReconcileColdLoadAfterDiscard(ConfigNode loadedNode, double loadedSaveUT)
        {
            ConfigNode landed = loadedNode?.GetNode(RouteStore.SavedRouteStateNodeName);
            if (landed == null)
                return false;
            ParsekLog.Info(LogTag,
                "Route reconcile at cold load: the save was written by a Discard Re-fly and not saved since; " +
                $"its routes go back to the rewind point's at loadedSaveUT={loadedSaveUT.ToString("R", IC)}");
            try
            {
                ReconcileAtInSessionLoad(LoadKind.DiscardReFly, loadedSaveUT, loadedSaveUT, landed);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(LogTag,
                    $"Route reconcile at cold load threw {ex.GetType().Name}: {ex.Message}; routes left as read");
            }
            return true;
        }

        /// <summary>
        /// The Re-Fly start's route cutoff: the bundle's retire cutoff
        /// (<paramref name="cutoffUT"/>, the post-load clock), raised to the UT the RP
        /// quicksave's route copy describes (<paramref name="loadedRouteStateUT"/>, its clock
        /// raised to the floor it carries) when that copy is in hand and lies ahead. Without a
        /// copy, or on the route-blind rollback (+inf), the cutoff stands.
        /// </summary>
        internal static double ResolveLoadedRouteCutoffUT(
            double cutoffUT, IReadOnlyList<Route> loadedSaveRoutes, double loadedRouteStateUT)
        {
            if (loadedSaveRoutes == null || !IsUsableCutoffUT(cutoffUT))
                return cutoffUT;
            return ApplyRouteStateFloor(cutoffUT, loadedRouteStateUT);
        }
    }
}
