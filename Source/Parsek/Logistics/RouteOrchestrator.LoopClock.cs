using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    // The route's loop clock: the backing mission's loop unit and the seconds to the next dock crossing or dispatch window.
    internal static partial class RouteOrchestrator
    {
        /// <summary>
        /// READ-ONLY next-dock-crossing countdown accessor (H1, UI layer). Given a
        /// route and the current UT, returns in <paramref name="seconds"/> the
        /// wall-clock-UT seconds until the route's loop clock next reaches the
        /// recorded dock PHASE (one delivery == one dock crossing). Built for the
        /// Logistics window's "Next delivery" countdown; the window THROTTLES the
        /// call (the <see cref="ResolveLoopUnit"/> build is not free) and never sees
        /// a <see cref="GhostPlaybackLogic.LoopUnit"/> or the raw committed lists, so
        /// the ERS/ELS grep gate stays green with no allowlist change (the only raw
        /// read stays behind <see cref="ResolveLoopUnit"/> in this allowlisted file).
        ///
        /// <para><b>Strictly read-only.</b> Mirrors the
        /// <see cref="PrepareLoopRoute"/> resolve path
        /// (<see cref="ResolveLoopUnit"/>) but mutates NOTHING: it never touches
        /// <see cref="Route.LastObservedLoopCycleIndex"/> or any loop-clock state.
        /// Only <see cref="PrepareLoopRoute"/> advances the dispatch phase.</para>
        ///
        /// <para>Returns <c>false</c> (<paramref name="seconds"/> = 0) when the route
        /// is not ghost-driving (<see cref="RouteStatusPolicy.GhostDriving"/> false:
        /// Paused / EndpointLost / MissingSourceRecording / SourceChanged), has no
        /// resolvable loop unit this tick, carries a non-v0 schedule / loiter cut, or
        /// the recorded dock UT falls outside the unit's span. The window shows a
        /// dash / falls back to its wait-state countdown in those cases.</para>
        /// </summary>
        /// <param name="route">The route to count down for.</param>
        /// <param name="nowUT">Current game UT.</param>
        /// <param name="seconds">Seconds until the next dock crossing (always &gt; 0
        /// on success); 0 on a false return.</param>
        /// <returns>True when a finite next-dock-crossing countdown exists.</returns>
        internal static bool TryComputeSecondsToNextDockCrossing(
            Route route, double nowUT, out double seconds)
        {
            seconds = 0.0;

            if (route == null)
                return false;

            // Status gate: only ghost-driving routes run the loop clock, so only
            // they have a next-crossing. Mirrors the loop-route run queue's first gate.
            if (!RouteStatusPolicy.GhostDriving(route.Status))
            {
                ParsekLog.VerboseRateLimited(Tag, "next-cross-" + route.Id,
                    $"NextDockCrossing: route {ShortIdForLog(route)} status={route.Status} " +
                    "not ghost-driving, no countdown", 5.0);
                return false;
            }

            // Resolve the backing-mission loop unit (test seam or live build). The
            // raw committed-list read stays inside ResolveLoopUnit in this
            // allowlisted file.
            GhostPlaybackLogic.LoopUnit? unitOpt = ResolveLoopUnit(route, nowUT);
            if (!unitOpt.HasValue)
            {
                ParsekLog.VerboseRateLimited(Tag, "next-cross-" + route.Id,
                    $"NextDockCrossing: route {ShortIdForLog(route)} no resolvable loop unit, no countdown",
                    5.0);
                return false;
            }
            GhostPlaybackLogic.LoopUnit unit = CursorClock(unitOpt.Value, nowUT, out _);

            // Pure crossing-to-seconds math (gate-safe; reads only LoopUnit accessors).
            bool ok = RouteLoopClock.TryComputeSecondsToNextDockCrossing(
                unit, nowUT, route.RecordedDockUT, LastCycleWithoutDelivery(route, unit), out seconds);
            if (!ok)
            {
                ParsekLog.VerboseRateLimited(Tag, "next-cross-" + route.Id,
                    $"NextDockCrossing: route {ShortIdForLog(route)} dock-out-of-span/non-v0 " +
                    $"(dockUT={route.RecordedDockUT.ToString("R", IC)} " +
                    $"spanStart={unit.SpanStartUT.ToString("R", IC)} spanEnd={unit.SpanEndUT.ToString("R", IC)}) " +
                    "no countdown", 5.0);
                seconds = 0.0;
                return false;
            }

            ParsekLog.VerboseRateLimited(Tag, "next-cross-" + route.Id,
                $"NextDockCrossing: route {ShortIdForLog(route)} secondsToNextDock={seconds.ToString("R", IC)} " +
                $"at ut={nowUT.ToString("R", IC)} lastObserved={route.LastObservedLoopCycleIndex.ToString(IC)}",
                5.0);
            return true;
        }

        /// <summary>
        /// (M5 D8) READ-ONLY next-dispatch-WINDOW countdown accessor for the
        /// Logistics window. Mirrors <see cref="TryComputeSecondsToNextDockCrossing"/>'s
        /// discipline (throttled by the ~1 Hz legibility cache, mutates NOTHING,
        /// never leaks a <see cref="GhostPlaybackLogic.LoopUnit"/> or a raw
        /// committed list) but serves the WINDOWED bases the flat H1 helper
        /// deliberately refuses: for <see cref="RouteWindowBasis.ZeroDriftSchedule"/>
        /// the next scheduled launch (<c>RelaunchSchedule.NextLaunchAfter</c>);
        /// for <see cref="RouteWindowBasis.ReaimWindows"/> the launch of the next
        /// DELIVERABLE window (<see cref="TryResolveNextReaimLaunch"/>). The countdown targets the
        /// window LAUNCH, not the dock instant (per-launch knob timings / loiter
        /// cuts make the exact dock offset builder-internal; the launch is the
        /// honest, stable number - label it so, D8).
        ///
        /// <para><b>Field-source pin (review Missed #2).</b> ALL window
        /// arithmetic here reads <c>unit.PhaseAnchorUT</c> /
        /// <c>unit.CadenceSeconds</c>, NEVER raw <c>ReaimSchedule</c> fields:
        /// pad-align updates <c>sched.FirstDepartureUT</c> / <c>CadenceSeconds</c>
        /// but NOT <c>sched.PhaseAnchorUT</c>, and the unit anchor additionally
        /// carries the loiter-compression cutBeforeDeparture shift - raw sched
        /// fields desynchronize k from the firing index space.</para>
        ///
        /// <para><paramref name="basis"/> + <paramref name="targetBody"/> are
        /// populated whenever the unit resolves (even on a false return) so the
        /// caller can label the row; a <see cref="RouteWindowBasis.FlatInterval"/>
        /// route returns false and the caller keeps the existing flat dock
        /// countdown - flat rows render byte-identically.</para>
        /// </summary>
        /// <param name="route">The route to count down for.</param>
        /// <param name="nowUT">Current game UT.</param>
        /// <param name="seconds">Seconds until the next deliverable dispatch
        /// window's launch (&gt; 0 on success); 0 on a false return.</param>
        /// <param name="basis">The derived window basis (FlatInterval when the
        /// route has no resolvable unit); a paused route has the one it will run on.</param>
        /// <param name="targetBody">The re-aim plan's target body for the basis
        /// label ("(Duna transfer)"), or null.</param>
        /// <returns>True when a finite windowed launch countdown exists.</returns>
        internal static bool TryComputeSecondsToNextDispatchWindow(
            Route route, double nowUT, out double seconds,
            out RouteWindowBasis basis, out string targetBody)
            => TryComputeSecondsToNextDispatchWindow(
                route, nowUT, out seconds, out basis, out targetBody, out _);

        /// <summary>
        /// <see cref="TryComputeSecondsToNextDispatchWindow(Route, double, out double, out RouteWindowBasis, out string)"/>,
        /// and, when it returns false because a station-locked schedule has found no admissible
        /// launch yet (a pad + station route whose station is out of reach of every pad window
        /// scanned so far, lock plan gap 7), the seconds until the schedule scans again in
        /// <paramref name="secondsToRecheck"/> (else 0). The Logistics window shows that as its
        /// existing recheck countdown instead of "No run scheduled" on an active route.
        /// </summary>
        internal static bool TryComputeSecondsToNextDispatchWindow(
            Route route, double nowUT, out double seconds,
            out RouteWindowBasis basis, out string targetBody, out double secondsToRecheck)
        {
            seconds = 0.0;
            secondsToRecheck = 0.0;
            basis = RouteWindowBasis.FlatInterval;
            targetBody = null;

            if (route == null)
                return false;

            GhostPlaybackLogic.LoopUnit? unitOpt = UnitOfItsRow(route, nowUT);
            if (!unitOpt.HasValue)
                return false;
            GhostPlaybackLogic.LoopUnit unit = CountdownClock(route, unitOpt.Value, nowUT, out long windowAnchor);

            basis = RouteLoopClock.DeriveWindowBasis(unit);
            if (basis == RouteWindowBasis.ReaimWindows && unit.ReaimPlan.HasValue)
                targetBody = unit.ReaimPlan.Value.TargetBody;

            // A route that does not run has the launches it will run on, but no next one (mirrors the H1
            // accessor, whose rate-limited log already names the status).
            if (!RouteStatusPolicy.GhostDriving(route.Status))
                return false;

            switch (basis)
            {
                case RouteWindowBasis.ZeroDriftSchedule:
                {
                    // Non-uniform launch UTs: resolve through the schedule only
                    // (the flat arithmetic is INVALID for a Scheduled index).
                    double next = unit.Launches.NextLaunchUT(nowUT);
                    if (double.IsNaN(next) || next <= nowUT)
                    {
                        // No launch scheduled yet: the strict station search scans on as time
                        // moves; its next scan is the recheck date.
                        if (double.IsNaN(next)
                            && unit.Launches.TryGetRecheckUT(nowUT, out double recheckUT, out double searchedUntilUT))
                        {
                            secondsToRecheck = recheckUT - nowUT;
                            ParsekLog.VerboseRateLimited(Tag, "next-window-" + route.Id,
                                $"NextDispatchWindow: route {ShortIdForLog(route)} basis=ZeroDriftSchedule " +
                                $"no launch scheduled yet (scanned to UT " +
                                $"{searchedUntilUT.ToString("R", IC)}); " +
                                $"rechecks at {recheckUT.ToString("R", IC)} " +
                                $"seconds={secondsToRecheck.ToString("R", IC)} at ut={nowUT.ToString("R", IC)}", 5.0);
                        }
                        return false;
                    }
                    seconds = next - nowUT;
                    ParsekLog.VerboseRateLimited(Tag, "next-window-" + route.Id,
                        $"NextDispatchWindow: route {ShortIdForLog(route)} basis=ZeroDriftSchedule " +
                        $"nextLaunchUT={next.ToString("R", IC)} seconds={seconds.ToString("R", IC)} " +
                        $"at ut={nowUT.ToString("R", IC)}", 5.0);
                    return true;
                }

                case RouteWindowBasis.ReaimWindows:
                {
                    if (!TryResolveNextReaimLaunch(route, unit, windowAnchor, nowUT,
                            out long k, out double launchUT, out double earlySeconds))
                        return false;
                    seconds = launchUT - nowUT;
                    ParsekLog.VerboseRateLimited(Tag, "next-window-" + route.Id,
                        $"NextDispatchWindow: route {ShortIdForLog(route)} basis=ReaimWindows " +
                        $"window={k.ToString(IC)} launchUT={launchUT.ToString("R", IC)} " +
                        $"seconds={seconds.ToString("R", IC)} earlySeconds={earlySeconds.ToString("R", IC)} " +
                        $"(N={RouteLoopClock.ResolveResidualCadence(basis, route.CadenceMultiplier).ToString(IC)} anchor={windowAnchor.ToString(IC)} " +
                        $"target={targetBody ?? "<none>"}) at ut={nowUT.ToString("R", IC)}", 5.0);
                    return true;
                }

                default:
                    // FlatInterval: the existing flat dock countdown owns it.
                    return false;
            }
        }

        /// <summary>
        /// READ-ONLY: when the route's next ship leaves, on any window basis; the one answer the detail's
        /// "Warp to next..." stops before. A windowed route answers the launch its countdown names
        /// (<see cref="TryComputeSecondsToNextDispatchWindow(Route, double, out double, out RouteWindowBasis, out string)"/>),
        /// a flat one the next step of its loop (<see cref="GhostPlaybackLogic.NextLoopLaunchUT"/>, the
        /// launch the mission loops count down to). A ship the launch check may still keep home counts:
        /// what it lacks can change before it leaves. False for a route that does not run, one that pauses
        /// once the run under way is done (a Pause, or a Send whose run has left), or whose next launch is
        /// not known yet.
        /// </summary>
        internal static bool TryGetNextLaunchUT(Route route, double nowUT, out double launchUT)
        {
            launchUT = double.NaN;
            if (route == null || !RouteStatusPolicy.GhostDriving(route.Status) || IsOnItsLastRun(route))
                return false;
            if (TryComputeSecondsToNextDispatchWindow(route, nowUT, out double seconds, out RouteWindowBasis basis, out _))
            {
                launchUT = nowUT + seconds;
                return true;
            }
            if (basis != RouteWindowBasis.FlatInterval)
                return false;
            GhostPlaybackLogic.LoopUnit? unit = ResolveLoopUnit(route, nowUT);
            if (!unit.HasValue)
                return false;
            double next = GhostPlaybackLogic.NextLoopLaunchUT(unit.Value, nowUT);
            if (double.IsNaN(next) || double.IsInfinity(next) || next < nowUT)
                return false;
            launchUT = next;
            return true;
        }

        /// <summary>Whether the route pauses once the run under way is done, so no launch follows it: the
        /// player pressed Pause with a run under way, or Send and its run has left. Pure.</summary>
        internal static bool IsOnItsLastRun(Route route)
            => route != null && route.PauseAfterCurrentCycle && (!route.SendOnceArmed || IsSendRunLaunched(route));

        // The search for the next ship ends there. A flight that seldom finds its stations is not timed to them at all
        // (MissionLoopUnitBuilder.DecideMoonsArrival).
        private const int MostWindowsLeftOut = 64;

        /// <summary>
        /// The next deliverable window of a re-aimed route: the smallest window
        /// <paramref name="window"/> whose LAUNCH is after now and that the residual modulo
        /// (anchor + N, D2/D3) admits. A re-aimed ship can leave the pad up to one turn of the
        /// launch body before its window (<paramref name="earlySeconds"/>), so the launch, not
        /// the window, is compared: past it the run is under way and the next window counts.
        /// The step is <c>unit.PhaseAnchorUT</c> / <c>unit.CadenceSeconds</c> (field-source pin,
        /// see <see cref="TryComputeSecondsToNextDispatchWindow(Route, double, out double, out RouteWindowBasis, out string)"/>). Pure.
        /// </summary>
        private static bool TryResolveNextReaimLaunch(
            Route route, in GhostPlaybackLogic.LoopUnit unit, long windowAnchor, double nowUT,
            out long window, out double launchUT, out double earlySeconds)
        {
            window = 0;
            launchUT = double.NaN;
            earlySeconds = 0.0;
            double anchorUT = unit.PhaseAnchorUT;
            double cadence = unit.CadenceSeconds;
            if (double.IsNaN(cadence) || cadence <= 0.0)
                return false;

            // A ship that starts at a moon leaves up to half a moon orbit to either side of the even step, one on
            // a path of its own up to a fifth of a window, and the further ships of a flight not quite on it, or
            // from later on.
            long k = Math.Max(0L, (long)Math.Floor((nowUT - anchorUT) / cadence)
                + (unit.MoonLaunch != null || unit.PathClock != null || unit.Ships != null ? 0 : 1));
            while (unit.Launches.LaunchUT(k) <= nowUT || !RouteLoopClock.HasShip(unit, k))
                k++;
            for (int i = 0; !RouteLoopClock.HasShip(unit, k) || (i < MostWindowsLeftOut && !RouteLoopClock.SendsShip(unit, k)); i++)
                k++;

            // Advance to the next DELIVERABLE window under the residual modulo. An unset
            // anchor (-1) means the next crossing adopts and delivers (D3): with several ships that is the dock
            // of one already on its way, else k stands as-is.
            int nResidual = RouteLoopClock.ResolveResidualCadence(
                RouteWindowBasis.ReaimWindows, route.CadenceMultiplier);
            if (nResidual > 1 && windowAnchor < 0)
                windowAnchor = AnchorToCome(route, unit);
            if (nResidual > 1 && windowAnchor >= 0)
            {
                long m = (k - windowAnchor) % nResidual;
                if (m < 0)
                    m += nResidual;
                if (m != 0)
                    k += nResidual - m;
                for (int i = 0; !RouteLoopClock.HasShip(unit, k) || (i < MostWindowsLeftOut && !RouteLoopClock.SendsShip(unit, k)); i++)
                    k += nResidual;
            }

            window = k;
            launchUT = unit.Launches.LaunchUT(k);
            GhostPlaybackLogic.LoopUnit ship = RouteLoopClock.UnitOfLaunch(unit, k, out long own);
            earlySeconds = ship.MoonLaunch != null
                ? ship.MoonLaunch.WindowAt(own).WaitSeconds : ship.PhaseAnchorForCycle(own) + own * ship.CadenceSeconds - launchUT;
            return launchUT > nowUT;
        }

        /// <summary>
        /// The unit a route's row describes. One that does not run is never built for its row: it shows the unit
        /// it last ran on or was looked at with when it was paused, trimmed or loaded
        /// (<c>RouteStaySwitch.SwitchIdle</c>). Null when there is none.
        /// </summary>
        private static GhostPlaybackLogic.LoopUnit? UnitOfItsRow(Route route, double nowUT)
            => RouteStatusPolicy.GhostDriving(route.Status) ? ResolveLoopUnit(route, nowUT) : route.CachedLoopUnit;

        /// <summary>
        /// The time between two runs of a route, paused or not, on the average and at the longest
        /// (<see cref="LaunchTimings.TryGetGaps"/>). It resolves no launch of its own, so a look at the
        /// route's row never settles a launch early. False with no launch windows. Read-only.
        /// </summary>
        internal static bool TryGetRunGaps(Route route, double nowUT, out double typicalSeconds, out double longestSeconds)
        {
            typicalSeconds = longestSeconds = double.NaN;
            if (route == null)
                return false;
            GhostPlaybackLogic.LoopUnit? unit = UnitOfItsRow(route, nowUT);
            return unit.HasValue
                && TryGetRunGaps(unit.Value, route.CadenceMultiplier, out typicalSeconds, out longestSeconds);
        }

        /// <summary>Whether the route sends no ship at a window that would miss a station of its flight, so its launches are
        /// farther apart than its windows. Read-only.</summary>
        internal static bool WaitsForItsStations(Route route, double nowUT)
            => route != null && UnitOfItsRow(route, nowUT)?.ReaimPlan?.SkipsMissedStations == true;

        /// <summary>The same for a route with multiplier <paramref name="cadenceMultiplier"/> on
        /// <paramref name="unit"/>: a multiplier the launches do not hold yet
        /// (<see cref="RouteLoopClock.ResolveResidualCadence"/>) skips windows. NaN when false. Pure.</summary>
        internal static bool TryGetRunGaps(
            in GhostPlaybackLogic.LoopUnit unit, int cadenceMultiplier, out double typicalSeconds, out double longestSeconds)
        {
            if (!unit.Launches.TryGetGaps(out typicalSeconds, out longestSeconds))
            {
                typicalSeconds = longestSeconds = double.NaN;
                return false;
            }
            int every = Math.Max(1, RouteLoopClock.ResolveResidualCadence(
                RouteLoopClock.DeriveWindowBasis(unit), cadenceMultiplier));
            if (every > 1 && unit.ReaimPlan?.SkipsMissedStations == true)
            {
                // Some of the launches it would take are left out, and those between are not all sent.
                unit.Launches.CountSent(every, out typicalSeconds, out longestSeconds);
                return true;
            }
            typicalSeconds *= every;
            longestSeconds *= every;
            return true;
        }

        /// <summary>
        /// The seconds from the next launch to its dock: the route's run length plus the
        /// extra (or minus the dropped) coast laps of that launch,
        /// or, to another planet, what that launch's own clock says. The plain run length for every other route and
        /// before a launch is scheduled. Read-only.
        /// </summary>
        internal static double NextRunTransitSeconds(Route route, double nowUT)
        {
            if (route == null)
                return 0.0;
            if (!RouteStatusPolicy.GhostDriving(route.Status))
                return route.RunSeconds;
            GhostPlaybackLogic.LoopUnit? unit = ResolveLoopUnit(route, nowUT);
            long windowAnchor = -1;
            if (unit.HasValue)
                unit = CountdownClock(route, unit.Value, nowUT, out windowAnchor);
            if (unit.HasValue && RouteLoopClock.DeriveWindowBasis(unit.Value) == RouteWindowBasis.ReaimWindows
                && TryResolveNextReaimLaunch(route, unit.Value, windowAnchor, nowUT,
                    out long window, out double launchUT, out double earlySeconds))
            {
                GhostPlaybackLogic.LoopUnit ship = RouteLoopClock.UnitOfLaunch(unit.Value, window, out long own);
                // Its own clock says when it docks: the laps cut from a parking orbit, the waits on the way and at the target,
                // the early launch and the window's own path are all in it.
                double dockUT = route.RecordedDockUT > 0.0 ? Math.Min(route.RecordedDockUT, ship.SpanEndUT) : ship.SpanEndUT;
                return GhostPlaybackLogic.TryResolveLiveUTOfLaunch(ship, own, dockUT, out double liveDockUT) && liveDockUT > launchUT
                    ? liveDockUT - launchUT : route.RunSeconds + earlySeconds;
            }
            return unit.HasValue ? route.RunSeconds + unit.Value.Launches.NextExtraSeconds(nowUT) : route.RunSeconds;
        }

        /// <summary>
        /// Why <see cref="ResolveLoopUnit"/> rebuilds a route's cached loop unit, or null for a
        /// cache hit: <c>first-build</c> (never primed), <c>builder-inputs-changed</c>,
        /// <c>tree-topology-changed</c>, or <c>station-readings-reset</c> (a load cleared the
        /// station readings the last build left for the route's station gate). Pure.
        /// </summary>
        internal static string DecideLoopUnitRebuildReason(
            bool cachePrimed, bool builderKeyHolds, bool topologyKeyHolds, bool stationReadingsHold)
        {
            if (!cachePrimed)
                return "first-build";
            if (!builderKeyHolds)
                return "builder-inputs-changed";
            if (!topologyKeyHolds)
                return "tree-topology-changed";
            if (!stationReadingsHold)
                return "station-readings-reset";
            return null;
        }

        /// <summary>
        /// Resolves the route's backing-mission loop unit for this tick. Routes
        /// through the <see cref="LoopUnitResolverForTesting"/> seam when set;
        /// otherwise builds it from live KSP state via the first-class Missions
        /// entry point (<c>MissionLoopUnitBuilder.TryBuildLoopUnitForSelection</c>,
        /// M-MIS-11 item 1 - the same pipeline the host push seams'
        /// <c>Build</c> runs for a one-element list) over the SAME
        /// <c>RecordingStore.CommittedRecordings</c> / <c>CommittedTrees</c>
        /// snapshot, so member indices align. It also passes the IDENTICAL
        /// phase-lock seams the render path uses
        /// (<c>FlightGlobalsBodyInfo.Instance</c> +
        /// <see cref="ParsekSettings.LandingBodyAlignmentMode"/>) so the delivery
        /// clock's <c>CadenceSeconds</c> / <c>PhaseAnchorUT</c> match the rendered
        /// ghost's exactly (DEL-1): a supported looping mission snaps its phase
        /// anchor to the next faithful launch window, and an unsupported config
        /// (cross-parent / rendezvous / no constraint — or, in xUnit, an empty
        /// <c>FlightGlobals</c>) degrades to no phase-lock, byte-identical to the
        /// pre-DEL-1 <c>bodyInfo:null</c> path. For a v0 same-body route this is the
        /// faithful (non-re-aimed) loop. Returns null when no unit owns the route's
        /// members this tick.
        ///
        /// <para><b>(M-MIS-11 item 1) Signature-gated cache.</b> The full builder
        /// pipeline used to re-run on EVERY orchestrator tick and again per
        /// Logistics-window countdown call. The built unit is now cached on the
        /// route (runtime-only fields, <c>RouteCodec</c> untouched) and reused
        /// while BOTH cache keys hold: the one-element
        /// <c>MissionLoopUnitBuilder.BuildSignature</c> (the SAME change-detection
        /// signature every scene render driver uses, covering the mission fields,
        /// tree counts, committed-list identity, auto-loop setting, body-geometry
        /// + station-anchor digests, and rotation mode) and the M-MIS-9
        /// <c>RouteBackingMission.ComputeTopologySignature</c> of the backing tree
        /// (id-level rolling hashes that catch count-neutral tree mutations the
        /// builder signature's counts miss). Any input drift the old
        /// rebuild-every-tick code would have picked up moves one of the two keys
        /// and forces a rebuild; a cached NULL outcome (builder yielded no unit)
        /// is reused the same way. Rebuilds log Verbose with the change reason;
        /// steady-state hits log nothing.</para>
        /// </summary>
        internal static GhostPlaybackLogic.LoopUnit? ResolveLoopUnit(Route route, double currentUT)
        {
            var resolver = LoopUnitResolverForTesting;
            if (resolver != null)
                return resolver(route, currentUT);

            // Live build. Construct the route's backing Mission (cheap: the
            // M-MIS-9 auto-exclude derivation inside is already signature-gated),
            // then resolve the unit through the signature-gated cache below. The
            // build gates on Mission.LoopPlayback (set by BuildMission).
            Mission mission = RouteBackingMission.BuildMission(route, currentUT);
            if (mission == null)
                return null;

            // [ERS-exempt] member-index alignment with the engine. MissionLoopUnitBuilder
            // returns LoopUnit member indices keyed to the RAW
            // RecordingStore.CommittedRecordings list (the engine's alignment
            // contract). The host push seams (ParsekFlight / ParsekKSC /
            // ParsekTrackingStation DriveMissionLoopUnits — all already allowlisted)
            // build the rendered LoopUnitSet off this SAME raw list; the orchestrator
            // MUST source the identical committed snapshot so its clock-unit member
            // indices match the rendered ones (plan "Highest Residual Risks" #2). A
            // supersede-aware ERS filter would re-index the list and silently point
            // the loop clock at the wrong recording. No ledger read here.
            var committed = RecordingStore.CommittedRecordings;
            var trees = RecordingStore.CommittedTrees;
            double autoLoopIntervalSeconds = ParsekSettings.Current?.autoLoopIntervalSeconds
                                             ?? LoopTiming.DefaultLoopIntervalSeconds;

            // DEL-1: pass the SAME phase-lock seams every render seam uses
            // (ParsekFlight / ParsekKSC / ParsekTrackingStation DriveMissionLoopUnits)
            // so the delivery clock phase-locks to the IDENTICAL CadenceSeconds /
            // PhaseAnchorUT the ghost renders on. FlightGlobalsBodyInfo.Instance is a
            // non-null static singleton; in xUnit (empty FlightGlobals) it degrades to
            // no phase-lock, byte-identical to the pre-DEL-1 bodyInfo:null path, so
            // tests on the LoopUnitResolverForTesting seam are unaffected.
            IBodyInfo bodyInfo = LoopUnitBodyInfoForTesting ?? FlightGlobalsBodyInfo.Instance;
            TransitedBodyRotationMode tbrMode = ParsekSettings.LandingBodyAlignmentMode;
            // Force-faithful knob (harness-only since the 2026-08-27 settings simplification;
            // set via the M-A2 command seam): read and folded into builderSignature below, so a
            // flipped value invalidates THIS route's cached loop unit too and the delivery clock
            // keeps matching the render seams' schedule.
            bool forceFaithful = ParsekSettings.Current?.forceFaithfulLoopPlayback ?? false;

            // (M-MIS-11 item 1) Cache keys. The builder signature is the SAME
            // sanctioned change-detection fold the render drivers gate their
            // per-frame Build on; the topology signature is the SAME M-MIS-9
            // scheme BuildMission's auto-exclude cache uses (id-level hashes
            // covering count-neutral tree mutations the builder signature's
            // count folds miss). Computing both per tick is the render seams'
            // established per-frame cost; the FULL builder pipeline only runs on
            // a key change.
            var missionList = new List<Mission> { mission };
            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            string builderSignature = MissionLoopUnitBuilder.BuildSignature(
                missionList, trees, committed, autoLoopIntervalSeconds, bodyInfo, tbrMode, forceFaithful,
                supersedes, EffectiveState.CurrentSupersedeStateVersion());
            string topologySignature = RouteBackingMission.ComputeTopologySignature(
                RouteTreeGuard.FindCommittedTree(route.BackingMissionTreeId));

            bool cachePrimed = route.LoopUnitBuilderSignature != null;
            bool builderKeyHolds = cachePrimed && string.Equals(
                builderSignature, route.LoopUnitBuilderSignature, StringComparison.Ordinal);
            bool topologyKeyHolds = cachePrimed && string.Equals(
                topologySignature, route.LoopUnitTopologySignature, StringComparison.Ordinal);
            // The build reads the station of a looped station dock and keeps that reading for the
            // route's station gate (StationLoopCancel, RouteStationOrbitGate). A load clears the
            // readings but keeps the route and this cache, so a hit after a load would leave the
            // gate with no reading (not held) until some other build read the station: rebuild
            // once per load instead (fable review E4).
            int readingsEpoch = StationLoopCancel.ReadingsEpoch;
            bool readingsHold = cachePrimed && route.LoopUnitStationReadingsEpoch == readingsEpoch;
            string rebuildReason = DecideLoopUnitRebuildReason(cachePrimed, builderKeyHolds, topologyKeyHolds, readingsHold);
            if (rebuildReason == null)
                return route.CachedLoopUnit; // steady-state hit: no build, no log

            // Suppress the pure-derivation diagnostic logs the builder pipeline emits
            // (BuildMissionStructure / BuildComposition / ExtractConstraints / Solve /
            // ReaimDiag / MissionLoopUnit / PhaseLock). This resolver runs on EVERY delivery-clock
            // tick (the loop-route run queue) and every Logistics-window OnGUI frame
            // (ComputeRouteLegibility -> TryComputeSecondsToNextDockCrossing); the
            // signature cache above collapses steady-state calls, but a genuinely
            // changing input set (e.g. an in-progress tree gaining recordings) can
            // still rebuild often, so an un-suppressed build would flood the log
            // with a near-static verdict. The LoopUnit computed is byte-identical -
            // only the diagnostic output is gated (mirrors MissionsWindowUI's
            // display-mirror build). These flags gate Verbose/Info plus two
            // pre-existing MissionPeriodicity diagnostic Warns (degenerate-period
            // filter; over-constrained Tier-1 residual); the MissionLoopUnitBuilder
            // owner/member collision Warns stay un-gated. Silencing the
            // MissionPeriodicity Warns here is intentional - at Warn they ignore
            // verbose-off and would flood, and the signature-gated render build
            // (DriveMissionLoopUnits) plus the Missions window still surface them
            // un-suppressed for the same config.
            bool prevStructSuppress = MissionStructureBuilder.SuppressLogging;
            bool prevCompSuppress = MissionCompositionBuilder.SuppressLogging;
            bool prevPeriodicitySuppress = MissionPeriodicity.SuppressLogging;
            bool prevLoopSuppress = MissionLoopUnitBuilder.SuppressLogging;
            // M-MIS-8 parity with the UI display-mirror build: a synthesized backing mission
            // never carries dock links today, but gate the fifth pipeline flag anyway so a
            // future linked selection cannot flood this per-tick path.
            bool prevCrossTreeSuppress = MissionCrossTreeDock.SuppressLogging;
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            MissionCrossTreeDock.SuppressLogging = true;
            bool built;
            GhostPlaybackLogic.LoopUnit unit;
            try
            {
                built = MissionLoopUnitBuilder.TryBuildFlightForSelection(
                    mission, trees, committed, autoLoopIntervalSeconds, bodyInfo, tbrMode, forceFaithful,
                    out unit, supersedes);
            }
            finally
            {
                MissionStructureBuilder.SuppressLogging = prevStructSuppress;
                MissionCompositionBuilder.SuppressLogging = prevCompSuppress;
                MissionPeriodicity.SuppressLogging = prevPeriodicitySuppress;
                MissionLoopUnitBuilder.SuppressLogging = prevLoopSuppress;
                MissionCrossTreeDock.SuppressLogging = prevCrossTreeSuppress;
            }

            bool stationMoved = RouteStationOrbitGate.TryGetStationHold(route, mission.Id, out string moved);
            GhostPlaybackLogic.LoopUnit? shaped = stationMoved ? route.CachedLoopUnit : built ? unit : (GhostPlaybackLogic.LoopUnit?)null;
            string inputs = shaped.HasValue
                ? InputsInPlace(missionList, shaped.Value, trees, committed, autoLoopIntervalSeconds, tbrMode, forceFaithful, supersedes) + "|" + topologySignature
                : null;
            if (stationMoved && KeepsClockInPlace(route.CachedLoopUnit, route.LoopUnitInputsInPlace, inputs))
            {
                unit = route.CachedLoopUnit.Value;
                built = true;
                ParsekLog.VerboseRateLimited(Tag, "loop-unit-station-moved-" + route.Id,
                    $"ResolveLoopUnit: route {ShortIdForLog(route)} keeps the clock it had: {moved} " +
                    $"at ut={currentUT.ToString("R", IC)}");
            }
            else
                route.LoopUnitInputsInPlace = stationMoved ? null : inputs;
            route.CachedLoopUnit = built ? unit : (GhostPlaybackLogic.LoopUnit?)null;
            route.LoopUnitBuilderSignature = builderSignature;
            route.LoopUnitTopologySignature = topologySignature;
            route.LoopUnitStationReadingsEpoch = readingsEpoch;
            // Rate-limited per route+reason: a quantization-boundary thrash (loaded
            // anchor under thrust straddling the 1s period floor) rebuilds with a
            // constant reason on every Tick and Logistics-window OnGUI frame; the
            // reason in the key keeps distinct transitions individually visible.
            ParsekLog.VerboseRateLimited(Tag,
                "loop-unit-cache-rebuild-" + route.Id + "-" + rebuildReason,
                $"ResolveLoopUnit: route {ShortIdForLog(route)} loop-unit cache rebuilt " +
                $"reason={rebuildReason} built={(built ? "1" : "0")} " +
                $"tree={route.BackingMissionTreeId ?? "<null>"} at ut={currentUT.ToString("R", IC)}");
            return route.CachedLoopUnit;
        }

        /// <summary>
        /// While a station of a route to another planet is off its orbit the route holds, and the loop built then
        /// is timed without that station: without the start station every window's path is another, its docks up
        /// to a month earlier, and a dock still ahead would read as passed and its run as lost. So the route
        /// keeps the clock it had, whatever else shaped it being the same, until the station is back. Pure.
        /// </summary>
        internal static bool KeepsClockInPlace(GhostPlaybackLogic.LoopUnit? cached, string inputsInPlace, string inputs)
            => cached.HasValue && cached.Value.FliesAimedOrbits && inputsInPlace != null
                && string.Equals(inputsInPlace, inputs, StringComparison.Ordinal);

        /// <summary>
        /// What the clock of <paramref name="unit"/> was built from, apart from where the stations and planets are and
        /// from two things that change without changing it: "every N loops" (it only picks among the launches of a flight
        /// between planets) and flights committed since, which stand behind the unit's own rows in the list.
        /// </summary>
        private static string InputsInPlace(
            List<Mission> missionList, GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed, double autoLoopIntervalSeconds, TransitedBodyRotationMode rotationMode,
            bool forceFaithful, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            Mission mission = missionList[0];
            int rows = unit.OwnerIndex + 1;
            for (int i = 0; unit.MemberIndices != null && i < unit.MemberIndices.Length; i++)
                rows = Math.Max(rows, unit.MemberIndices[i] + 1);
            var upToTheUnit = new List<Recording>(rows);
            for (int i = 0; i < rows && i < committed.Count; i++)
                upToTheUnit.Add(committed[i]);
            double interval = mission.LoopIntervalSeconds;
            mission.LoopIntervalSeconds = 0.0;
            try
            {
                return MissionLoopUnitBuilder.BuildSignature(
                    missionList, trees, upToTheUnit, autoLoopIntervalSeconds, null, rotationMode, forceFaithful,
                    supersedes, EffectiveState.CurrentSupersedeStateVersion());
            }
            finally
            {
                mission.LoopIntervalSeconds = interval;
            }
        }
    }
}
