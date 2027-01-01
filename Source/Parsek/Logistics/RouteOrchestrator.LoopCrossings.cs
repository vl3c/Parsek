using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    // The loop-route tick: single-stop and multi-stop crossing detection, the dock-stop cap, dispatch-window basis transitions and the multi-stop window emit.
    internal static partial class RouteOrchestrator
    {
        /// <summary>
        /// The rate-limit / on-change keys of the per-tick loop-route lines, composed once per
        /// route id (<see cref="ParsekLog.ComposeKey"/>), so the common path of a tick (one
        /// tick per frame under warp) builds no key string per route. Derived from the id alone,
        /// so an entry never goes stale; a null id keys like the "prefix" + null concatenation
        /// it replaces. The lines themselves pass the values they format as a tuple to a lambda
        /// that captures nothing (ParsekLog's state-passing overloads), so a tick whose line
        /// does not emit allocates neither a closure nor a delegate.
        /// </summary>
        private sealed class LoopRouteLogKeys
        {
            internal readonly string SkipStatus;
            internal readonly string ClockArgs;
            internal readonly string NonCross;
            internal readonly string NonCrossMulti;
            // The backing mission id the station hold observation reads, kept so a tick
            // allocates no id string.
            internal readonly string BackingMissionId;

            internal LoopRouteLogKeys(string routeId, string backingMissionId)
            {
                BackingMissionId = backingMissionId;
                SkipStatus = ParsekLog.ComposeKey(Tag, "loop-skip-status-" + routeId);
                ClockArgs = ParsekLog.ComposeKey(Tag, "route-loop-clock-args-" + routeId);
                NonCross = ParsekLog.ComposeKey(Tag, "loop-noncross-" + routeId);
                NonCrossMulti = ParsekLog.ComposeKey(Tag, "loop-noncross-multi-" + routeId);
            }
        }

        // Keyed on the route id (process lifetime: an id's keys never change meaning).
        private static readonly Dictionary<string, LoopRouteLogKeys> loopRouteLogKeys =
            new Dictionary<string, LoopRouteLogKeys>(StringComparer.Ordinal);

        private static LoopRouteLogKeys LogKeysFor(Route route)
        {
            string id = route.Id ?? string.Empty;
            if (!loopRouteLogKeys.TryGetValue(id, out LoopRouteLogKeys keys))
            {
                keys = new LoopRouteLogKeys(id, RouteBackingMission.MissionIdFor(route));
                loopRouteLogKeys[id] = keys;
            }
            return keys;
        }

        /// <summary>
        /// One loop route's state for one tick of the run queue
        /// (docs/dev/done/plans/plan-route-warp-catch-up.md 4.3): the unit resolved once at the
        /// tick, the basis and residual cadence derived from it, the route's place in the tick
        /// order (the tie-break of two windows at one instant) and the window it owes next.
        /// Instances are pooled by the tick (one per loop route), so a tick allocates none on
        /// the common path.
        /// </summary>
        private sealed class LoopRouteRun
        {
            internal Route Route;
            internal GhostPlaybackLogic.LoopUnit Unit;
            internal RouteWindowBasis Basis;
            internal int NResidual;
            internal int Order;
            internal double LoopUT;
            internal long CycleIndex;
            internal bool IsInInterCycleTail;
            /// <summary>The UT <see cref="Unit"/> is read at: the tick, or the end of the earlier run while
            /// a hand-over is not settled (<see cref="CursorClock"/>).</summary>
            internal double ClockUT;
            internal bool HasWindow;
            internal OwedWindow Window;
            internal int Flown;
            /// <summary>The launch the queue checks next (<see cref="CheckLaunch"/>).</summary>
            internal bool HasLaunch;
            internal long LaunchCycle;
            internal double LaunchUT;
            // The vessels the route delivers to and takes from, read once per tick when asked for.
            internal HashSet<uint> DeliveryVessels;
            internal HashSet<uint> SourceVessels;
            /// <summary>The run whose dock is flown stayed home, and a ship after it has left since.</summary>
            internal bool LaterShipLeft;
            /// <summary>The window waits for a ship that is due back (<see cref="WaitsForAReturn"/>).</summary>
            internal bool Waits;
            // Whether an end is held at all in this tick; null until asked.
            internal bool? MayWaitForAReturn;

            internal void Clear()
            {
                Waits = false;
                MayWaitForAReturn = null;
                HasLaunch = false;
                DeliveryVessels = null;
                SourceVessels = null;
                Route = null;
                Unit = default(GhostPlaybackLogic.LoopUnit);
                HasWindow = false;
                Window = default(OwedWindow);
                Flown = 0;
            }
        }

        /// <summary>What flying one owed window did (the queue's counters and its summary).</summary>
        private enum WindowOutcome
        {
            /// <summary>The window ran: a single-stop run fired, or a multi-stop window fired.</summary>
            Flown,
            /// <summary>The run was held by a gate (no dispatch, no debit, no delivery).</summary>
            Held,
            /// <summary>The residual cadence skipped the window (D4), or no ship flies it
            /// (<see cref="FliesLaunch"/>): the cursor moved, nothing else.</summary>
            ModuloSkipped,
            /// <summary>The event-log replay backstop found the run already logged.</summary>
            Replay,
        }

        /// <summary>
        /// Per-tick loop-route preparation (plan Phase 4, warp catch-up 4.3 step 1): the status
        /// gate, the unit (resolved once per tick, as before), the station hold observation,
        /// the clock-args line, the basis-flip re-baseline and the pending cursor seed. Fills
        /// <paramref name="run"/> and returns true when the route takes part in this tick's run
        /// queue; false when it is not ghost-driving, has no unit, or its clock has not started.
        ///
        /// <para>The legacy Dispatch / InTransit / InTransitComplete state machine and the
        /// <c>PendingDeliveryUT</c> fire gate are NEVER reached for a loop route: the owed
        /// windows and the cursors own the dispatch phase (design 0.5 decision b).</para>
        /// </summary>
        private static bool PrepareLoopRoute(
            Route route, double currentUT, int order, LoopRouteRun run, IRouteRuntimeEnvironment env, ref int skipped)
        {
            // Status gate: only ghost-driving routes run the loop clock. Paused /
            // EndpointLost / MissingSourceRecording / SourceChanged render no
            // ghost and dispatch nothing (RouteStatusPolicy.GhostDriving false).
            LoopRouteLogKeys logKeys = LogKeysFor(route);
            if (!RouteStatusPolicy.GhostDriving(route.Status))
            {
                skipped++;
                // A route that does not run announces no station hold; when it runs again its
                // first observation seeds without a message.
                StationLoopCancel.ForgetRouteHold(route.Id);
                ForgetNoLoopUnit(route);
                ForgetReturnWait(route);
                // A paused route takes this branch every tick: the message is built only
                // when the line emits.
                ParsekLog.VerboseRateLimitedComposed(Tag, logKeys.SkipStatus, route,
                    r => $"LoopRoute: route {ShortIdForLog(r)} status={r.Status} " +
                    "not ghost-driving — skipped", 5.0);
                return false;
            }

            // Resolve the backing-mission loop unit (test seam or live build).
            AdoptOpenRun(route);
            GhostPlaybackLogic.LoopUnit? unitOpt = ResolveLoopUnit(route, currentUT);
            if (!unitOpt.HasValue)
            {
                skipped++;
                NoteNoLoopUnit(route, currentUT);
                ParsekLog.VerboseRateLimited(Tag, "loop-skip-nounit-" + route.Id,
                    $"LoopRoute: route {ShortIdForLog(route)} no resolvable loop unit — skipped", 5.0);
                return false;
            }
            if (SettleHandOver(route, unitOpt.Value, currentUT))
                unitOpt = ResolveLoopUnit(route, currentUT) ?? unitOpt;
            if (CountFurtherShips(route, unitOpt.Value, currentUT))
                unitOpt = ResolveLoopUnit(route, currentUT) ?? unitOpt;
            GhostPlaybackLogic.LoopUnit unit = CursorClock(unitOpt.Value, currentUT, out double clockUT);
            bool handingOver = unitOpt.Value.EarlierRun != null;
            // A tour finds its launches a few at a time, and the part found so far may lack launches before now. Cursors
            // counted on another list would pay for runs that never flew, so they wait and owe what came due meanwhile.
            if (!handingOver && WaitsForItsLaunches(route, unit, clockUT))
            {
                skipped++;
                ParsekLog.VerboseRateLimited(Tag, "loop-launches-searched-" + route.Id,
                    $"LoopRoute: route {ShortIdForLog(route)} its launches are still being worked out, " +
                    $"lastObserved={route.LastObservedLoopCycleIndex.ToString(IC)} stays - nothing is paid until then", 5.0);
                return false;
            }

            // W1 landings PR M: a looped landing whose arrival hold did not fit its cadence now
            // flies every k-th window. Cursors counted on another clock (a route saved before the
            // reserve, or a unit whose reserve changed) are carried to this one before anything
            // reads them, so the route neither stalls nor owes a window twice. Cursors with no
            // stamp on a lattice unit (a 1.0.5 save) are clamped into this clock's current
            // cycle here too, before the basis transition and the crossing read them.
            // Cursors of an earlier clock being finished already count it, and stay unstamped: a stamp
            // would name that clock as today's to a load on the way.
            if (handingOver)
                ClampCursorsOntoEarlierClock(route, unit, clockUT);
            else
            {
                // A route of 1.0.5 that takes today's clock as it is has no run of 1.0.6 to finish. The launches of a flight
                // past several planets are told apart by the date itself.
                bool of105 = !route.CountsTodaysLaunches && !double.IsNaN(route.TrueWindowsFromUT);
                ReconcileCursorClock(route, unit, clockUT, ClockChangeUT(route, unit, clockUT, env));
                if (route.HasBackingClock || route.CountsTodaysLaunches)
                {
                    if (of105 && !unit.DrawsEachLaunch)
                        route.LoopRules107FromUT = route.LoopAnchorUT;
                    route.SettleOnTodaysTiming();
                }
            }

            // The resolve just read the backing mission's station (on a rebuild): one screen
            // message when the route enters or leaves its station hold (RouteStationOrbitGate).
            RouteStationOrbitGate.ObserveHold(route, logKeys.BackingMissionId);

            // WHICH CLOCK THE DELIVERY SIDE ACTUALLY RAN. Change-based, so a v0
            // same-body route prints one `arrivalHoldSeconds=0 ...` line per route per
            // session and a hold-carrying one re-prints only when the args themselves
            // move. The change key is the cheap half (a constant on the common path);
            // the message is built only when the line emits. It exists because the two
            // clocks USED to differ silently (ROUTE-DELIVERY-CLOCK-OMITS-THE-HOLD-ARGS)
            // and nothing in the log said so.
            ParsekLog.VerboseOnChangeComposed(Tag,
                logKeys.ClockArgs,
                RouteLoopClock.HoldArgsChangeKey(unit),
                (route, unit),
                st => "LoopRoute clock args: route=" + ShortIdForLog(st.route)
                    + " unit=" + st.unit.OwnerIndex.ToString(IC)
                    + " schedule=" + (st.unit.Launches.IsListed ? "1" : "0")
                    + " loiterCuts=" + (st.unit.LoiterCuts != null ? st.unit.LoiterCuts.Count.ToString(IC) : "0")
                    + " " + RouteLoopClock.DescribeHoldArgs(st.unit));

            // Span-clock state at the tick (the basis transition re-baselines against it).
            bool ok = RouteLoopClock.TryGetRouteLoopState(
                unit, clockUT, out double loopUT, out long cycleIndex, out bool isInInterCycleTail);
            if (!ok)
            {
                // Before the phase anchor, or a degenerate span: no cycle yet. Before the
                // anchor is not a cursor reset (Appendix B): every cycle from 0 is really
                // owed. A degenerate span (a unit with no length) runs nothing, like a
                // missing unit, so it takes the same grace rule: a long stretch of it owes
                // no backlog when the span recovers.
                if (IsDegenerateLoopSpan(unit))
                    NoteNoLoopUnit(route, currentUT);
                else
                {
                    ForgetNoLoopUnit(route);
                    SettleLaunchChecks(route, unit, clockUT);
                    // With nothing flown there is no index to carry over: a basis change seen only after a
                    // jump past the first run would drop that run.
                    if (HasNoConsumedCursor(route))
                        route.ReaimWindowBasisEngaged =
                            RouteLoopClock.DeriveWindowBasis(unit) == RouteWindowBasis.ReaimWindows;
                }
                skipped++;
                ParsekLog.VerboseRateLimited(Tag, "loop-clock-early-" + route.Id,
                    $"LoopRoute: route {ShortIdForLog(route)} clock pre-anchor/degenerate — skipped " +
                    RouteLoopClock.DescribeState(unit, currentUT, loopUT, cycleIndex,
                        isInInterCycleTail, route.RecordedDockUT, route.LastObservedLoopCycleIndex),
                    5.0);
                return false;
            }

            ForgetNoLoopUnit(route);

            // M5 (D1/D6): derive the route-side window basis once per tick from
            // the resolved unit and run the basis-flip transition evaluator
            // BEFORE any window is flown - a build-level flip re-baselines
            // the cycle cursors between the flat and window index spaces
            // (Engage: the review-C6 permanent-silent-skip guard; Decline: the
            // mis-fire guard). Behaviorally inert for flat routes (basis
            // FlatInterval + marker false = steady-state None; no field writes,
            // no logs).
            RouteWindowBasis basis = RouteLoopClock.DeriveWindowBasis(unit);
            double changedUT = handingOver ? clockUT : ClockChangeUT(route, unit, clockUT, env);
            // A seed asked for earlier owes nothing before now, whatever changes the clock today.
            bool seedWasPending = route.CursorSeedPending;
            double changedLoopUT = loopUT;
            long changedCycle = cycleIndex;
            if (changedUT < clockUT)
                RouteLoopClock.TryGetRouteLoopState(unit, changedUT, out changedLoopUT, out changedCycle, out _);
            if (ApplyWindowBasisTransition(route, basis, changedLoopUT, changedCycle, changedUT, unit)
                    != WindowBasisTransitionKind.None && changedUT < clockUT && !seedWasPending)
                route.CursorSeedFromUT = changedUT;

            // Warp catch-up (plan 4.2): a reset that kept the anchor (a cadence change, a
            // rewind not restored, a basis flip, a recovery, a long stretch with no unit)
            // asked for a seed; the first tick with a unit applies it, after the basis
            // transition so a flip's request is served in the same tick. Where the change that
            // asked owes the windows after it, those are flown at any warp.
            SeedPendingCursors(route, unit, double.IsNaN(route.CursorSeedFromUT)
                ? clockUT : Math.Min(clockUT, route.CursorSeedFromUT));

            run.Route = route;
            run.Unit = unit;
            run.ClockUT = clockUT;
            run.Basis = basis;
            // M5 (D2): the residual cadence modulo - live only when > 1, which
            // is only possible under the ReaimWindows basis (flat: N is fully
            // consumed by the flat cadence DispatchInterval = N x span;
            // zero-drift: N is fully consumed Missions-side by the schedule's
            // minSpacing throttle, sIdx indexes the THROTTLED launch list).
            run.NResidual = RouteLoopClock.ResolveResidualCadence(basis, route.CadenceMultiplier);
            run.Order = order;
            run.LoopUT = loopUT;
            run.CycleIndex = cycleIndex;
            run.IsInInterCycleTail = isInInterCycleTail;
            run.HasWindow = false;
            PrepareLaunchChecks(run);
            return true;
        }

        /// <summary>
        /// True when the unit's span has no length (or is not finite): its clock never
        /// resolves, whatever the UT. Pure.
        /// </summary>
        internal static bool IsDegenerateLoopSpan(GhostPlaybackLogic.LoopUnit unit)
        {
            double span = unit.SpanEndUT - unit.SpanStartUT;
            return double.IsNaN(span) || double.IsInfinity(span) || span <= 0.0;
        }

        /// <summary>
        /// The route owes no window at this tick: the per-route, per-tick common path (one
        /// tick per frame under warp), so the message is built only when the line emits.
        /// </summary>
        private static void LogNoOwedWindow(LoopRouteRun run, double currentUT)
        {
            Route route = run.Route;
            if (route.Stops != null && route.Stops.Count > 1)
            {
                ParsekLog.VerboseRateLimitedComposed(Tag, LogKeysFor(route).NonCrossMulti,
                    (route, run.LoopUT, run.CycleIndex, currentUT),
                    st => $"LoopRoute(multi): route {ShortIdForLog(st.route)} stops={st.route.Stops.Count.ToString(IC)} " +
                    $"no due window — loopUT={st.LoopUT.ToString("R", IC)} " +
                    $"cycleIdx={st.CycleIndex.ToString(IC)} " +
                    $"lastObserved={st.route.LastObservedLoopCycleIndex.ToString(IC)} " +
                    $"at ut={st.currentUT.ToString("R", IC)}",
                    5.0);
                return;
            }
            // dockCycleIdx is the cycle whose dock instant most recently passed (the
            // harness lanes read it on this line, V18T).
            long dockCycleIndex = run.Unit.Ships != null
                ? RouteLoopClock.DockCycleIndexAt(run.Unit, route.RecordedDockUT, run.ClockUT)
                : RouteLoopClock.ComputeDockCycleIndex(run.LoopUT, run.CycleIndex, route.RecordedDockUT);
            ParsekLog.VerboseRateLimitedComposed(Tag, LogKeysFor(route).NonCross,
                (route, run.Unit, currentUT, run.LoopUT, run.CycleIndex, run.IsInInterCycleTail, dockCycleIndex),
                st => $"LoopRoute: route {ShortIdForLog(st.route)} no dock crossing " +
                $"(dockCycleIdx={st.dockCycleIndex.ToString(IC)}) — " +
                RouteLoopClock.DescribeState(st.Unit, st.currentUT, st.LoopUT, st.CycleIndex,
                    st.IsInInterCycleTail, st.route.RecordedDockUT, st.route.LastObservedLoopCycleIndex),
                5.0);
        }

        /// <summary>
        /// Flies one owed window of a SINGLE-STOP loop route (plan 4.3 step 2): the run of
        /// cycle <c>window.Cycle</c>, checked at the window's instant (eligibility, the hold),
        /// its rows written at the tick (<paramref name="currentUT"/>, so the rewind retire, the
        /// replay backstop and the chain-tip cargo match keep reading the write time) and
        /// stamped with the instant as <c>runUT</c> by the caller. The cursor
        /// <c>LastObservedLoopCycleIndex</c> moves to the window's cycle in every case, so a
        /// held, skipped or replayed run never re-fires, and the next window the route owes is
        /// the cycle after it: a warp flies every run, one window at a time, in time order
        /// (owner ruling R1 2026-12-16, replacing design 10.7's fire-once collapse).
        /// </summary>
        private static WindowOutcome FlySingleStopWindow(
            LoopRouteRun run, OwedWindow window, double currentUT, IRouteRuntimeEnvironment env,
            ref int dispatched, ref int transitioned, ref int skipped)
        {
            Route route = run.Route;
            long dockCycleIndex = window.Cycle;
            double runUT = window.InstantUT;

            // M-A7 render-composition CLOCK-EVENT capture (capture point 4, route half). The DELIVERY
            // clock is the SAME clock as the render one - TryGetRouteLoopState forwards the unit's
            // whole optional surface, hold arguments included - so this event is the instrument that
            // keeps it so. Instant no-op when unarmed.
            Parsek.MapRender.RenderCompositionRecorder.NoteRouteDockCrossing(
                run.Unit.OwnerIndex, dockCycleIndex, currentUT, route.Id);

            // Verbose-log the fire DECISION before the eligibility / emit branches so the
            // dock-phase gate is auditable in the log.
            ParsekLog.Verbose(Tag,
                $"LoopRoute: route {ShortIdForLog(route)} DOCK CROSSING confirmed " +
                $"dockCycleIdx={dockCycleIndex.ToString(IC)} runUT={runUT.ToString("R", IC)} " +
                $"instant={window.Method} recordedDockUT={route.RecordedDockUT.ToString("R", IC)} " +
                $"lastObserved={route.LastObservedLoopCycleIndex.ToString(IC)} at ut={currentUT.ToString("R", IC)}");

            if (!FliesLaunch(run, dockCycleIndex, runUT))
            {
                route.LastObservedLoopCycleIndex = dockCycleIndex;
                skipped++;
                return WindowOutcome.ModuloSkipped;
            }

            // M5 (D2/D3/D4): the residual cadence modulo, live only under the
            // ReaimWindows basis (nResidual > 1 is impossible elsewhere, D2).
            // Decided per window and BEFORE the cycleId / eligibility machinery, so a
            // skipped window touches neither. (D5, "fire once for the highest deliverable
            // window of a warp", is gone: each window is decided on its own.)
            int nResidual = run.NResidual;
            if (nResidual > 1)
            {
                if (route.WindowAnchorCycleIndex < 0)
                {
                    // D3 anchor adoption: the first owed window after creation /
                    // activation / rebase / engage anchors the modulo and DELIVERS
                    // (fall through to the fire path below).
                    route.WindowAnchorCycleIndex = dockCycleIndex;
                    ParsekLog.Info(Tag,
                        $"LoopRoute: route {ShortIdForLog(route)} window-anchor ADOPTED " +
                        $"anchor={dockCycleIndex.ToString(IC)} (N={nResidual.ToString(IC)} basis={run.Basis}) " +
                        $"- this window delivers, every {nResidual.ToString(IC)}th after it");
                }
                else if (!RouteLoopClock.IsDeliverableWindow(
                    dockCycleIndex, route.WindowAnchorCycleIndex, nResidual))
                {
                    // D4: a modulo-SKIPPED window advances the marker and
                    // NOTHING else. No SkippedCycles bump (scheduled behavior,
                    // not a failure; cycleId uniqueness is per FIRED cycle
                    // only), no hold, no route events, no escrow, no
                    // partner-alternation advance.
                    route.LastObservedLoopCycleIndex = dockCycleIndex;
                    skipped++;
                    ParsekLog.VerboseRateLimited(Tag, "loop-modulo-skip-" + route.Id,
                        $"LoopRoute: route {ShortIdForLog(route)} window {dockCycleIndex.ToString(IC)} " +
                        $"SKIPPED by cadence modulo (N={nResidual.ToString(IC)} " +
                        $"anchor={route.WindowAnchorCycleIndex.ToString(IC)} basis={run.Basis}) " +
                        $"- marker advanced, nothing emitted, runUT={runUT.ToString("R", IC)}", 5.0);
                    return WindowOutcome.ModuloSkipped;
                }
            }

            // cycleId pins the dispatch+debit+delivered triple under one id
            // (cycle-{Completed+Skipped}, the existing formula). On the PASS path
            // CompletedCycles increments (via ApplyDelivery); on the SKIP path
            // SkippedCycles increments - either way the next cycleId advances so
            // the sequence stays strictly-unique.
            string cycleId = NextCycleId(route);

            // Eligibility WITHOUT EvaluateRoute (must-fix #3), at the run's own instant
            // (plan 4.5): every earlier window of every route already wrote its state, so a
            // full destination, a dry source or a partner that has not run holds THIS run.
            RouteDispatchEvaluator.EligibilityResult elig =
                CheckRunEligibility(run, dockCycleIndex, runUT, env);

            if (!elig.Eligible)
            {
                skipped++;
                BlockRun(route, dockCycleIndex, elig, runUT, currentUT, run.LaterShipLeft);
                return WindowOutcome.Held;
            }

            // M6 hold reasons: the run is ELIGIBLE, so clear any prior hold NOW,
            // BEFORE EmitLoopCycle - ApplyDelivery can record an EndpointLost hold
            // INSIDE that call (endpoint lost at delivery).
            ClearHoldAtDock(route);

            // Eligible: emit the FULL cycle (must-fix #1). Returns false on the
            // event-log replay backstop (nothing emitted).
            bool emitted = EmitLoopCycle(route, currentUT, env, cycleId);

            // Move the cursor in BOTH cases (event-log idempotency is the backstop;
            // CompletedCycles was bumped inside EmitLoopCycle -> ApplyDelivery on the fire
            // path, or by the replay branch on the backstop path).
            route.LastObservedLoopCycleIndex = dockCycleIndex;
            if (emitted)
            {
                // M4c Phase C1 (plan D12 / OQ8): a fresh dispatch consumes the
                // partner's current cycle so the route holds WaitingForPartner until
                // the partner completes ANOTHER cycle (strict A->B->A alternation).
                // Advance ONLY on a genuine fire, NOT on the replay backstop.
                AdvancePartnerAlternationOnDispatch(route, currentUT);
                dispatched++;
                transitioned++;
                ParsekLog.Info(Tag,
                    $"LoopRoute: route {ShortIdForLog(route)} cycle={cycleId} FIRED full cycle " +
                    $"(dispatch+debit+delivered) at ut={currentUT.ToString("R", IC)}; " +
                    $"snapped lastObserved={dockCycleIndex.ToString(IC)} completedCycles={route.CompletedCycles.ToString(IC)} " +
                    $"runUT={runUT.ToString("R", IC)}");
                return WindowOutcome.Flown;
            }

            skipped++;
            ParsekLog.Info(Tag,
                $"LoopRoute: route {ShortIdForLog(route)} cycle={cycleId} replay backstop " +
                "(already logged) — emitted nothing; " +
                $"snapped lastObserved={dockCycleIndex.ToString(IC)} completedCycles={route.CompletedCycles.ToString(IC)} " +
                $"runUT={runUT.ToString("R", IC)}");
            return WindowOutcome.Replay;
        }

        /// <summary>
        /// (M4a A3 / Horn A, warp catch-up 4.3) Flies ONE owed window of a MULTI-STOP route:
        /// the stop <c>window.StopIndex</c> of cycle <c>window.Cycle</c>. Within one cycle N
        /// windows fire, each at its OWN recorded dock phase, under ONE cycleId
        /// (<c>cycle-{Completed+Skipped}</c>): the cycle's FIRST window runs the dispatch half
        /// (eligibility at the window's instant, the escrow
        /// reserve, the partner alternation), every window fires its own pickup / delivery,
        /// and the window that leaves no in-span stop behind the cycle completes it
        /// (<see cref="Route.CompletedCycles"/> or, for a cycle that lost an endpoint and
        /// delivered nothing, <see cref="Route.SkippedCycles"/>; the route marker; the escrow
        /// drop; the armed pause).
        ///
        /// <para>The queue hands windows over in time order, one at a time, so a warp that
        /// spans many cycles flies each cycle's windows in turn (no collapse to the newest
        /// cycle, no per-route catch-up cap; M5-1's retarget is gone with the collapse it
        /// worked around). <c>cycleLastDockReached</c> is read per window: the cycle is
        /// complete once every in-span stop's cursor has reached it.</para>
        ///
        /// <para><b>Blocked cycle.</b> Eligibility gates the cycle at its dispatch only
        /// (OQ4: all-or-nothing at the source gate). A blocked cycle emits nothing, bumps
        /// SkippedCycles once and snaps EVERY stop not yet past the cycle (and the route
        /// marker) to it, so the whole cycle is skipped at once and dock B can never fire as a
        /// separately dispatched delivery of a logically skipped cycle.</para>
        /// </summary>
        private static WindowOutcome FlyMultiStopWindow(
            LoopRouteRun run, OwedWindow window, double currentUT, IRouteRuntimeEnvironment env,
            ref int dispatched, ref int transitioned, ref int skipped)
        {
            Route route = run.Route;
            int stopCount = route.Stops.Count;
            long cycle = window.Cycle;
            int stopIdx = window.StopIndex;
            double runUT = window.InstantUT;

            // The dispatch/debit rows of a multi-stop cycle carry a CYCLE-STABLE
            // carrier stop index (stop 0). It MUST be stable across the whole cycle - NOT
            // "the first window due" - so a partial-cycle resume does NOT re-dispatch under
            // a different stop index. The dispatch fires exactly once per cycleId, guarded by
            // IsDispatchAlreadyLogged on (cycleId, this carrier index).
            const int dispatchCarrierStopIndex = 0;

            bool open = IndexOfOpenRun(route, cycle) >= 0;
            // The run never began (held, skipped or not sent at its first stop), or the route pauses when the runs
            // under way are done: its window only passes.
            if (!open && (stopIdx != FirstStopInSpan(route, run.Unit)
                || (route.PauseAfterCurrentCycle && HasOpenRuns(route))))
            {
                SnapCycleCursors(route, cycle);
                skipped++;
                ParsekLog.VerboseRateLimited(Tag, "loop-no-run-" + route.Id,
                    $"LoopRoute(multi): route {ShortIdForLog(route)} loopCycle={cycle.ToString(IC)} " +
                    $"stop={stopIdx.ToString(IC)} passed: no run of it is under way, " +
                    $"underWay={FormatOpenRuns(route)} runUT={runUT.ToString("R", IC)}", 5.0);
                return WindowOutcome.ModuloSkipped;
            }

            if (!open && !FliesLaunch(run, cycle, runUT))
            {
                SnapCycleCursors(route, cycle);
                skipped++;
                return WindowOutcome.ModuloSkipped;
            }

            // M5 (D10): the modulo decision is CYCLE-level. Live only under the
            // ReaimWindows basis (nResidual > 1, D2). A non-deliverable cycle is
            // skipped ATOMICALLY - the blocked-cycle snap shape MINUS the
            // SkippedCycles bump, the hold and the rows. A run under way has been
            // counted at its first window.
            int nResidual = open ? 1 : run.NResidual;
            if (nResidual > 1)
            {
                if (route.WindowAnchorCycleIndex < 0)
                {
                    route.WindowAnchorCycleIndex = cycle;
                    ParsekLog.Info(Tag,
                        $"LoopRoute(multi): route {ShortIdForLog(route)} window-anchor ADOPTED " +
                        $"anchor={cycle.ToString(IC)} (N={nResidual.ToString(IC)} basis={run.Basis}) " +
                        $"- this cycle delivers, every {nResidual.ToString(IC)}th after it");
                }
                else if (!RouteLoopClock.IsDeliverableWindow(
                    cycle, route.WindowAnchorCycleIndex, nResidual))
                {
                    SnapCycleCursors(route, cycle);
                    skipped++;
                    ParsekLog.VerboseRateLimited(Tag, "loop-modulo-skip-multi-" + route.Id,
                        $"LoopRoute(multi): route {ShortIdForLog(route)} window {cycle.ToString(IC)} " +
                        $"SKIPPED by cadence modulo (N={nResidual.ToString(IC)} " +
                        $"anchor={route.WindowAnchorCycleIndex.ToString(IC)} basis={run.Basis}) " +
                        $"- marker+stops snapped, nothing emitted, runUT={runUT.ToString("R", IC)}",
                        5.0);
                    return WindowOutcome.ModuloSkipped;
                }
            }

            // The run's id: what it began with, or the next free one.
            string cycleId = open
                ? route.OpenRuns[IndexOfOpenRun(route, cycle)].CycleId : NextCycleId(route);

            // Has this cycle's dispatch already fired (an earlier window of the cycle, or a run
            // the loop's restart dropped, whose id the next one takes over)? The dispatch rows
            // carry the cycle-stable carrier stop index. A ship that stayed home takes over none.
            bool dispatchAlready = open || (IsDispatchAlreadyLogged(route.Id, cycleId, dispatchCarrierStopIndex)
                && !(route.DroppedRunIds != null
                    && IsHeldLaunch(route, run.Unit, cycle)));

            if (!dispatchAlready)
            {
                RouteDispatchEvaluator.EligibilityResult elig =
                    CheckRunEligibility(run, cycle, runUT, env);

                if (!elig.Eligible)
                {
                    // Not yet committed, so none of its windows runs.
                    skipped++;
                    BlockRun(route, cycle, elig, runUT, currentUT, run.LaterShipLeft);
                    return WindowOutcome.Held;
                }

                // Eligible + first commit of the cycle: clear any prior hold BEFORE
                // emitting (a per-window endpoint loss can record an EndpointLost
                // hold inside the delivery half; one clear here covers it).
                ClearHoldAtDock(route);

                // Dispatch half (once per cycle): the RouteDispatched row under the carrier
                // stop index. The origin pays at each stop, in the window's delivery half.
                EmitDispatchDebit(route, currentUT, cycleId,
                    payWholeCostNow: false, dispatchStopIndex: dispatchCarrierStopIndex);
                OpenRun(route, cycle, cycleId);

                // Before the reservation, which so covers only what is still to be taken.
                PayCirclingFuel(route, currentUT, env, cycleId, dispatchCarrierStopIndex);

                // M4b B3 (plan D11 / OQ7): RESERVE the cargo this cycle still takes from its
                // pickup sources and its origin, against other routes' runs.
                ReserveCycleEscrow(route, currentUT, env, cycleId,
                    stop => stop.LastFiredCycleIndex < cycle, "dispatch");

                // M4c Phase C1 (plan D12 / OQ8): the cycle's once-per-cycle dispatch
                // just fired, so consume the partner's current cycle.
                AdvancePartnerAlternationOnDispatch(route, currentUT);
                dispatched++;
                ParsekLog.Info(Tag,
                    $"LoopRoute(multi): route {ShortIdForLog(route)} cycle={cycleId} cMin={cycle.ToString(IC)} " +
                    $"dispatch fired (carrierStopIndex={dispatchCarrierStopIndex.ToString(IC)}) " +
                    $"at ut={currentUT.ToString("R", IC)} runUT={runUT.ToString("R", IC)}");
            }
            else
            {
                // Cycle already committed (dispatch in the route event log): fire this
                // window, no eligibility re-gate (a witnessed delivery is not discarded
                // because a later re-check would fail).
                ClearHoldAtDock(route);
                if (!open)
                    OpenRun(route, cycle, cycleId);

                // M4b B3 C1: a resume of an IN-FLIGHT cycle re-establishes the escrow for
                // the cycle's still-UN-FIRED windows when a scene switch or reload
                // dropped it. Idempotent (a no-op when the route already holds escrow).
                ReEstablishEscrowForUnfiredWindows(route, currentUT, env, cycleId, cycle);

                ParsekLog.Verbose(Tag,
                    $"LoopRoute(multi): route {ShortIdForLog(route)} cycle={cycleId} cMin={cycle.ToString(IC)} " +
                    $"dispatch already logged - firing only the due window(s), no re-gate stop={stopIdx.ToString(IC)}");
            }

            // Fire this window's pickup (+ delivery). PendingStopIndex drives
            // ResolveCycleStop / RouteHas*Manifest to THIS window's stop (C5).
            route.PendingStopIndex = stopIdx;
            route.FlyingRunId = cycleId;
            bool windowEmitted;
            try
            {
                EmitMultiStopWindow(route, currentUT, env, cycleId, stopIdx, out windowEmitted);
            }
            finally
            {
                // Both are within-window scratch for the helpers.
                route.PendingStopIndex = -1;
                route.FlyingRunId = null;
            }
            if (route.Stops[stopIdx].LastFiredCycleIndex < cycle)
                route.Stops[stopIdx].LastFiredCycleIndex = cycle;
            transitioned++;

            if (!IsMultiStopCycleComplete(run.Unit, route, cycle))
            {
                // More windows of this cycle are still ahead: the cycle is not counted and
                // the route marker is held until its last window.
                if (RouteStatusPolicy.GhostDriving(route.Status))
                    ReserveAgainForWindowsAhead(route, currentUT, env, cycleId, cycle);
                ParsekLog.Info(Tag,
                    $"LoopRoute(multi): route {ShortIdForLog(route)} cycle={cycleId} cMin={cycle.ToString(IC)} " +
                    $"partial — window stop={stopIdx.ToString(IC)} emitted={(windowEmitted ? "1" : "0")} " +
                    $"(more windows pending this cycle); " +
                    $"lastObserved held at {route.LastObservedLoopCycleIndex.ToString(IC)} " +
                    $"completedCycles={route.CompletedCycles.ToString(IC)} runUT={runUT.ToString("R", IC)}");
                return WindowOutcome.Flown;
            }

            // The cycle's last window: snap any stop not yet past it (a stop whose dock lies
            // outside the span never owes a window), then count the cycle once. A cycle that
            // lost an endpoint in one of its windows and delivered nothing counts as skipped,
            // as the single-stop path and the rewind's counter rebuild count it. Either bump
            // takes over the number the run held while it was open, so the next id is the same.
            CloseRun(run.Unit, route, cycle);
            bool lostUndelivered = IsLostUndeliveredMultiStopCycle(route, cycleId);
            if (lostUndelivered)
                route.SkippedCycles += 1;
            else
                route.CompletedCycles += 1;

            // M4b B3 C2: at cycle-complete every window has fired (debited+released) or
            // been skipped, so ANY residual reservation for this route is stale; dropping
            // its escrow guarantees no positive-residual leak. Another ship of the route
            // that is still in the air keeps its own.
            RouteStore.DropRouteEscrow(route.Id, runId: cycleId);

            // SENDONCE-RESIDUAL-PATHS item 1: an armed one-shot / pause-after-cycle is
            // resolved by the COMPLETED cycle, here, once no other run is under way. The route
            // goes quiet, which ends its windows for this tick.
            bool armedPauseHonored = !HasOpenRuns(route) &&
                TryHonorArmedPauseOnCompletedCycle(route, currentUT, env, cycleId);

            ParsekLog.Info(Tag,
                $"LoopRoute(multi): route {ShortIdForLog(route)} cycle={cycleId} cMin={cycle.ToString(IC)} " +
                $"last dock reached — window stop={stopIdx.ToString(IC)} emitted={(windowEmitted ? "1" : "0")} " +
                $"snapped lastObserved={route.LastObservedLoopCycleIndex.ToString(IC)} completedCycles={route.CompletedCycles.ToString(IC)} " +
                $"skippedCycles={route.SkippedCycles.ToString(IC)} lostUndelivered={(lostUndelivered ? "1" : "0")} " +
                $"armedPause={(armedPauseHonored ? "honored" : "none")} runUT={runUT.ToString("R", IC)}");
            return WindowOutcome.Flown;
        }

        /// <summary>
        /// True when no stop of <paramref name="route"/> whose dock lies in the unit's span
        /// is still behind <paramref name="cycle"/>: the window just flown was the cycle's
        /// last (warp catch-up 4.3, <c>cycleLastDockReached</c> read per window instead of
        /// from the tick's loop phase). A stop outside the span never owes a window, so it
        /// cannot hold a cycle open. Pure.
        /// </summary>
        internal static bool IsMultiStopCycleComplete(
            GhostPlaybackLogic.LoopUnit unit, Route route, long cycle)
        {
            if (route == null || route.Stops == null)
                return true;
            for (int i = 0; i < route.Stops.Count; i++)
            {
                RouteStop s = route.Stops[i];
                if (s == null || s.LastFiredCycleIndex >= cycle)
                    continue;
                if (RouteLoopClock.IsDockUTInSpan(unit, s.RecordedDockUT))
                    return false;
            }
            return true;
        }

        /// <summary>Clears the per-session transition-thrash counters (test isolation).</summary>
        internal static void ResetWindowBasisTransitionCountsForTesting()
        {
            windowBasisTransitionCounts.Clear();
        }

        /// <summary>
        /// Stamps the clock <paramref name="unit"/> runs as the one <paramref name="route"/>'s
        /// cursors count: its cadence and phase anchor on a reserved unit (W1 landings PR M) and
        /// on every lattice unit (no relaunch schedule), whose cycle index is
        /// <c>(UT - anchor) / cadence</c>, so a later change of that clock (a destination station
        /// moved and back, todo ROUTES-FINISH-1-0-6 C3) can be carried over. Cleared on an
        /// unreserved scheduled unit, whose index counts its launch list, not a lattice: its
        /// cursors count whatever list the unit runs (<see cref="LowerCursorsAheadOfSchedule"/>).
        /// </summary>
        internal static void StampCursorClock(Route route, GhostPlaybackLogic.LoopUnit unit)
        {
            if (route == null)
                return;
            if (IsStampableClock(unit))
            {
                route.BackingCadenceSeconds = unit.CadenceSeconds;
                route.BackingPhaseAnchorUT = unit.PhaseAnchorUT;
                route.BackingLaunches = unit.Launches.IsListed ? null : unit.Launches;
            }
            else
            {
                route.ClearBackingClock();
            }
        }

        /// <summary>True when a route's cursors on <paramref name="unit"/> are stamped with its
        /// clock: a reserved unit, or an unscheduled one with a finite positive cadence and a
        /// finite anchor. Pure.</summary>
        internal static bool IsStampableClock(GhostPlaybackLogic.LoopUnit unit)
        {
            if (unit.IsCadenceReserved)
                return true;
            return !unit.Launches.IsListed
                && !double.IsNaN(unit.CadenceSeconds) && !double.IsInfinity(unit.CadenceSeconds)
                && unit.CadenceSeconds > 0.0
                && !double.IsNaN(unit.PhaseAnchorUT) && !double.IsInfinity(unit.PhaseAnchorUT);
        }

        /// <summary>
        /// Carries the route's loop cursors onto the clock <paramref name="unit"/> runs (W1 landings
        /// PR M; any clock change since todo ROUTES-FINISH-1-0-6 C3, where a destination station
        /// moved off its orbit drops the station lock and the unit runs its plain clock until the
        /// station is back). The cursors count <see cref="Route.BackingCadenceSeconds"/> when
        /// stamped, else the unit's unreserved clock on a reserved unit (every route saved before
        /// the landing room reserve). A route with no stamp on an unreserved lattice unit (a
        /// route saved before the stamp, or reset) counted an unknown clock: a two-station route
        /// of 1.0.5 ran a clock of its own, not the destination station's period it is now
        /// locked to, and takes the new timing at once (owner ruling Q5). Its cursors are clamped
        /// into the load clock's current cycle (<see cref="ClampUnstampedCursorsToLoadClock"/>,
        /// at <paramref name="currentUT"/>) and the clock is stamped, so the route neither stalls
        /// nor owes more than the current window; a save already counted on this clock is inside
        /// that range and keeps its cursors. Without a usable <paramref name="currentUT"/> (NaN,
        /// a cold-load UT &lt;= 0, before the phase anchor) nothing is stamped and the next tick
        /// tries again; a scheduled unit is never stamped, its cursors only come down to its launches
        /// (<see cref="LowerCursorsAheadOfSchedule"/>). When
        /// that clock's cadence is not the unit's, every consumed cursor (the route's and each
        /// stop's) converts through <see cref="RouteLoopClock.ConvertCursorBetweenClocks"/>, the
        /// window modulo anchor resets (as the basis rebase does, so the next owed window adopts
        /// it), and the unit's clock is stamped: one Info line. A window the new clock no longer
        /// flies is neither owed nor delivered, nor is one a shorter cadence would have flown since
        /// the last delivery (<see cref="RouteLoopClock.OldestCursorAfterClockChange"/>); a cycle
        /// half-fired on the old clock resumes under its own cycle id at the next flown window.
        /// Same cadence: only the stamp is kept in step. <paramref name="changedUT"/>: when the clock changed, if
        /// that was before now (<see cref="ClockChangeUT"/>); a schedule owes every launch after it.
        /// Idempotent: a second call finds the stamp equal and changes nothing. Returns true when
        /// the cursors were converted.
        /// </summary>
        internal static bool ReconcileCursorClock(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT = double.NaN, double changedUT = double.NaN)
        {
            if (route == null || !route.IsLoopRoute)
                return false;

            // A station ladder unit (lock plan 4.6 item 4): the cursors count the chain's
            // absolute cycles, which the build already started from the route's base or from one
            // derived from these very cursors (RouteLadderChain.ResolveForBuild). Nothing to
            // convert: the tick records the base and the announced launch, and the lattice stamp
            // (it named the clock the cursors were counted on before) is dropped.
            MissionRelaunchSchedule ladder = unit.Launches.StationLadder;
            bool listed = unit.Launches.IsListed;
            if (ladder != null)
            {
                RecordLadderBase(route, ladder, currentUT);
                if (route.HasBackingClock || route.HasCountedLaunch)
                    route.ClearBackingClock();
                return false;
            }
            if (route.HasLadderBase || route.HasLadderNext)
            {
                ParsekLog.Info(Tag,
                    $"Route ladder base: route {ShortIdForLog(route)} cleared " +
                    $"(was {RouteLadderChain.Format(route.LadderBaseCycle, route.LadderBaseRung, route.LadderBaseLaps, route.LadderBaseUT)}; " +
                    $"the unit is not a station ladder now, reserved={(unit.IsCadenceReserved ? "1" : "0")} " +
                    $"scheduled={(listed ? "1" : "0")})");
                route.ClearLadderBase();
            }

            double toCadence = unit.CadenceSeconds;
            double toAnchor = unit.PhaseAnchorUT;
            if (double.IsNaN(toCadence) || toCadence <= 0.0 || double.IsNaN(toAnchor))
                return false;

            // A scheduled unit's cycle index counts its launch list, not a lattice
            // (todo ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE): cursors stamped on a lattice (the
            // plain clock while a station was moved) are clamped into the schedule's current
            // launch the way an unstamped save is, never converted through the lattice formula.
            if (route.HasBackingClock && listed && !unit.IsCadenceReserved)
                return ClampStampedCursorsIntoSchedule(route, unit, double.IsNaN(changedUT) ? currentUT : changedUT);

            double fromCadence, fromAnchor;
            string fromKind;
            if (route.HasBackingClock)
            {
                fromCadence = route.BackingCadenceSeconds;
                fromAnchor = route.BackingPhaseAnchorUT;
                fromKind = "stamped";
            }
            else if (unit.IsCadenceReserved)
            {
                fromCadence = unit.UnreservedCadenceSeconds;
                fromAnchor = unit.UnreservedPhaseAnchorUT;
                fromKind = "unreserved";
            }
            else
            {
                // No stamp on an unreserved unit: the clock the cursors counted is unknown (a
                // route saved before the stamp, or reset). A scheduled unit takes no stamp,
                // and a cursor ahead of its launches comes down to them; a lattice unit has
                // its cursors clamped into this clock's current cycle, then stamped, so a
                // later change of the clock converts.
                if (!IsStampableClock(unit))
                {
                    // A list whose search has not come this far yet is read when it has.
                    if (listed && unit.Launches.IsBeingWorkedOut(currentUT))
                        return false;
                    if (!listed)
                    {
                        StampCursorClock(route, unit);
                        return false;
                    }
                    if (!ReleaseCursorsParkedAtOldLaunchCap(route, unit, currentUT))
                    {
                        MoveCursorsOntoChangedSchedule(route, unit, currentUT);
                        LowerCursorsAheadOfSchedule(route, unit, currentUT);
                    }
                    // No stamp to drop here, and the note outlives a list without a launch.
                    route.BackingLaunches = null;
                    NoteCountedLaunch(route, unit, currentUT);
                    return false;
                }
                ClampUnstampedCursorsToLoadClock(route, unit, currentUT);
                return false;
            }

            if (RouteLoopClock.SameLoopCadence(fromCadence, toCadence))
            {
                StampCursorClock(route, unit);
                return false;
            }

            long prevObserved = route.LastObservedLoopCycleIndex;
            long prevAnchor = route.WindowAnchorCycleIndex;
            int converted = 0;
            long newest = !double.IsNaN(currentUT) && !double.IsInfinity(currentUT) && currentUT > 0.0
                ? NewestPassedCycleDockIndex(route, unit, currentUT, out _) : -1L;
            double firstDockUT = FirstDockInSpanUT(route, unit);
            long Convert(long cursor)
            {
                long moved = RouteLoopClock.ConvertCursorBetweenClocks(
                    cursor, fromCadence, fromAnchor, toCadence, toAnchor);
                return newest < 0 || (cursor < 0 && route.CursorSeedPending) ? moved
                    : Math.Max(moved, RouteLoopClock.OldestCursorAfterClockChange(
                        cursor, fromCadence, fromAnchor, unit, firstDockUT, newest, currentUT));
            }
            int stops = route.Stops?.Count ?? 0;
            // A run under way is the launch that left when it did, however long ago.
            RunShift runs = RunsBeforeShift(route);
            for (int i = 0; runs != null && i < runs.Cycles.Length; i++)
                runs.Cycles[i] = RouteLoopClock.ConvertCursorBetweenClocks(
                    runs.Cycles[i], fromCadence, fromAnchor, toCadence, toAnchor);
            route.LastObservedLoopCycleIndex = Convert(route.LastObservedLoopCycleIndex);
            if (prevObserved >= 0)
                converted++;
            for (int i = 0; i < stops; i++)
            {
                RouteStop s = route.Stops[i];
                if (s == null)
                    continue;
                if (s.LastFiredCycleIndex >= 0)
                    converted++;
                s.LastFiredCycleIndex = Convert(s.LastFiredCycleIndex);
            }
            KeepRuns(route, runs, newest < 0 ? long.MaxValue : newest);
            route.WindowAnchorCycleIndex = -1;
            StampCursorClock(route, unit);

            string line =
                $"Route cursor clock: route {ShortIdForLog(route)} cursors moved from the {fromKind} clock " +
                $"cadence={fromCadence.ToString("R", IC)} anchor={fromAnchor.ToString("R", IC)} to " +
                $"cadence={toCadence.ToString("R", IC)} anchor={toAnchor.ToString("R", IC)} " +
                $"(reserved={(unit.IsCadenceReserved ? "1" : "0")}): lastObserved " +
                $"{prevObserved.ToString(IC)}->{route.LastObservedLoopCycleIndex.ToString(IC)} " +
                $"windowAnchor {prevAnchor.ToString(IC)}->-1 stops={stops.ToString(IC)} " +
                $"cursorsConverted={converted.ToString(IC)}";
            if (converted > 0 || prevAnchor >= 0)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Verbose(Tag, line);
            return true;
        }

        /// <summary>
        /// The last launch index a drifting schedule reached before
        /// <see cref="MissionPeriodicity.MaxScheduleSteps"/> was raised from 8192: the loop stood
        /// there for good, and every route on it with its cursor on that launch.
        /// </summary>
        internal const long OldLaunchCapLastIndex = 8191L;

        /// <summary>
        /// A route loaded with its cursor on the launch the old cap parked it at
        /// (<see cref="OldLaunchCapLastIndex"/>) finds its schedule running again, thousands of
        /// launches further on. Those launches never flew, so they are not owed: the cursors are
        /// clamped into the current launch, as for every other clock change, instead of the warp
        /// catch-up booking them all at once. Looked at once per set of loaded cursors, so a route that
        /// passes this launch later while it catches up keeps every run it owes. Returns true when
        /// a cursor moved.
        /// </summary>
        internal static bool ReleaseCursorsParkedAtOldLaunchCap(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (route.OldLaunchCapChecked)
                return false;
            if (double.IsNaN(currentUT) || double.IsInfinity(currentUT) || currentUT <= 0.0
                || !RouteLoopClock.TryGetRouteLoopState(unit, currentUT, out _, out _, out _))
                return false;
            route.OldLaunchCapChecked = true;
            long prevObserved = route.LastObservedLoopCycleIndex;
            if (prevObserved != OldLaunchCapLastIndex)
                return false;

            int moved = ClampCursorsIntoCurrentCycle(route, unit, currentUT, out long newest);
            string line =
                $"Route cursor clock: route {ShortIdForLog(route)} was parked at the old last launch: " +
                $"dockCycle={newest.ToString(IC)} lastObserved {prevObserved.ToString(IC)}->" +
                $"{route.LastObservedLoopCycleIndex.ToString(IC)} " +
                $"stops={(route.Stops?.Count ?? 0).ToString(IC)} cursorsClamped={moved.ToString(IC)} " +
                $"at ut={currentUT.ToString("R", IC)} (the launches between never flew and are not owed)";
            if (moved > 0)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Verbose(Tag, line);
            return moved > 0;
        }

        /// <summary>
        /// True while the launches of <paramref name="unit"/> up to now are still being worked out and the route's cursors
        /// count another list. Every call does a part of that search: with its ship held back at home nothing else may ask.
        /// </summary>
        internal static bool WaitsForItsLaunches(Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (!unit.Launches.IsBeingWorkedOut(currentUT) || CursorsCountTheseLaunches(route, unit, currentUT))
                return false;
            unit.Launches.TryGetActive(currentUT, out _);
            return unit.Launches.IsBeingWorkedOut(currentUT);
        }

        /// <summary>
        /// True when the route's cursors are known to count the launches of <paramref name="unit"/>, of which only the first
        /// are worked out so far: it has flown none yet, or the launch that was up when it last looked is still that launch.
        /// A seed still to come and a stamp of another clock need the launches up to now. Changes nothing.
        /// </summary>
        internal static bool CursorsCountTheseLaunches(Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (route.CursorSeedPending)
                return false;
            LaunchTimings launches = unit.Launches;
            if (route.HasBackingClock)
                return !launches.IsListed && RouteLoopClock.SameLoopCadence(route.BackingCadenceSeconds, unit.CadenceSeconds);
            if (!route.HasCountedLaunch)
                return HasNoConsumedCursor(route);
            if (!launches.TryGetActive(Math.Min(route.CountedUntilUT, currentUT), out long at))
                at = -1L;
            return at == route.CountedLaunch && (at < 0 || launches.LaunchUT(at).Equals(route.CountedLaunchUT));
        }

        // What the cursors were read against at this tick (Route.CountedLaunch). A list with no launch yet leaves
        // an older note standing, moved to this tick: the cursors still count the list it was read in.
        private static void NoteCountedLaunch(Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (double.IsNaN(currentUT) || double.IsInfinity(currentUT) || currentUT <= 0.0)
                return;
            if (unit.Launches.TryGetActive(currentUT, out long up))
            {
                route.CountedLaunch = up;
                route.CountedLaunchUT = unit.Launches.LaunchUT(up);
                // A dock already paid stays passed when the list moves it to later.
                route.CountedDock = Math.Max(NewestPassedCycleDockIndex(route, unit, currentUT, out _),
                    Math.Min(up, HighestCursor(route)));
            }
            else if (route.CountedLaunch < 0 && HighestCursor(route) >= 0)
                return;
            route.CountedUntilUT = currentUT;
        }

        private static long HighestCursor(Route route)
        {
            long highest = route.LastObservedLoopCycleIndex;
            int stopCount = route.Stops?.Count ?? 0;
            for (int i = 0; i < stopCount; i++)
                if (route.Stops[i] != null)
                    highest = Math.Max(highest, route.Stops[i].LastFiredCycleIndex);
            return highest;
        }

        /// <summary>
        /// Carries the cursors onto <paramref name="unit"/>'s launch list when it is not the one they were last
        /// read against (<see cref="Route.CountedLaunch"/>): a station whose orbit changed gives a list with more
        /// launches, or fewer. Up to that tick (<see cref="Route.CountedUntilUT"/>) only the launches of the old list
        /// flew, so every cursor moves by the same number of places
        /// (<see cref="CaughtUpPlaceOnNewList"/>): what the route owed it owes on, no launch between is owed, and
        /// every launch after that tick is. A cursor of -1 moves too, it owes from the first place on, unless the
        /// route has fired nothing and its cursors are still to be seeded. Returns true when a cursor moved.
        /// </summary>
        internal static bool MoveCursorsOntoChangedSchedule(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            LaunchTimings launches = unit.Launches;
            if (!route.HasCountedLaunch || double.IsNaN(currentUT)
                || !launches.TryGetActive(currentUT, out long up))
                return false;
            long counted = route.CountedLaunch;
            double untilUT = Math.Min(route.CountedUntilUT, currentUT);
            if (!launches.TryGetActive(untilUT, out long at))
                at = -1L;
            if (at == counted && (at < 0 || launches.LaunchUT(at).Equals(route.CountedLaunchUT)))
                return false;
            double firstDockUT = FirstDockInSpanUT(route, unit);
            if (double.IsNaN(firstDockUT))
                return false;
            long same = counted >= 0
                ? SameLaunch(launches, route.CountedLaunchUT, up, firstDockUT - unit.SpanStartUT) : -1L;
            long places = CaughtUpPlaceOnNewList(counted, route.CountedDock, same,
                RouteLoopClock.DockCycleIndexAt(unit, firstDockUT, untilUT)) - route.CountedDock;
            if (places == 0)
                return false;

            long prevObserved = route.LastObservedLoopCycleIndex;
            bool keepUnseeded = route.CursorSeedPending && HighestCursor(route) < 0;
            int moved = 0;
            long Move(long cursor)
            {
                long to = keepUnseeded ? cursor : Math.Max(-1L, cursor + places);
                if (to != cursor)
                    moved++;
                return to;
            }
            route.LastObservedLoopCycleIndex = Move(prevObserved);
            int stopCount = route.Stops?.Count ?? 0;
            for (int i = 0; i < stopCount; i++)
                if (route.Stops[i] != null)
                    route.Stops[i].LastFiredCycleIndex = Move(route.Stops[i].LastFiredCycleIndex);
            if (moved == 0)
                return false;
            route.WindowAnchorCycleIndex = -1;
            ParsekLog.Info(Tag,
                $"Route cursor clock: route {ShortIdForLog(route)} its launch list has " +
                $"{(places > 0 ? "more" : "fewer")} launches than before: " +
                $"at ut={untilUT.ToString("R", IC)} launch {counted.ToString(IC)} was up (left at " +
                $"{route.CountedLaunchUT.ToString("R", IC)}) and is {at.ToString(IC)} now, " +
                $"lastObserved {prevObserved.ToString(IC)}->{route.LastObservedLoopCycleIndex.ToString(IC)} " +
                $"stops={stopCount.ToString(IC)} cursorsMoved={moved.ToString(IC)} (the launches between never flew)");
            return true;
        }

        /// <summary>
        /// The place on a new launch list of a cursor that owed nothing at the last tick on the old one, where it
        /// was <paramref name="countedDock"/>. It is <paramref name="dockPassed"/>, the newest launch of the new
        /// list whose first dock had passed at that tick, except for the launch that was up
        /// (<paramref name="counted"/>, now at <paramref name="same"/>, -1 when the new list has not got it): its
        /// dock can move by seconds across that tick, so a dock paid stays paid and one still ahead stays owed, once also when
        /// a later launch of the new list has docked by then. Pure.
        /// </summary>
        internal static long CaughtUpPlaceOnNewList(long counted, long countedDock, long same, long dockPassed)
        {
            if (same < 0)
                return dockPassed;
            long place = same - (counted - countedDock);
            return countedDock >= counted ? Math.Max(dockPassed, place)
                : Math.Max(Math.Min(dockPassed, place), dockPassed - 1);
        }

        // The launch of the list that is the one which left at `ut`, a station read anew having moved it by less
        // than its flight to the first dock; -1 when there is none. Looks only at launches up to `up`: asking for
        // one still ahead would settle it early.
        private static long SameLaunch(LaunchTimings launches, double ut, long up, double flightSeconds)
        {
            if (!launches.TryGetActive(ut, out long near))
                near = 0L;
            else if (near < up && launches.LaunchUT(near + 1) - ut < ut - launches.LaunchUT(near))
                near++;
            double off = Math.Abs(launches.LaunchUT(near) - ut);
            return off == 0.0 || off < flightSeconds ? near : -1L;
        }

        /// <summary>
        /// A cursor ahead of the launch of <paramref name="unit"/>'s list that is up now counted another list:
        /// the launches of a mission can change with the game's version or with what the mission needs, and a
        /// list with fewer launches has not got that far (39 on day 200 of the old list, 1 on the new). Read as
        /// it stands it would keep the route from delivering until the list gets there, so it comes down to
        /// the newest launch whose dock has passed: nothing is owed, and the next dock delivers. A list's own
        /// cursors are never ahead of it: a delivery sets them to the launch that docks, and a load brings
        /// back the cursors saved with the clock. A cursor on the launch that is up stays, whether its dock
        /// has passed or not: a station read anew can move that dock by seconds, and lowering it then would
        /// deliver twice. Returns true when a cursor moved.
        /// </summary>
        internal static bool LowerCursorsAheadOfSchedule(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            long highest = HighestCursor(route);
            int stopCount = route.Stops?.Count ?? 0;
            if (highest < 0 || double.IsNaN(currentUT) || double.IsInfinity(currentUT) || currentUT <= 0.0
                || !RouteLoopClock.TryGetRouteLoopState(unit, currentUT, out _, out long launch, out _)
                || highest <= launch)
                return false;
            long newest = NewestPassedCycleDockIndex(route, unit, currentUT, out bool inSpan);
            if (!inSpan)
                return false;

            long prevObserved = route.LastObservedLoopCycleIndex;
            int moved = 0;
            RunShift runs = RunsBeforeShift(route);
            route.LastObservedLoopCycleIndex = ClampCursor(prevObserved, -1L, newest, ref moved);
            for (int i = 0; i < stopCount; i++)
                if (route.Stops[i] != null)
                    route.Stops[i].LastFiredCycleIndex =
                        ClampCursor(route.Stops[i].LastFiredCycleIndex, -1L, newest, ref moved);
            KeepRuns(route, runs, newest);
            route.WindowAnchorCycleIndex = -1;
            ParsekLog.Info(Tag,
                $"Route cursor clock: route {ShortIdForLog(route)} cursors were ahead of its launches " +
                $"(the list has fewer than before): dockCycle={newest.ToString(IC)} " +
                $"lastObserved {prevObserved.ToString(IC)}->{route.LastObservedLoopCycleIndex.ToString(IC)} " +
                $"stops={stopCount.ToString(IC)} cursorsLowered={moved.ToString(IC)} " +
                $"at ut={currentUT.ToString("R", IC)}");
            return moved > 0;
        }

        /// <summary>
        /// Clamps the route's and every stop's cursor to the newest cycle whose dock has passed at
        /// <paramref name="currentUT"/> or the one before it, so at most the current cycle is owed,
        /// and drops the window anchor when a cursor moved. Nothing moves when no stop's dock lies
        /// in the unit's span. The low end is read at <paramref name="countedUntilUT"/> when given: every
        /// cycle after that UT stays owed. Returns how many cursors moved.
        /// </summary>
        private static int ClampCursorsIntoCurrentCycle(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT, out long newest,
            double countedUntilUT = double.NaN)
        {
            newest = NewestPassedCycleDockIndex(route, unit, currentUT, out bool inSpan);
            long lo = Math.Max(-1L, (countedUntilUT < currentUT
                ? NewestPassedCycleDockIndex(route, unit, countedUntilUT, out _) : newest) - 1);
            long hi = Math.Max(-1L, newest);
            int moved = 0;
            if (inSpan)
            {
                RunShift runs = RunsBeforeShift(route);
                for (int i = 0; runs != null && i < runs.Cycles.Length; i++)
                    runs.Cycles[i] = Math.Max(lo, runs.Cycles[i]);
                route.LastObservedLoopCycleIndex = ClampCursor(route.LastObservedLoopCycleIndex, lo, hi, ref moved);
                int stopCount = route.Stops?.Count ?? 0;
                for (int i = 0; i < stopCount; i++)
                {
                    RouteStop s = route.Stops[i];
                    if (s == null)
                        continue;
                    s.LastFiredCycleIndex = ClampCursor(s.LastFiredCycleIndex, lo, hi, ref moved);
                }
                KeepRuns(route, runs, newest);
                if (moved > 0)
                    route.WindowAnchorCycleIndex = -1;
            }
            return moved;
        }

        /// <summary>
        /// The first stamp of a route whose cursors carry no clock (todo ROUTES-FINISH-1-0-6 C3,
        /// review of PR #3323): a 1.0.5 save's cursors were counted on whatever clock its unit
        /// ran then, and a two-station route now runs the destination station's period instead
        /// (owner ruling Q5: existing routes take the new timing at once). Read verbatim on the
        /// new clock, a cursor counted on a shorter one stalls the route for as many windows as
        /// it is ahead, and one counted on a longer one is far behind and owes every window in
        /// between. So every consumed cursor (the route's <see cref="Route.LastObservedLoopCycleIndex"/>
        /// and each stop's <see cref="RouteStop.LastFiredCycleIndex"/>; -1 stays -1) is clamped
        /// into <c>[newest - 1, newest]</c>, where <c>newest</c> is the newest cycle of
        /// <paramref name="unit"/>'s clock whose dock (on a multi-stop route its FIRST window,
        /// as the cursor seed reads it, so a clamp never splits a cycle) has passed at
        /// <paramref name="currentUT"/>: the route owes at most the current window and then
        /// delivers each later window once. A save already counted on this clock is inside that
        /// range and keeps its cursors. When a clamp moves a cursor the window modulo anchor
        /// resets too (it counted the same clock), and one Info line names it; otherwise one
        /// Verbose line. The unit's clock is then stamped, so a correctly stamped route is never
        /// clamped again. Nothing is stamped while the dock cycle is unknown (NaN UT, the
        /// cold-load UT &lt;= 0, before the phase anchor): the next tick tries again. Returns
        /// true when the clock was stamped.
        /// </summary>
        internal static bool ClampUnstampedCursorsToLoadClock(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (route == null || route.HasBackingClock || !IsStampableClock(unit))
                return false;
            // Nothing consumed yet, nothing to clamp: the stamp must not wait for the first launch, or a
            // save written before it would read as one of a build that ran another clock.
            if (HasNoConsumedCursor(route))
            {
                StampCursorClock(route, unit);
                return true;
            }
            if (double.IsNaN(currentUT) || double.IsInfinity(currentUT) || currentUT <= 0.0
                || !RouteLoopClock.TryGetRouteLoopState(unit, currentUT, out _, out _, out _))
            {
                ParsekLog.VerboseRateLimited(Tag, "cursor-clock-unknown-" + route.Id,
                    $"Route cursor clock: route {ShortIdForLog(route)} no stamp and no dock cycle yet " +
                    $"at ut={currentUT.ToString("R", IC)} (cadence={unit.CadenceSeconds.ToString("R", IC)} " +
                    $"anchor={unit.PhaseAnchorUT.ToString("R", IC)}) - stamp deferred", 5.0);
                return false;
            }

            long prevObserved = route.LastObservedLoopCycleIndex;
            long prevAnchor = route.WindowAnchorCycleIndex;
            int moved = ClampCursorsIntoCurrentCycle(route, unit, currentUT, out long newest);
            StampCursorClock(route, unit);

            string line =
                $"Route cursor clock: route {ShortIdForLog(route)} cursors stamped with the unit's clock " +
                $"cadence={unit.CadenceSeconds.ToString("R", IC)} anchor={unit.PhaseAnchorUT.ToString("R", IC)} " +
                $"(no stamp: clamped into the current cycle) dockCycle={newest.ToString(IC)} " +
                $"lastObserved {prevObserved.ToString(IC)}->{route.LastObservedLoopCycleIndex.ToString(IC)} " +
                $"windowAnchor {prevAnchor.ToString(IC)}->{route.WindowAnchorCycleIndex.ToString(IC)} " +
                $"stops={(route.Stops?.Count ?? 0).ToString(IC)} cursorsClamped={moved.ToString(IC)} " +
                $"at ut={currentUT.ToString("R", IC)}";
            if (moved > 0)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Verbose(Tag, line);
            return true;
        }

        /// <summary>
        /// Cursors stamped on a lattice clock meeting a scheduled unit (todo
        /// ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE: a pad-to-station route whose station was
        /// moved ran the plain clock, and is back on its relaunch schedule). The schedule's index
        /// counts its launch list, so no lattice conversion applies: every consumed cursor is
        /// clamped into <c>[newest - 1, newest]</c> of the schedule's dock cycles at
        /// <paramref name="currentUT"/> (<see cref="NewestPassedCycleDockIndex"/>), as
        /// <see cref="ClampUnstampedCursorsToLoadClock"/> does for a save with no stamp, and the
        /// stamp is cleared (a scheduled unit is never stamped). So the route neither stalls nor
        /// owes more than the current window. Deferred while the schedule has no dock cycle at
        /// <paramref name="currentUT"/> (before its first launch, NaN UT). Returns true when a
        /// cursor moved.
        /// </summary>
        internal static bool ClampStampedCursorsIntoSchedule(
            Route route, GhostPlaybackLogic.LoopUnit unit, double currentUT)
        {
            if (route == null || !route.HasBackingClock || !unit.Launches.IsListed)
                return false;
            if (double.IsNaN(currentUT) || double.IsInfinity(currentUT) || currentUT <= 0.0
                || !RouteLoopClock.TryGetRouteLoopState(unit, currentUT, out _, out _, out _))
            {
                ParsekLog.VerboseRateLimited(Tag, "cursor-clock-schedule-wait-" + route.Id,
                    $"Route cursor clock: route {ShortIdForLog(route)} stamped cursors meet a relaunch " +
                    $"schedule with no launch yet at ut={currentUT.ToString("R", IC)} - clamp deferred", 5.0);
                return false;
            }

            long prevObserved = route.LastObservedLoopCycleIndex;
            long prevAnchor = route.WindowAnchorCycleIndex;
            double fromCadence = route.BackingCadenceSeconds;
            double fromAnchor = route.BackingPhaseAnchorUT;
            int moved = ClampCursorsIntoCurrentCycle(route, unit, currentUT, out long newest);
            route.ClearBackingClock();

            string line =
                $"Route cursor clock: route {ShortIdForLog(route)} cursors moved from the stamped clock " +
                $"cadence={fromCadence.ToString("R", IC)} anchor={fromAnchor.ToString("R", IC)} onto the " +
                $"relaunch schedule (clamped into its current launch) dockCycle={newest.ToString(IC)} " +
                $"lastObserved {prevObserved.ToString(IC)}->{route.LastObservedLoopCycleIndex.ToString(IC)} " +
                $"windowAnchor {prevAnchor.ToString(IC)}->{route.WindowAnchorCycleIndex.ToString(IC)} " +
                $"stops={(route.Stops?.Count ?? 0).ToString(IC)} cursorsClamped={moved.ToString(IC)} " +
                $"at ut={currentUT.ToString("R", IC)}";
            if (moved > 0)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Verbose(Tag, line);
            return moved > 0;
        }

        /// <summary>
        /// Records the station ladder chain's base and announced launch on
        /// <paramref name="route"/> (lock plan 4.6 item 4), from the unit's schedule at
        /// <paramref name="currentUT"/> (<see cref="RouteLadderChain.ComputeRecord"/>). One Verbose
        /// <c>Route ladder base:</c> line when either changes. Returns true on a change.
        /// </summary>
        internal static bool RecordLadderBase(Route route, MissionRelaunchSchedule schedule, double currentUT)
        {
            if (!RouteLadderChain.ComputeRecord(route, schedule, currentUT,
                    out StationLadderBase b, out bool haveNext, out LadderLaunch next))
                return false;
            long baseCycle = b.Set ? b.Cycle : -1;
            double baseUT = b.Set ? b.LaunchUT : double.NaN;
            byte baseRung = b.Set ? b.Rung : (byte)0;
            long baseLaps = b.Set ? b.Laps : 0;
            double baseLap = b.Set ? b.CoastLapSeconds : 0.0;
            long nextCycle = haveNext ? next.Cycle : -1;
            double nextUT = haveNext ? next.LaunchUT : double.NaN;
            byte nextRung = haveNext ? next.Rung : (byte)0;
            long nextLaps = haveNext ? next.Laps : 0;
            double nextLap = haveNext ? next.CoastLapSeconds : 0.0;
            LadderWait[] baseWaits = b.Set ? b.Later : null;
            LadderWait[] nextWaits = haveNext ? next.Later : null;
            LadderCircling baseCircling = b.Set ? b.Circling : null, nextCircling = haveNext ? next.Circling : null;
            // With no base the route waits for its first launch, which is announced all the same:
            // a load must not derive it again from the floor, before the clock.
            if (b.Set && !Route.IsValidLadderPoint(baseCycle, baseUT, baseRung, true))
            {
                baseCycle = -1; baseUT = double.NaN; baseRung = 0; baseLaps = 0; baseLap = 0.0;
                nextCycle = -1; nextUT = double.NaN; nextRung = 0; nextLaps = 0; nextLap = 0.0;
                baseWaits = null; nextWaits = null;
                baseCircling = null; nextCircling = null;
            }
            bool same = route.LadderBaseCycle == baseCycle && SameUT(route.LadderBaseUT, baseUT)
                && route.LadderBaseRung == baseRung && route.LadderBaseLaps == baseLaps
                && route.LadderNextCycle == nextCycle && SameUT(route.LadderNextUT, nextUT)
                && route.LadderNextRung == nextRung && route.LadderNextLaps == nextLaps
                && route.LadderBaseCoastLapSeconds == baseLap && route.LadderNextCoastLapSeconds == nextLap
                && StationLadder.SameWaits(route.LadderBaseWaits, baseWaits)
                && StationLadder.SameWaits(route.LadderNextWaits, nextWaits)
                && LadderCircling.Same(route.LadderBaseCircling, baseCircling)
                && LadderCircling.Same(route.LadderNextCircling, nextCircling);
            if (same)
                return false;
            string was = RouteLadderChain.Format(route.LadderBaseCycle, route.LadderBaseRung,
                route.LadderBaseLaps, route.LadderBaseUT);
            route.LadderBaseCycle = baseCycle;
            route.LadderBaseUT = baseUT;
            route.LadderBaseRung = baseRung;
            route.LadderBaseLaps = baseLaps;
            route.LadderBaseCoastLapSeconds = baseLap;
            route.LadderNextCycle = nextCycle;
            route.LadderNextUT = nextUT;
            route.LadderNextRung = nextRung;
            route.LadderNextLaps = nextLaps;
            route.LadderNextCoastLapSeconds = nextLap;
            route.LadderBaseWaits = baseWaits;
            route.LadderNextWaits = nextWaits;
            route.LadderBaseCircling = baseCircling;
            route.LadderNextCircling = nextCircling;
            ParsekLog.Verbose(Tag,
                $"Route ladder base: route {ShortIdForLog(route)} base " +
                $"{RouteLadderChain.Format(baseCycle, baseRung, baseLaps, baseUT)} (was {was}) " +
                $"next {RouteLadderChain.Format(nextCycle, nextRung, nextLaps, nextUT)} " +
                (baseWaits != null || nextWaits != null
                    ? $"waits base=[{StationLadder.FormatWaits(baseWaits)}] next=[{StationLadder.FormatWaits(nextWaits)}] "
                    : "") +
                (baseCircling != null || nextCircling != null
                    ? $"circling base=[{LadderCircling.Format(baseCircling)}] next=[{LadderCircling.Format(nextCircling)}] "
                    : "") +
                $"consumed={RouteLadderChain.ConsumedCursor(route).ToString(IC)} " +
                $"at ut={currentUT.ToString("R", IC)}");
            return true;
        }

        private static bool SameUT(double a, double b)
            => (double.IsNaN(a) && double.IsNaN(b)) || a == b;

        /// <summary>Clamps one consumed cursor into [lo, hi]; -1 (never fired) stays. Pure.</summary>
        private static long ClampCursor(long cursor, long lo, long hi, ref int moved)
        {
            if (cursor < 0)
                return cursor;
            long clamped = cursor < lo ? lo : (cursor > hi ? hi : cursor);
            if (clamped != cursor)
                moved++;
            return clamped;
        }

        /// <summary>
        /// The newest cycle of <paramref name="unit"/>'s clock whose dock has passed at
        /// <paramref name="ut"/>: the route's own dock on a single-stop route, the FIRST in-span
        /// stop dock on a multi-stop one (a cycle is owed or consumed whole from its first
        /// window). -1 before the first such dock, or when no dock lies in the span
        /// (<paramref name="inSpan"/> false). Shared with <see cref="SeedPendingCursors"/>. Pure.
        /// </summary>
        internal static long NewestPassedCycleDockIndex(
            Route route, GhostPlaybackLogic.LoopUnit unit, double ut, out bool inSpan)
        {
            inSpan = false;
            if (route == null)
                return -1L;
            double firstDockUT = FirstDockInSpanUT(route, unit);
            if (double.IsNaN(firstDockUT))
                return -1L;
            inSpan = true;
            return RouteLoopClock.DockCycleIndexAt(unit, firstDockUT, ut);
        }

        // The recorded dock a cycle is owed from; NaN when none lies in the span.
        private static double FirstDockInSpanUT(Route route, GhostPlaybackLogic.LoopUnit unit)
        {
            if (route.Stops == null || route.Stops.Count <= 1)
                return RouteLoopClock.IsDockUTInSpan(unit, route.RecordedDockUT) ? route.RecordedDockUT : double.NaN;
            double firstDockUT = double.PositiveInfinity;
            for (int i = 0; i < route.Stops.Count; i++)
            {
                RouteStop s = route.Stops[i];
                if (s != null && RouteLoopClock.IsDockUTInSpan(unit, s.RecordedDockUT)
                    && s.RecordedDockUT < firstDockUT)
                    firstDockUT = s.RecordedDockUT;
            }
            return double.IsPositiveInfinity(firstDockUT) ? double.NaN : firstDockUT;
        }

        /// <summary>
        /// (M5 D6) Applies the tick's window-basis transition to
        /// <paramref name="route"/>: evaluates the pure
        /// <see cref="RouteLoopClock.EvaluateWindowBasisTransition"/> decision
        /// from the persisted flip-detector marker + the derived
        /// <paramref name="basis"/>, and on a flip RE-BASELINES the cycle
        /// cursors between the flat and window index spaces:
        /// <list type="bullet">
        ///   <item><b>Engage</b> (marker false, basis ReaimWindows): set the
        ///     marker, reset the anchor, and re-baseline
        ///     <see cref="Route.LastObservedLoopCycleIndex"/> to the current
        ///     dock cycle index MINUS ONE (per-stop
        ///     <c>LastFiredCycleIndex</c> re-baselined the same way against each
        ///     stop's OWN dock UT) - exactly the CURRENT window is left owed, so
        ///     the first crossing after engage still delivers via D3 anchor
        ///     adoption. Without this, a stale flat-space cursor (large: flat
        ///     cadence = days) exceeds every future synodic index (small:
        ///     ~synodic cadence) and <c>TryGetOwedDockCrossing</c> never emits
        ///     again - a PERMANENT silent skip (review C6, the blocker).</item>
        ///   <item><b>Decline</b> (marker true, basis NOT ReaimWindows): clear
        ///     the marker, reset the anchor, and re-baseline the cursors to the
        ///     CURRENT dock cycle index in the new (flat) space with NO fire
        ///     this tick - fail-closed: a stale window-space cursor compared
        ///     against flat indices reads as a huge owed jump and would fire a
        ///     delivery the player never scheduled (the mis-fire the milestone
        ///     forbids). The whole warp span is consumed without a fire by
        ///     design (a decline is a property of the BUILD, not a window).</item>
        /// </list>
        /// Per-stop snap values are computed against each stop's OWN
        /// <c>RecordedDockUT</c> (falling back to the route-level dock UT for a
        /// stop without one) so no stop is left owed (Decline) / more than the
        /// current window owed (Engage) regardless of where the tick lands
        /// between docks. Cold-load belt (BUG-F class): never evaluates at
        /// <paramref name="currentUT"/> &lt;= 0. Returns the applied kind
        /// (<see cref="WindowBasisTransitionKind.None"/> when nothing changed).
        /// Wired into <see cref="PrepareLoopRoute"/> (P2); internal static for
        /// direct xUnit coverage.
        /// </summary>
        internal static WindowBasisTransitionKind ApplyWindowBasisTransition(
            Route route, RouteWindowBasis basis, double loopUT, long cycleIndex, double currentUT,
            GhostPlaybackLogic.LoopUnit? flight = null)
        {
            // With several ships under way (flight) the newest one's phase does not say what has docked.
            long DockCycle(double dockUT) => flight?.Ships != null
                ? RouteLoopClock.DockCycleIndexAt(flight.Value, dockUT, currentUT)
                : RouteLoopClock.ComputeDockCycleIndex(loopUT, cycleIndex, dockUT);

            if (route == null)
                return WindowBasisTransitionKind.None;

            // Cold-load belt: Planetarium UT 0 means "not a real tick yet"
            // (BUG-F class). The production Update accumulator never delivers a
            // UT<=0 tick, but the transition re-baseline is destructive enough
            // to warrant the explicit gate here too.
            if (currentUT <= 0.0)
            {
                ParsekLog.VerboseRateLimited(Tag, "basis-transition-ut0-" + route.Id,
                    $"WindowBasis: route {ShortIdForLog(route)} transition evaluation skipped " +
                    $"at ut={currentUT.ToString("R", IC)} (cold-load gate)", 5.0);
                return WindowBasisTransitionKind.None;
            }

            WindowBasisTransitionKind kind = RouteLoopClock.EvaluateWindowBasisTransition(
                route.ReaimWindowBasisEngaged, basis);
            if (kind == WindowBasisTransitionKind.None)
                return kind;

            long prevObserved = route.LastObservedLoopCycleIndex;
            long prevAnchor = route.WindowAnchorCycleIndex;
            long routeDockCycle = DockCycle(route.RecordedDockUT);

            // Engage owes exactly the current window (dock - 1); Decline consumes
            // the current index (dock) so nothing is owed this tick. FLOOR at -1
            // ("nothing consumed yet"): before the FIRST dock of the phase
            // anchor's window 0 has passed, ComputeDockCycleIndex reports -1 and
            // an unfloored Engage would set -2, making a nonexistent "window -1"
            // owed and firing PRE-dock.
            long offset = kind == WindowBasisTransitionKind.Engage ? -1L : 0L;
            long rebased = routeDockCycle + offset;
            if (rebased < -1L)
                rebased = -1L;
            route.WindowAnchorCycleIndex = -1;
            route.ReaimWindowBasisEngaged = kind == WindowBasisTransitionKind.Engage;
            // Warp catch-up (plan-route-warp-catch-up.md 4.2, kind 2): the re-baseline keeps
            // the anchor and moves the cursors into another index space, so it asks for a
            // seed. Over a Decline and a single-stop Engage the seed moves nothing; over a
            // multi-stop Engage it raises a stop whose dock this cycle has not passed by one
            // cycle, so the cycle is owed whole.
            MarkCursorSeedPending(route,
                kind == WindowBasisTransitionKind.Engage ? "basis-engage" : "basis-decline");

            // Per-stop cursors re-baseline against each stop's OWN dock phase so
            // the multi-stop sub-gates land in the same index space (a stop
            // without a per-stop dock UT - the single-stop shape - snaps against
            // the route-level dock).
            int stopsSnapped = 0;
            RunShift runs = RunsBeforeShift(route);
            route.LastObservedLoopCycleIndex = rebased;
            long newestBegun = -1L;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
            {
                RouteStop s = route.Stops[i];
                if (s == null) continue;
                double stopDockUT = s.RecordedDockUT >= 0.0 ? s.RecordedDockUT : route.RecordedDockUT;
                long stopDockCycle = DockCycle(stopDockUT);
                newestBegun = Math.Max(newestBegun, stopDockCycle);
                long stopRebased = stopDockCycle + offset;
                if (stopRebased < -1L)
                    stopRebased = -1L;
                s.LastFiredCycleIndex = stopRebased;
                stopsSnapped++;
            }
            for (int i = 0; runs != null && i < runs.Cycles.Length; i++)
                runs.Cycles[i] = newestBegun;
            KeepRuns(route, runs, newestBegun);

            ParsekLog.Info(Tag,
                $"WindowBasis: route {ShortIdForLog(route)} {(kind == WindowBasisTransitionKind.Engage ? "ENGAGED" : "DECLINED")} " +
                $"ReaimWindows basis (basis={basis}) - re-baselined into {(kind == WindowBasisTransitionKind.Engage ? "window" : "flat")} space: " +
                $"lastObserved {prevObserved.ToString(IC)}->{route.LastObservedLoopCycleIndex.ToString(IC)} " +
                $"(dockCycleIdx={routeDockCycle.ToString(IC)}) anchor {prevAnchor.ToString(IC)}->-1 " +
                $"stopsSnapped={stopsSnapped.ToString(IC)} at ut={currentUT.ToString("R", IC)}");

            // Thrash diagnostic: >2 transitions for one route in a session means
            // the builder verdict is alternating (degraded bodyInfo flicker, a
            // mutating tree, or a bug) - Warn once per route per threshold cross.
            windowBasisTransitionCounts.TryGetValue(route.Id ?? string.Empty, out int count);
            count++;
            windowBasisTransitionCounts[route.Id ?? string.Empty] = count;
            if (count > 2)
            {
                ParsekLog.WarnRateLimited(Tag, "basis-thrash-" + route.Id,
                    $"WindowBasis: route {ShortIdForLog(route)} has flipped basis {count.ToString(IC)} times " +
                    "this session - builder verdict thrash (degraded bodyInfo / mutating tree?)", 30.0);
            }
            return kind;
        }

        /// <summary>
        /// (M4a A3) Emits ONE window of a multi-stop cycle: the pickup half (when
        /// the stop carries a witnessed pickup manifest) then the delivery half
        /// (when the stop carries a delivery manifest), under the cycle's shared
        /// <paramref name="cycleId"/> and this window's <paramref name="stopIndex"/>.
        /// The pickup-before-delivery order mirrors the single-stop
        /// <see cref="EmitLoopCycle"/> (endpoint DEBIT before endpoint CREDIT so a
        /// same-resource deliver+pickup nets without a phantom clamp).
        ///
        /// <para><b>CompletedCycles is NOT bumped here.</b> Every multi-stop window
        /// passes <c>bumpCompletedCycle=false</c> to <see cref="ApplyDelivery"/>;
        /// the once-per-cycle bump is owned by
        /// <see cref="FlyMultiStopWindow"/> (fired after the last window,
        /// independent of which half a window emits), so a pickup-only last window
        /// still completes the cycle.</para>
        /// </summary>
        private static void EmitMultiStopWindow(
            Route route, double currentUT, IRouteRuntimeEnvironment env,
            string cycleId, int stopIndex, out bool windowEmitted)
        {
            windowEmitted = false;

            // Pickup half (endpoint DEBIT first). A pure-delivery stop has no pickup
            // manifest and skips this. M4b B3 LIFTED the M4a defer: each pickup
            // window's source debit now fires here via EmitPickupHalf (PendingStopIndex
            // is driven to THIS window's stop index by the caller, so ResolveCycleStop
            // resolves THIS stop's PickupManifest), under the windowed C-2 replay key
            // IsPickupAlreadyLogged((RouteId, cycleId, stopIndex)) - so a >1
            // source-debiting (pickup) multi-window run fires each window's source
            // debit at its own dock phase, idempotent per window across reload. The
            // single bidirectional M3a window is byte-behaviour-identical (its single
            // pickup stop still fires exactly this path). The reserve/release escrow
            // (ReserveCycleEscrow at dispatch / ReleaseWindowEscrow inside EmitPickupHalf)
            // holds each window's source contribution between dispatch and its debit.
            if (RouteHasPickupManifest(route))
            {
                EmitPickupHalf(route, currentUT, env, cycleId);
                windowEmitted = true;
            }

            // Delivery half (endpoint CREDIT). Skip for a stop with no delivery
            // manifest (the per-window event-log guard inside ApplyDelivery keys on
            // (routeId, cycleId, stopIndex), so window 0's row never suppresses
            // window 1). bumpCompletedCycle=false for EVERY multi-stop window — the
            // cycle-complete bump is fired once by the caller.
            if (RouteHasDeliveryManifest(route))
            {
                var deliveryApplier = DeliveryApplierForTesting;
                if (deliveryApplier != null)
                {
                    PayForRecordedDelivery(route, currentUT, env, cycleId, stopIndex);
                    deliveryApplier(route, currentUT, env);
                }
                else
                    ApplyDelivery(route, currentUT, env, bumpCompletedCycle: false);
                windowEmitted = true;
            }
        }
    }
}
