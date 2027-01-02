using System;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// (M-MIS-11 item 3) Semantic type of a span-clock <c>cycleIndex</c>. The raw
    /// <c>long</c> out of <see cref="GhostPlaybackLogic.TryComputeSpanLoopUT"/>
    /// means two different things depending on the unit, distinguished only by
    /// <c>unit.RelaunchSchedule != null</c>; this enum names the distinction at
    /// the RouteLoopClock/emitter layer so consumers cannot misread one as the
    /// other. Logistics M5's "CadenceMultiplier as a modulo on the
    /// scheduled-launch index" builds on this seam.
    /// </summary>
    internal enum CycleIndexKind
    {
        /// <summary>
        /// Flat-cadence index: <c>cycleIndex = floor((currentUT - PhaseAnchorUT)
        /// / clampedCadence)</c> (the uniform span-clock branch). Cycle START UTs
        /// obey the uniform arithmetic <c>PhaseAnchorUT + k * cadence</c>. NOTE:
        /// a RE-AIM unit (<see cref="GhostPlaybackLogic.LoopUnit.ReaimSchedule"/>
        /// valid, <see cref="GhostPlaybackLogic.LoopUnit.RelaunchSchedule"/> null
        /// BY CONSTRUCTION - the builder's re-aim branch sets
        /// <c>relaunchSchedule = null</c>) classifies Flat: its runtime index
        /// comes out of the same uniform branch over the synodic cadence, and
        /// that flat index doubles as the synodic window index
        /// (<c>ReaimPlaybackResolver</c>: <c>windowIndex = cycleIndex</c>), so
        /// the uniform per-CYCLE arithmetic stays valid. The within-cycle PHASE
        /// mapping of a re-aim unit is still non-identity (loiter cuts / holds),
        /// which is why <see cref="RouteLoopClock.TryComputeSecondsToNextDockCrossing"/>
        /// gates on <see cref="GhostPlaybackLogic.LoopUnit.LoiterCuts"/>
        /// separately - Flat kind alone does not license the naive dock-UT
        /// formula.
        /// </summary>
        Flat = 0,

        /// <summary>
        /// Scheduled-launch index: <c>cycleIndex = sIdx</c> resolved by
        /// <c>MissionRelaunchSchedule.TryResolveActiveLaunch</c> (the zero-drift
        /// non-uniform schedule branch). Launch UTs are NON-uniform; the flat
        /// arithmetic <c>PhaseAnchorUT + k * cadence</c> is INVALID for this
        /// kind - resolve launch UTs through the schedule only.
        /// </summary>
        Scheduled = 1,
    }

    /// <summary>
    /// (M5 D1) Route-side WINDOW-BASIS classification of a resolved loop unit -
    /// the RENDER-WINDOW semantics question ("which mechanism spaces the rendered
    /// launch windows, and who consumed the route's CadenceMultiplier N?"), which
    /// is a DIFFERENT question from <see cref="CycleIndexKind"/>'s index
    /// arithmetic (a re-aim unit deliberately classifies
    /// <see cref="CycleIndexKind.Flat"/> - truthful for the index math - while
    /// its windows are synodic). Derived per tick from the resolved unit by
    /// <see cref="RouteLoopClock.DeriveWindowBasis"/>; NEVER persisted (the
    /// persisted <c>Route.ReaimWindowBasisEngaged</c> marker is flip-detector
    /// memory only, not a basis cache).
    /// </summary>
    internal enum RouteWindowBasis
    {
        /// <summary>No schedule mechanism: the uniform flat cadence
        /// (<c>DispatchInterval = N x TransitDuration</c>) spaces the windows, so
        /// N is FULLY consumed by the cadence itself. The v0 same-body path and
        /// the honest fallback for a declined cross-parent build (M5 D7). The
        /// route-side residual modulo is OFF.</summary>
        FlatInterval = 0,

        /// <summary>Same-parent zero-drift <c>MissionRelaunchSchedule</c>
        /// (identical population to <see cref="CycleIndexKind.Scheduled"/>). The
        /// Missions-side schedule generator already throttles launches to
        /// <c>minSpacing = cadence = DispatchInterval</c>, so N is FULLY consumed
        /// Missions-side and the scheduled-launch index <c>sIdx</c> indexes the
        /// THROTTLED list: the residual modulo is 1 (every rendered launch
        /// delivers; a route-side modulo on <c>sIdx</c> would double-apply N).</summary>
        ZeroDriftSchedule = 1,

        /// <summary>Cross-parent re-aim: a supported <c>ReaimMissionPlan</c> +
        /// valid synodic <c>ReaimWindowSchedule</c> (the builder discarded the
        /// route's <c>DispatchInterval</c> on this path and renders EVERY synodic
        /// window), so N survives as the route-side residual modulo on the
        /// window index: deliver every Nth rendered window (M5 D2).</summary>
        ReaimWindows = 2,
    }

    /// <summary>
    /// How <see cref="RouteLoopClock.TryGetDockInstant"/> resolved a window's instant
    /// (docs/dev/done/plans/plan-route-warp-catch-up.md 4.1).
    /// </summary>
    internal enum DockInstantMethod
    {
        /// <summary>Not resolved (the refusal says why).</summary>
        None = 0,

        /// <summary>The uniform arithmetic of a flat unit with no cut, hold, schedule or
        /// descent trigger: <c>PhaseAnchorUT + k * clampedCadence + (dock - SpanStartUT)</c>.</summary>
        ClosedForm = 1,

        /// <summary>Bisection on <see cref="RouteLoopClock.TryGetRouteLoopState"/>, the
        /// clock the ghost is drawn on, for every other unit.</summary>
        Bisection = 2,

        /// <summary>The direct form of a station ladder unit (lock plan 4.6 item 6): the cycle's
        /// ladder launch plus the recorded dock offset, checked against the drawn clock.</summary>
        Ladder = 3,
    }

    /// <summary>
    /// Why <see cref="RouteLoopClock.TryGetDockInstant"/> resolved no instant.
    /// </summary>
    internal enum DockInstantRefusal
    {
        None = 0,

        /// <summary>The recorded dock lies outside the unit's span: that window never fires.</summary>
        DockOutOfSpan = 1,

        /// <summary>A cycle below 0 has no dock.</summary>
        NegativeCycle = 2,

        /// <summary>The span is empty or inverted: the clock never resolves.</summary>
        DegenerateSpan = 3,

        /// <summary>The bracket is NaN, inverted, or (for a bisection) not finite.</summary>
        BadBracket = 4,

        /// <summary>The cycle's dock is not reached by the bracket's high end.</summary>
        NotReachedByHigh = 5,

        /// <summary>The cycle's dock is already reached at the bracket's low end, so the
        /// instant lies at or before it and the bracket cannot place it.</summary>
        ReachedAtOrBeforeLow = 6,
    }

    /// <summary>
    /// (M5 D6) Basis-flip transition decision for one tick, produced by the pure
    /// <see cref="RouteLoopClock.EvaluateWindowBasisTransition"/> from the
    /// persisted flip-detector marker + the tick's derived basis. The
    /// orchestrator-side applier owns the actual field re-baselines.
    /// </summary>
    internal enum WindowBasisTransitionKind
    {
        /// <summary>Steady state - marker and basis agree; nothing to do.</summary>
        None = 0,

        /// <summary>Marker false, basis <see cref="RouteWindowBasis.ReaimWindows"/>:
        /// the build (re-)engaged re-aim. Re-baseline the cycle cursors DOWN into
        /// window space (<c>dockCycleIndex - 1</c>: exactly the current window owed)
        /// and reset the anchor, else a stale flat-space cursor exceeds every
        /// future synodic index and the route silently never delivers again
        /// (review C6, the permanent-skip blocker).</summary>
        Engage = 1,

        /// <summary>Marker true, basis NOT <see cref="RouteWindowBasis.ReaimWindows"/>:
        /// the build declined to faithful. Re-baseline the cycle cursors to the
        /// CURRENT index in the new space with NO fire this tick (fail-closed),
        /// clear the marker, reset the anchor - a stale window-space cursor
        /// compared against flat indices reads as a huge owed jump and would fire
        /// a delivery the player never scheduled.</summary>
        Decline = 2,
    }

    /// <summary>
    /// Loop-clock crossing detector for Supply Routes (design §0.4 / §0.5; plan
    /// Phase 4). Wraps the LOCKED Missions seam
    /// <see cref="GhostPlaybackLogic.TryComputeSpanLoopUT"/> so the route's
    /// dispatch PHASE is driven by the same span clock that renders the ghost,
    /// keeping the rendered loop and the delivery fire in lock-step.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The backing-mission <see cref="GhostPlaybackLogic.LoopUnit"/> is built with the
    /// SAME <c>bodyInfo</c> the render seams use (DEL-1:
    /// <c>FlightGlobalsBodyInfo.Instance</c>, not <c>null</c>), so the delivery clock
    /// phase-locks exactly as the rendered ghost. The clock also passes the unit's OWN
    /// relaunch schedule (<see cref="GhostPlaybackLogic.LoopUnit.RelaunchSchedule"/>)
    /// and loiter cuts (<see cref="GhostPlaybackLogic.LoopUnit.LoiterCuts"/>) straight
    /// through into <see cref="GhostPlaybackLogic.TryComputeSpanLoopUT"/> (Phase 6
    /// hardening). Behaviour by scenario:
    /// <list type="bullet">
    ///   <item><b>Same-body suborbital / atmospheric</b> (rover to base): the Missions
    ///     layer emits no rotation constraint, so there is no phase-lock,
    ///     <c>RelaunchSchedule</c> / <c>LoiterCuts</c> are <c>null</c>, the cadence is
    ///     the raw <c>DispatchInterval</c>, and the span is UNCOMPRESSED (the recorded
    ///     dock UT maps directly into <c>[spanStart, spanEnd]</c>).</item>
    ///   <item><b>Same-body orbital</b> (tanker to LKO station): the run launches from a
    ///     rotating body and reaches its orbit, so the Missions layer emits a launch-pad
    ///     rotation constraint; the unit's <c>PhaseAnchorUT</c> snaps to the next
    ///     launch-pad window and <c>CadenceSeconds</c> quantizes up to a multiple of the
    ///     rotation period -- the SAME values the ghost renders on, so delivery fires on
    ///     the relaunch UTs the player sees (the DEL-1 fix; before it the
    ///     <c>bodyInfo:null</c> delivery clock over-fired at the raw interval).</item>
    ///   <item><b>Inter-body</b> (M5, BUILT): the unit carries either the
    ///     same-parent zero-drift <see cref="MissionRelaunchSchedule"/> or the
    ///     cross-parent re-aim synodic schedule built by the locked Missions
    ///     layer, and delivery fires on the SAME rendered windows through this
    ///     passthrough, with <c>Route.CadenceMultiplier</c> applied as the
    ///     RESIDUAL window modulo (<see cref="ResolveResidualCadence"/> /
    ///     <see cref="DeriveWindowBasis"/>).</item>
    /// </list>
    /// All consumed fields are READ-ONLY (no Missions/engine file is edited). Phase 5's
    /// <c>RouteBuilder</c> clamps <c>DispatchInterval &gt;= backingMissionSpan</c> and
    /// the DEL-2 dock-phase gate fires once per cycle, so ONE dock crossing equals ONE
    /// dispatch cycle regardless of whether the cadence was phase-locked.
    /// </para>
    /// <para>
    /// <b>cadence == span vs cadence &gt; span.</b> When the dispatch interval
    /// equals the span the clock never idles: every UT inside a cycle reports a
    /// loopUT strictly inside the span (or the rolled-back final frame at the
    /// back-to-back boundary), and <paramref name="isInInterCycleTail"/> is always
    /// false. When the dispatch interval EXCEEDS the span (the common v0 case,
    /// since the clamp is <c>&gt;=</c>), the clock parks at <c>spanEnd</c> for the
    /// tail of each cycle: the vessel has already arrived/undocked and nothing is
    /// in transit, so <paramref name="isInInterCycleTail"/> is true there and the
    /// crossing detector ignores those parked samples (no re-fire while parked).
    /// </para>
    /// <para>
    /// Reads only the route store surface + the route-owned
    /// <see cref="GhostPlaybackLogic.LoopUnit"/> accessors (consumed READ-ONLY),
    /// so it sits outside the ERS/ELS grep gate (mirrors
    /// <see cref="RouteGhostDriverSelector"/> / <see cref="RouteTreeGuard"/>).
    /// </para>
    /// </remarks>
    internal static class RouteLoopClock
    {
        private const string Tag = "Route";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// (M-MIS-11 item 2) The owed-dock-crossing emitter result: the cycle
        /// whose recorded-dock phase has most recently been reached/passed
        /// (<see cref="DockCycleIndex"/>, the fire-once snap-forward target) plus
        /// the semantic kind of that index (<see cref="Kind"/>, item 3). Emitted
        /// by <see cref="TryGetOwedDockCrossing"/>; consumed by the orchestrator's
        /// single-stop path (fire once for <see cref="DockCycleIndex"/>, snap the
        /// route marker to it), its multi-stop path (per-stop owed cycles feed the
        /// lowest-owed-cycle cMin selection), and by <see cref="IsDockCrossing"/>
        /// (the pre-M-MIS-11 predicate shape, kept as a thin wrapper so existing
        /// consumers and tests are byte-identical).
        /// </summary>
        internal readonly struct OwedDockCrossing
        {
            internal OwedDockCrossing(long dockCycleIndex, CycleIndexKind kind)
            {
                DockCycleIndex = dockCycleIndex;
                Kind = kind;
            }

            /// <summary>The 0-based cycle whose dock instant has most recently
            /// been reached/passed (<see cref="ComputeDockCycleIndex"/>). On a
            /// warp tick that jumps several cycles this is the HIGHEST cycle
            /// whose dock passed - the caller fires ONCE and snaps its
            /// last-observed marker to this, never replaying skipped cycles.
            /// Populated even when no crossing is owed (the caller's diagnostics
            /// log it on the no-crossing path).</summary>
            internal long DockCycleIndex { get; }

            /// <summary>Semantic kind of <see cref="DockCycleIndex"/> (item 3):
            /// flat-cadence counter vs zero-drift scheduled-launch index. See
            /// <see cref="CycleIndexKind"/> for the re-aim classification.</summary>
            internal CycleIndexKind Kind { get; }
        }

        /// <summary>
        /// (M-MIS-11 item 3) Derives the semantic kind of the unit's span-clock
        /// cycle index. Scheduled iff the unit carries a zero-drift
        /// <see cref="GhostPlaybackLogic.LoopUnit.RelaunchSchedule"/> (the branch
        /// of <see cref="GhostPlaybackLogic.TryComputeSpanLoopUT"/> that returns
        /// <c>sIdx</c> from <c>TryResolveActiveLaunch</c>); Flat otherwise -
        /// INCLUDING re-aim units, whose <c>ReaimSchedule</c> shapes the anchor /
        /// synodic cadence at BUILD time while the runtime index still resolves
        /// through the uniform flat branch (see the <see cref="CycleIndexKind.Flat"/>
        /// doc for why that is the truthful classification). Pure.
        /// </summary>
        internal static CycleIndexKind DeriveCycleIndexKind(GhostPlaybackLogic.LoopUnit unit)
        {
            return unit.Launches.IsListed ? CycleIndexKind.Scheduled : CycleIndexKind.Flat;
        }

        /// <summary>
        /// Resolves the route's loop-clock state at <paramref name="currentUT"/>
        /// from its backing-mission <paramref name="unit"/>. Pass-through to
        /// <see cref="GhostPlaybackLogic.TryComputeUnitLoopUT(in GhostPlaybackLogic.LoopUnit, double, out double, out long, out bool)"/>,
        /// the clock the RENDER side draws the same <see cref="GhostPlaybackLogic.LoopUnit"/> on.
        ///
        /// <para>ONE UNIT, ONE CLOCK, and that is the contract this method exists to
        /// hold. The span clock FREEZES <paramref name="loopUT"/> for the duration of
        /// an engaged hold and pays the frozen seconds back out of the cycle, so a
        /// caller that forwarded only the schedule and the cuts ran a DIFFERENT clock
        /// from the one the ghost is rendered on: the delivery clock's loopUT ran
        /// ahead of the rendered one by the held seconds and the cycle index a dock
        /// crossing is attributed to could be off by one (todo entry
        /// ROUTE-DELIVERY-CLOCK-OMITS-THE-HOLD-ARGS). Byte-identical for every v0
        /// same-body route - a faithful backing mission (<c>bodyInfo = null</c>)
        /// leaves every hold field zero / NaN, which is what the defaults were - so
        /// the change is live only on the hold-carrying / launch-aligned population
        /// the re-aim work produces.</para>
        ///
        /// <para>The settings are read off the unit in one place,
        /// <see cref="GhostPlaybackLogic.ComputeUnitLoopFrame"/>, which the render side asks too, so a new
        /// setting of the clock reaches both. <c>RouteLoopClockHoldArgWiringTests</c> pins that the
        /// settings <see cref="DescribeHoldArgs"/> names are the ones the clock takes.</para>
        ///
        /// <para>Returns false on the same early-return conditions as the inner clock
        /// (degenerate span, <paramref name="currentUT"/> before the first loop copy's launch,
        /// which is the phase anchor except for a launch-held unit's early cycle 0,
        /// or — with a non-null schedule — before the first scheduled launch) with
        /// <paramref name="cycleIndex"/> = 0 and
        /// <paramref name="isInInterCycleTail"/> = false.</para>
        /// </summary>
        /// <param name="unit">The route's backing-mission loop unit (read-only).</param>
        /// <param name="currentUT">Game UT.</param>
        /// <param name="loopUT">Recorded UT inside <c>[spanStart, spanEnd]</c> the
        /// loop is currently playing.</param>
        /// <param name="cycleIndex">0-based span-clock cycle index. With the
        /// Phase 5 <c>DispatchInterval &gt;= span</c> clamp this equals the
        /// dispatch cycle index (one crossing == one cycle).</param>
        /// <param name="isInInterCycleTail">True when the clock is parked at
        /// <c>spanEnd</c> waiting for the next cycle (cadence &gt; span tail);
        /// false at every play sample and both early-return paths.</param>
        internal static bool TryGetRouteLoopState(
            GhostPlaybackLogic.LoopUnit unit,
            double currentUT,
            out double loopUT,
            out long cycleIndex,
            out bool isInInterCycleTail)
        {
            if (unit.Ships != null)
                return TryGetNewestShipState(unit.Ships, currentUT, out loopUT, out cycleIndex, out isInInterCycleTail);
            bool ok = GhostPlaybackLogic.TryComputeUnitLoopUT(
                unit, currentUT, out loopUT, out cycleIndex, out isInInterCycleTail);
            // The parked tail is the span end put back through the cuts and holds, whose rounding
            // can land just short of it; a dock that IS the span end (a route's last one) would
            // then not count until the next launch.
            if (ok && isInInterCycleTail)
                loopUT = unit.SpanEndUT;
            if (!ok || !unit.HasDescentTrigger)
                return ok;

            // A descent-trigger unit renders its descent / docking-approach clip off a
            // re-anchored head, not the span clock (GhostPlaybackLogic.ResolveTrackingStationSampleUT's
            // descent branch). The delivery clock follows that head, so cargo lands when the
            // ghost lands or docks, not when the raw clock passes the recorded dock UT.
            double siteAlignOffset = GhostPlaybackLogic.ResolveDescentSiteAlignOffsetSeconds(unit, cycleIndex);
            double rawLoopUT = loopUT;
            loopUT = ResolveDescentDeliveryLoopUT(unit, currentUT, rawLoopUT, cycleIndex, siteAlignOffset);
            if (isInInterCycleTail && loopUT < unit.SpanEndUT)
                isInInterCycleTail = false;
            return true;
        }

        // A flight with several ships under way (LoopUnit.Ships): the state of the ship that left last, under the
        // flight's number of that launch.
        private static bool TryGetNewestShipState(
            GhostPlaybackLogic.FlightShips ships, double currentUT,
            out double loopUT, out long launch, out bool isInInterCycleTail)
        {
            loopUT = ships[0].SpanStartUT;
            launch = -1L;
            isInInterCycleTail = false;
            for (int s = 0; s < ships.Clocks; s++)
            {
                if (!TryGetRouteLoopState(ships[s], currentUT, out double own, out long cycle, out bool tail))
                    continue;
                if (cycle > ships.LastCycleOf(s))
                {
                    // Its last run before the hand-over is over.
                    cycle = ships.LastCycleOf(s);
                    own = ships[s].SpanEndUT;
                    tail = true;
                }
                if (cycle < 0L || ships.LaunchOf(s, cycle) <= launch)
                    continue;
                launch = ships.LaunchOf(s, cycle);
                loopUT = own;
                isInInterCycleTail = tail;
            }
            if (launch >= 0L)
                return true;
            launch = 0L;
            return false;
        }

        // The newest launch of a flight with several ships of which every launch up to it has docked there. A
        // later one that docks before an earlier one waits for it, so a cursor passes the launches in order.
        // A number no ship flies (one from before the further ships began to leave) is passed together with the
        // next launch that has one: counted as docked before that, it would stand behind a run still between
        // its stops.
        private static long NewestDockedShipLaunch(
            GhostPlaybackLogic.FlightShips ships, double recordedDockUT, double ut)
        {
            long ahead = long.MaxValue;
            for (int s = 0; s < ships.Clocks; s++)
            {
                long next = ships.LaunchOf(s, Math.Max(0L, DockCycleIndexAt(ships[s], recordedDockUT, ut) + 1L));
                // One that was not sent, for a later one is there before it, keeps nobody waiting.
                while (ships.Flies(s, next) && ships.IsOvertaken(next) && ships[s].Launches.LaunchUT((next - ships.LaunchOf(s, 0L)) / ships.Count) <= ut)
                    next += ships.Count;
                if (ships.Flies(s, next))
                    ahead = Math.Min(ahead, next);
            }
            long newest = ahead - 1L;
            while (newest >= 0L && !ships.TryGetShip(newest, out _, out _))
                newest--;
            return newest;
        }

        /// <summary>
        /// False for a launch number no ship flies: on a flight with several ships under way, one from
        /// before the further ships began to leave (<see cref="Route.ShipsFromUT"/>). Its windows bring
        /// nothing. Pure.
        /// </summary>
        internal static bool HasShip(in GhostPlaybackLogic.LoopUnit unit, long launch)
            => unit.Ships == null || unit.Ships.TryGetShip(launch, out _, out _);

        /// <summary>False for a launch the route sends no ship on: a number no ship flies (<see cref="HasShip"/>), or one that
        /// would miss a station of the flight (<see cref="LaunchTimings.LeavesOut"/>).</summary>
        internal static bool SendsShip(in GhostPlaybackLogic.LoopUnit unit, long launch)
            => HasShip(unit, launch) && !unit.Launches.LeavesOut(launch);

        /// <summary>The unit that flies launch <paramref name="launch"/> and that unit's own number of it:
        /// the ship's on a flight with several under way, else the unit itself. Pure.</summary>
        internal static GhostPlaybackLogic.LoopUnit UnitOfLaunch(
            in GhostPlaybackLogic.LoopUnit unit, long launch, out long ownLaunch)
        {
            if (unit.Ships != null && unit.Ships.TryGetShip(launch, out int ship, out ownLaunch))
                return unit.Ships[ship];
            ownLaunch = launch;
            return unit;
        }

        /// <summary>
        /// The delivery-side loop UT of a descent-trigger unit (re-aim looped arrival whose
        /// post-parking descent or docking approach is re-anchored to a rotation-aligned trigger,
        /// docs/dev/plans/reaim-descent-trigger.md). Mirrors the head the renderer plays:
        /// <list type="bullet">
        ///   <item>before the icon reaches the parking-orbit deorbit point (the descent phase is
        ///     Inert) the raw span-clock <paramref name="rawLoopUT"/> is returned unchanged;</item>
        ///   <item>from then on the head is <c>recordedDeorbitUT + (currentUT - triggerUT)</c>, the
        ///     same forward re-anchor the descent members and the transfer member's deorbit tail
        ///     render at, floored at the raw clock capped to the shifted conic end (so the value
        ///     never drops below what the loiter already showed) and capped at
        ///     <c>SpanEndUT</c>.</item>
        /// </list>
        /// A recorded dock UT inside the descent clip is therefore reached exactly when the
        /// rendered ghost reaches it, and a dock UT before the deorbit point is unaffected. The
        /// raw clock can run up to |captureShift| ahead of the rendered descent or up to one
        /// destination day behind it, which is how far cargo used to drift from the ghost.
        /// Returns <paramref name="rawLoopUT"/> for every non-descent unit, a negative cycle, or
        /// degenerate descent inputs (the renderer's own Inert collapse). Pure apart from the capture
        /// shift source's once-per-window Verbose line.
        /// </summary>
        internal static double ResolveDescentDeliveryLoopUT(
            GhostPlaybackLogic.LoopUnit unit,
            double currentUT,
            double rawLoopUT,
            long cycleIndex,
            double siteAlignOffsetSeconds = 0.0)
        {
            if (!unit.HasDescentTrigger || cycleIndex < 0)
                return rawLoopUT;

            // The window's applied capture shift, the one the drawn descent fires off (todo
            // REAIM-PARKING-SHIFT-ROUTE-DELIVERY): a faithful parking-path window applies 0.
            double captureShift = GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(unit, cycleIndex);
            Parsek.Reaim.DescentTrigger.DescentHeadPhase phase =
                Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead(
                    currentUT, cycleIndex, unit.PhaseAnchorForCycle(cycleIndex), unit.CadenceSeconds, unit.SpanStartUT,
                    unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                    unit.LoiterPeriodSeconds, captureShift, unit.LoiterCuts,
                    out _, siteAlignOffsetSeconds);
            if (phase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Inert)
                return rawLoopUT;

            Parsek.Reaim.DescentTrigger.ComputeDescentTiming(
                cycleIndex, unit.PhaseAnchorForCycle(cycleIndex), unit.CadenceSeconds, unit.SpanStartUT,
                unit.RecordedDeorbitUT, unit.DestinationBodyRotationPeriodSeconds,
                captureShift, unit.LoiterCuts,
                out double conicEnd, out _, out double triggerUT, siteAlignOffsetSeconds);
            if (double.IsNaN(triggerUT) || double.IsNaN(conicEnd))
                return rawLoopUT;

            double head = unit.RecordedDeorbitUT + (currentUT - triggerUT);
            double floor = Math.Min(rawLoopUT, conicEnd);
            if (head < floor)
                head = floor;
            if (head > unit.SpanEndUT)
                head = unit.SpanEndUT;
            return head;
        }

        /// <summary>
        /// True when the unit carries ANY non-default hold / launch-alignment argument -
        /// i.e. when threading them can change what
        /// <see cref="TryGetRouteLoopState"/> resolves. Pure, and cheap enough to be the
        /// per-tick guard in front of <see cref="DescribeHoldArgs"/>: a v0 same-body
        /// route's faithful backing mission leaves every field at zero / NaN and this is
        /// a run of comparisons with no allocation.
        /// </summary>
        internal static bool CarriesHoldArgs(GhostPlaybackLogic.LoopUnit unit)
        {
            return unit.ArrivalHoldSeconds != 0.0
                || !double.IsNaN(unit.ArrivalHoldAtUT)
                || !double.IsNaN(unit.ArrivalAlignPeriodSeconds)
                || !double.IsNaN(unit.LaunchBodyRotationPeriodSeconds)
                || unit.LaunchHoldEngaged
                || !double.IsNaN(unit.RecordedSoiExitUT)
                || !double.IsNaN(unit.ArrivalJointSecondaryPeriodSeconds)
                || !double.IsNaN(unit.ArrivalJointSecondaryToleranceSeconds)
                || unit.ArrivalJointMaxWholeHoldPeriods != 0
                || unit.ArrivalTurnSource != null
                || unit.MoonLaunch != null
                || unit.PathClock != null;
        }

        /// <summary>
        /// The hold / launch-alignment arguments <see cref="TryGetRouteLoopState"/>
        /// forwards, in the order the span clock declares them. The arrival turn source is
        /// described by its text token (member id and plan digest), never by reference, so a
        /// rebuilt unit with the same source reads as no change. Pure and
        /// InvariantCulture (a unit test reads it), so an operator reading a KSP.log can
        /// see WHICH clock the delivery side ran without inferring it from the unit.
        /// </summary>
        internal static string DescribeHoldArgs(GhostPlaybackLogic.LoopUnit unit)
        {
            return "arrivalHoldSeconds=" + unit.ArrivalHoldSeconds.ToString("R", IC)
                + " arrivalHoldAtUT=" + unit.ArrivalHoldAtUT.ToString("R", IC)
                + " arrivalHoldAlignPeriod=" + unit.ArrivalAlignPeriodSeconds.ToString("R", IC)
                + " launchBodyRotationPeriod=" + unit.LaunchBodyRotationPeriodSeconds.ToString("R", IC)
                + " launchHoldEngaged=" + (unit.LaunchHoldEngaged ? "1" : "0")
                + " soiExitAtUT=" + unit.RecordedSoiExitUT.ToString("R", IC)
                + " arrivalJointSecondaryPeriod=" + unit.ArrivalJointSecondaryPeriodSeconds.ToString("R", IC)
                + " arrivalJointSecondaryTolerance=" + unit.ArrivalJointSecondaryToleranceSeconds.ToString("R", IC)
                + " arrivalJointMaxWholeHoldPeriods="
                + unit.ArrivalJointMaxWholeHoldPeriods.ToString(IC)
                + " arrivalTurnSource=" + (unit.ArrivalTurnSource?.Token ?? "none")
                + " moonLaunch=" + (unit.MoonLaunch != null ? unit.MoonLaunch.StartsAt : "none")
                + (unit.PathClock != null ? " " + unit.ReaimSchedule.Value.Paths.DescribeRoom() : string.Empty);
        }

        /// <summary>
        /// The change key for the hold-arg log line: the full description when the unit
        /// carries any hold, the constant <c>none</c> otherwise. Keeping the common case
        /// allocation-free is the whole reason this is separate from
        /// <see cref="DescribeHoldArgs"/> - the caller is a per-tick route evaluation.
        /// </summary>
        internal static string HoldArgsChangeKey(GhostPlaybackLogic.LoopUnit unit)
        {
            return CarriesHoldArgs(unit) ? DescribeHoldArgs(unit) : "none";
        }

        /// <summary>
        /// True when <paramref name="recordedDockUT"/> lies within the unit's
        /// uncompressed span <c>[SpanStartUT, SpanEndUT]</c>. v0 maps the recorded
        /// dock UT directly into the span (no compression), so a dock UT outside
        /// the span means the delivery binding does not fall inside the rendered
        /// <c>[launch .. undock]</c> window and no crossing can ever fire.
        /// </summary>
        internal static bool IsDockUTInSpan(GhostPlaybackLogic.LoopUnit unit, double recordedDockUT)
        {
            return recordedDockUT >= unit.SpanStartUT && recordedDockUT <= unit.SpanEndUT;
        }

        /// <summary>
        /// The 0-based cycle whose recorded-dock PHASE has most recently been
        /// reached/passed at the current sample (DEL-2). Within a cycle the
        /// span clock's <paramref name="loopUT"/> climbs monotonically from
        /// <c>spanStart</c> toward <c>spanEnd</c>; the dock instant of that cycle
        /// is crossed once <paramref name="loopUT"/> reaches
        /// <paramref name="recordedDockUT"/>. So:
        /// <list type="bullet">
        ///   <item>if <paramref name="loopUT"/> &gt;= <paramref name="recordedDockUT"/>
        ///     the CURRENT cycle's dock has been reached -&gt; its
        ///     <paramref name="cycleIndex"/> (this also covers the parked
        ///     cadence &gt; span tail, where <c>loopUT == spanEnd &gt;= dock</c>,
        ///     and the cadence == span back-to-back boundary frame at
        ///     <c>spanEnd</c>);</item>
        ///   <item>otherwise the clock is still BEFORE this cycle's dock (early in
        ///     the cycle, ghost just launching) -&gt; the most recently DOCKED cycle
        ///     is the PRIOR one, <paramref name="cycleIndex"/> - 1.</item>
        /// </list>
        /// The span-membership of the dock is enforced separately (see
        /// <see cref="IsDockUTInSpan"/> / <see cref="IsDockCrossing"/>); a dock UT
        /// outside the span never produces a fire. Pure: no logging.
        /// </summary>
        internal static long ComputeDockCycleIndex(double loopUT, long cycleIndex, double recordedDockUT)
        {
            return loopUT >= recordedDockUT ? cycleIndex : cycleIndex - 1;
        }

        /// <summary>
        /// Pure dock-phase crossing predicate (plan Phase 4 task 2, retuned for
        /// DEL-2). A crossing is confirmed when BOTH:
        /// <list type="bullet">
        ///   <item><see cref="IsDockUTInSpan"/> for
        ///     <paramref name="recordedDockUT"/> (the delivery binding falls inside
        ///     the rendered span; a dock outside the span never fires);</item>
        ///   <item>the dock-PHASE cycle index
        ///     (<see cref="ComputeDockCycleIndex"/>) is strictly greater than
        ///     <paramref name="lastObservedLoopCycleIndex"/> -- i.e. a cycle whose
        ///     dock instant has now been reached/passed has NOT yet been
        ///     delivered.</item>
        /// </list>
        /// Unlike the pre-DEL-2 predicate this fires at the DOCK phase, not at
        /// cycle start: a fresh <paramref name="cycleIndex"/> alone does not fire
        /// while <paramref name="loopUT"/> is still before
        /// <paramref name="recordedDockUT"/> (ghost just launching). The
        /// cadence &gt; span parked tail no longer needs a separate gate: in the
        /// tail <c>loopUT == spanEnd &gt;= dock</c> so the tail's own cycle is the
        /// dock cycle, and the <paramref name="lastObservedLoopCycleIndex"/> snap
        /// is the sole re-fire guard. A warp tick that jumps several cycles in one
        /// frame still yields exactly one crossing for the highest cycle whose dock
        /// instant has passed (the caller snaps forward to
        /// <paramref name="dockCycleIndex"/> and fires once). Pure: no logging (the
        /// caller owns the per-tick rate-limited summary).
        /// </summary>
        /// <param name="dockCycleIndex">The cycle whose dock has most recently been
        /// reached/passed (<see cref="ComputeDockCycleIndex"/>). The caller snaps
        /// <c>LastObservedLoopCycleIndex</c> to THIS on a fire, NOT to the raw
        /// span-clock <paramref name="cycleIndex"/>, so a tick that lands early in a
        /// new cycle (before its dock) does not prematurely consume that cycle.</param>
        internal static bool IsDockCrossing(
            GhostPlaybackLogic.LoopUnit unit,
            double loopUT,
            long cycleIndex,
            double recordedDockUT,
            long lastObservedLoopCycleIndex,
            out long dockCycleIndex)
        {
            // Thin wrapper over the M-MIS-11 item 2 emitter so the pre-existing
            // predicate shape (and its tests) stay byte-identical.
            bool owedNow = TryGetOwedDockCrossing(
                unit, loopUT, cycleIndex, recordedDockUT, lastObservedLoopCycleIndex,
                out OwedDockCrossing owed);
            dockCycleIndex = owed.DockCycleIndex;
            return owedNow;
        }

        /// <summary>
        /// (M-MIS-11 item 2) THE fire-once-snap-forward dock-crossing emitter.
        /// Given the loop state (<paramref name="loopUT"/> /
        /// <paramref name="cycleIndex"/> from <see cref="TryGetRouteLoopState"/>),
        /// the recorded dock UT, and the consumer's last-observed/fired cycle
        /// index, yields the owed crossing: <c>true</c> plus the newest owed dock
        /// cycle (<see cref="OwedDockCrossing.DockCycleIndex"/>, the snap-forward
        /// target) when a cycle whose dock instant has been reached/passed has
        /// NOT yet been consumed; <c>false</c> otherwise (with
        /// <see cref="OwedDockCrossing.DockCycleIndex"/> still populated for
        /// diagnostics). Same predicate as the pre-extraction
        /// <see cref="IsDockCrossing"/>:
        /// <list type="bullet">
        ///   <item><see cref="IsDockUTInSpan"/> - a dock outside the span never
        ///     fires;</item>
        ///   <item><see cref="ComputeDockCycleIndex"/> strictly greater than
        ///     <paramref name="lastObservedCycleIndex"/> - the sole re-fire
        ///     guard (covers the cadence &gt; span parked tail, where
        ///     <c>loopUT == spanEnd &gt;= dock</c>).</item>
        /// </list>
        /// A warp tick that jumps N&gt;1 cycles yields ONE owed crossing for the
        /// highest passed dock cycle; the single-stop consumer fires once and
        /// snaps forward to it, while the multi-stop consumer feeds each stop's
        /// owed cycle into its lowest-owed-cycle (cMin) catch-up selection. The
        /// result also carries the cycle index's semantic
        /// <see cref="CycleIndexKind"/> (item 3). Pure: no logging (callers own
        /// their per-tick rate-limited summaries).
        /// </summary>
        internal static bool TryGetOwedDockCrossing(
            GhostPlaybackLogic.LoopUnit unit,
            double loopUT,
            long cycleIndex,
            double recordedDockUT,
            long lastObservedCycleIndex,
            out OwedDockCrossing owed)
        {
            long dockCycleIndex = ComputeDockCycleIndex(loopUT, cycleIndex, recordedDockUT);
            owed = new OwedDockCrossing(dockCycleIndex, DeriveCycleIndexKind(unit));
            if (!IsDockUTInSpan(unit, recordedDockUT))
                return false;
            return dockCycleIndex > lastObservedCycleIndex;
        }

        /// <summary>
        /// Pure read-only countdown to the NEXT dock crossing (H1). Computes the
        /// absolute UT at which the loop clock will next reach the recorded dock
        /// PHASE and returns <c>nextDockUT - <paramref name="nowUT"/></c> in
        /// <paramref name="seconds"/>. Read-only: touches NO clock or route state,
        /// the loop clock is never advanced.
        ///
        /// <para><b>Same clock as <see cref="TryGetRouteLoopState"/> /
        /// <see cref="IsDockCrossing"/>.</b> For the uniform v0 path (schedule and
        /// loiter cuts both null) the inner clock plays
        /// <c>loopUT = SpanStartUT + (elapsed - k*cadence)</c> in cycle <c>k</c>
        /// (<c>elapsed = nowUT - PhaseAnchorUT</c>), with the cadence clamped to
        /// <see cref="LoopTiming.MinCycleDuration"/> EXACTLY as
        /// <see cref="GhostPlaybackLogic.TryComputeSpanLoopUT"/> clamps it. The dock
        /// PHASE of cycle <c>k</c> is reached when <c>loopUT &gt;= recordedDockUT</c>,
        /// i.e. at the absolute instant
        /// <c>dockUT_k = PhaseAnchorUT + k*cadence + (recordedDockUT - SpanStartUT)</c>.
        /// This routine finds the smallest cycle index <c>k</c> whose
        /// <c>dockUT_k</c> is strictly greater than <paramref name="nowUT"/> AND not
        /// already consumed (<c>k &gt; <paramref name="lastObservedLoopCycleIndex"/></c>,
        /// matching <see cref="IsDockCrossing"/>'s re-fire guard), then returns
        /// <c>dockUT_k - nowUT</c>.</para>
        ///
        /// <para><b>Span gate.</b> Returns <c>false</c> (<paramref name="seconds"/> = 0)
        /// when <paramref name="recordedDockUT"/> is not in the unit's span
        /// (<see cref="IsDockUTInSpan"/>): a dock outside the span never fires, so
        /// there is no crossing to count down to.</para>
        ///
        /// <para><b>Non-v0 paths.</b> A unit carrying a relaunch schedule
        /// (<see cref="GhostPlaybackLogic.LoopUnit.RelaunchSchedule"/>) or a re-aimed unit's
        /// loiter cuts (<see cref="GhostPlaybackLogic.LoopUnit.LoiterCuts"/>) is an
        /// inter-body / re-aim loop whose dock UTs are non-uniform; v0 same-body
        /// routes carry neither (see the class remarks). A flat unit's own cuts
        /// (<see cref="GhostPlaybackLogic.CarriesStaticCuts"/>, docked time left out of the run)
        /// keep the docks uniform and are counted. Returns <c>false</c>
        /// for those rather than approximating with the uniform formula. A unit with
        /// a hold or launch-alignment argument (<see cref="CarriesHoldArgs"/>) counts down to
        /// its window's drawn instant (<see cref="TryComputeSecondsToNextDockInstant"/>).</para>
        ///
        /// <para><b>Held units.</b> A unit carrying a hold or launch-alignment argument
        /// (<see cref="CarriesHoldArgs"/>) plays its dock later or earlier than the uniform
        /// instant by its per-window hold, so its countdown reads the window instant off the
        /// drawn clock (<see cref="TryComputeSecondsToNextDockInstant"/>).</para>
        ///
        /// <para>Pure: no logging (the orchestrator-side accessor owns the
        /// rate-limited per-route summary, mirroring
        /// <see cref="IsDockCrossing"/> / <see cref="ComputeDockCycleIndex"/>).</para>
        /// </summary>
        /// <param name="unit">The route's backing-mission loop unit (read-only).</param>
        /// <param name="nowUT">Game UT to count down from.</param>
        /// <param name="recordedDockUT">The recorded dock UT the delivery binds to.</param>
        /// <param name="lastObservedLoopCycleIndex">Highest dock cycle already
        /// delivered; the next crossing is strictly after this cycle.</param>
        /// <param name="seconds">On success, the wall-clock-UT seconds until the next
        /// dock crossing (always &gt; 0); 0 on a false return.</param>
        /// <returns>True when a finite next-dock-crossing countdown exists.</returns>
        internal static bool TryComputeSecondsToNextDockCrossing(
            GhostPlaybackLogic.LoopUnit unit,
            double nowUT,
            double recordedDockUT,
            long lastObservedLoopCycleIndex,
            out double seconds)
        {
            seconds = 0.0;

            // Non-v0 paths (inter-body relaunch schedule / re-aim loiter cuts) have
            // non-uniform dock UTs; do not approximate with the uniform formula. v0
            // same-body routes carry neither, so this never trips for them.
            // (M-MIS-11 item 3) The schedule refusal is expressed through the typed
            // kind: a Scheduled index has non-uniform launch UTs by definition.
            // Kind == Flat alone is NOT sufficient (a re-aim unit is Flat but its
            // loiter cuts make the within-cycle dock phase non-identity), hence the
            // separate cut gate below.
            if (DeriveCycleIndexKind(unit) == CycleIndexKind.Scheduled)
                return false;
            if (!HasNoOrStaticCuts(unit))
                return false;
            // A descent-trigger unit delivers off the re-anchored descent head, whose
            // trigger waits up to one destination day; the uniform formula cannot see it.
            if (unit.HasDescentTrigger)
                return false;

            // A dock outside the span never produces a crossing (same gate the
            // crossing detector applies).
            if (!IsDockUTInSpan(unit, recordedDockUT))
                return false;

            double span = unit.SpanEndUT - unit.SpanStartUT;
            if (span <= 0.0)
                return false;

            // A hold or launch-alignment argument moves the dock off the uniform arithmetic
            // (an arrival hold before the dock delays it by the hold): count down to the
            // window's instant on the drawn clock instead, the one the run queue fires at.
            if (CarriesHoldArgs(unit) || unit.Ships != null || unit.ShipOnItsWay != null)
                return TryComputeSecondsToNextDockInstant(
                    unit, nowUT, recordedDockUT, lastObservedLoopCycleIndex, out seconds);

            // SAME cadence clamp as TryComputeSpanLoopUT (edge 14): the span clock
            // clamps the cadence to MinCycleDuration internally, so the dock-UT
            // spacing must use the identical clamped value or the countdown drifts.
            double cadence = Math.Max(unit.CadenceSeconds, LoopTiming.MinCycleDuration);
            if (cadence <= 0.0)
                return false;

            // dockUT_k = PhaseAnchorUT + k*cadence + the played time from a launch to the dock.
            double dockPhaseOffset = PlayedSecondsToDock(unit, recordedDockUT);
            double cycleZeroDockUT = unit.PhaseAnchorUT + dockPhaseOffset;

            // Smallest cycle index k whose dock instant is strictly AFTER nowUT.
            double rawCyclesElapsed = (nowUT - cycleZeroDockUT) / cadence;
            long k = (long)Math.Floor(rawCyclesElapsed) + 1;

            // Never count down to a cycle whose dock has already been delivered
            // (matches IsDockCrossing's dockCycleIndex > lastObservedLoopCycleIndex
            // guard). lastObservedLoopCycleIndex defaults to -1 (nothing delivered),
            // so the floor is cycle 0; clamp the floor itself non-negative to keep k
            // >= 0 even if a pathological lastObserved is below -1.
            long minCycle = lastObservedLoopCycleIndex + 1;
            if (minCycle < 0)
                minCycle = 0;
            if (k < minCycle)
                k = minCycle;

            double nextDockUT = cycleZeroDockUT + k * cadence;

            // Guard the strict-after invariant against floating-point edge cases at
            // an exactly-on-the-dock boundary: if rounding left us at or before
            // nowUT, advance one cycle so the countdown is always strictly positive.
            if (nextDockUT <= nowUT)
                nextDockUT += cadence;

            seconds = nextDockUT - nowUT;
            return true;
        }

        /// <summary>Most doublings of the countdown's forward bracket (cadence x 2^20).</summary>
        internal const int CountdownBracketMaxDoublings = 20;

        /// <summary>
        /// The countdown on a unit whose dock instant is not the uniform arithmetic (a hold or
        /// launch-alignment argument): the next cycle after both the clock's current dock cycle
        /// and <paramref name="lastObservedLoopCycleIndex"/>, its instant found by bisection
        /// (<see cref="TryBisectDockInstant"/>) over a forward bracket from
        /// <paramref name="nowUT"/> that doubles from one cadence until the clock has reached
        /// that cycle. The same instant the run queue fires the window at. Pure.
        /// </summary>
        internal static bool TryComputeSecondsToNextDockInstant(
            GhostPlaybackLogic.LoopUnit unit,
            double nowUT,
            double recordedDockUT,
            long lastObservedLoopCycleIndex,
            out double seconds)
        {
            seconds = 0.0;
            if (!IsDockUTInSpan(unit, recordedDockUT))
                return false;
            long atNow = DockCycleIndexAt(unit, recordedDockUT, nowUT);
            long cycle = Math.Max(atNow + 1, Math.Max(lastObservedLoopCycleIndex + 1, 0L));
            double step = Math.Max(unit.CadenceSeconds, LoopTiming.MinCycleDuration);
            if (!(step > 0.0) || double.IsInfinity(step))
                return false;
            double lo = nowUT;
            double hi = nowUT + step;
            int doublings = 0;
            while (DockCycleIndexAt(unit, recordedDockUT, hi) < cycle)
            {
                if (++doublings > CountdownBracketMaxDoublings)
                    return false;
                lo = hi;
                step *= 2.0;
                hi = nowUT + step;
            }
            if (!TryBisectDockInstant(unit, recordedDockUT, cycle, lo, hi, out double instant, out _))
                return false;
            if (!(instant > nowUT))
                return false;
            seconds = instant - nowUT;
            return true;
        }

        // ==================================================================
        // Warp catch-up: a window's instant (the clock, inverted)
        // ==================================================================

        /// <summary>Bisection stops once the bracket is this narrow (1 ms).</summary>
        internal const double DockInstantToleranceSeconds = 1e-3;

        /// <summary>Bisection stops after this many halvings whatever the width.</summary>
        internal const int DockInstantMaxBisectionSteps = 60;

        /// <summary>
        /// The dock cycle index at <paramref name="ut"/>: the cycle whose dock at
        /// <paramref name="recordedDockUT"/> has most recently been reached
        /// (<see cref="ComputeDockCycleIndex"/> over <see cref="TryGetRouteLoopState"/>),
        /// or -1 where the clock does not resolve (before the first launch). On a flight with several ships
        /// under way it is the newest launch up to which all have docked there. A ship drawn as it left
        /// (<see cref="GhostPlaybackLogic.LoopUnit.ShipOnItsWay"/>) has docked when it is seen to. The warp
        /// catch-up reads every instant off this function, so it is the same clock the
        /// ghost is drawn on and the same index the crossing detector compares with a
        /// cursor. Pure: no logging.
        /// </summary>
        internal static long DockCycleIndexAt(
            GhostPlaybackLogic.LoopUnit unit, double recordedDockUT, double ut)
        {
            if (unit.Ships != null)
                return NewestDockedShipLaunch(unit.Ships, recordedDockUT, ut);
            if (unit.ShipOnItsWay != null && ut < unit.ShipOnItsWay.UntilUT
                && TryGetNumbersAhead(unit, unit.ShipOnItsWay, out long ahead))
                return Math.Max(-1L, DockCycleIndexAt(unit.ShipOnItsWay.Unit, recordedDockUT, ut) + ahead);
            if (!TryGetRouteLoopState(unit, ut, out double loopUT, out long cycleIndex, out _))
                return -1;
            return ComputeDockCycleIndex(loopUT, cycleIndex, recordedDockUT);
        }

        // How far the unit's number of a launch is ahead of the one the run it is drawn by has for it. Both fly the same launches,
        // which a pushed station moves by less than half the way to the next one. False for one from before the unit's first.
        private static bool TryGetNumbersAhead(
            in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.EarlierLoopRun run, out long ahead)
        {
            ahead = 0L;
            if (!run.Unit.Launches.TryGetActive(run.UntilUT, out long own))
                return false;
            double leftUT = run.Unit.Launches.LaunchUT(own);
            if (!unit.Launches.TryGetActive(leftUT, out long number))
                number = -1L;
            double nextUT = unit.Launches.NextLaunchUT(leftUT);
            if (nextUT - leftUT < (number < 0L ? 0.5 * (unit.Launches.LaunchUT(1L) - nextUT) : leftUT - unit.Launches.LaunchUT(number)))
                number++;
            if (number < 0L)
                return false;
            ahead = number - own;
            return true;
        }

        /// <summary>
        /// True when a window's instant follows the uniform arithmetic exactly: no relaunch
        /// schedule, no re-aimed loiter cut, no hold or launch-alignment argument
        /// (<see cref="CarriesHoldArgs"/>) and no descent trigger. Every v0 same-body route
        /// and every rover route qualifies, docked time left out
        /// (<see cref="GhostPlaybackLogic.CarriesStaticCuts"/>) or not. Pure.
        /// </summary>
        internal static bool IsClosedFormDockInstantUnit(GhostPlaybackLogic.LoopUnit unit)
        {
            return !unit.Launches.IsListed
                && unit.Ships == null
                && unit.ShipOnItsWay == null
                && HasNoOrStaticCuts(unit)
                && !unit.HasDescentTrigger
                && !CarriesHoldArgs(unit);
        }

        // No cut, or only cuts every launch leaves out alike.
        private static bool HasNoOrStaticCuts(GhostPlaybackLogic.LoopUnit unit)
        {
            return unit.LoiterCuts == null || unit.LoiterCuts.Count == 0
                || GhostPlaybackLogic.CarriesStaticCuts(unit);
        }

        // Game seconds from a launch to its dock, holds not counted: the recorded distance
        // less the cuts before the dock (whole turns round the Sun can be years). The recorded distance to the bit without cuts,
        // or when the cuts leave nothing to play (the span clock ignores those).
        private static double PlayedSecondsToDock(GhostPlaybackLogic.LoopUnit unit, double recordedDockUT)
        {
            double recorded = recordedDockUT - unit.SpanStartUT;
            if (unit.LoiterCuts == null || unit.LoiterCuts.Count == 0
                || GhostPlaybackLogic.TotalCutLength(unit.LoiterCuts) >= unit.SpanEndUT - unit.SpanStartUT)
                return recorded;
            return GhostPlaybackLogic.CompressSpanUT(recordedDockUT, unit.LoiterCuts) - unit.SpanStartUT;
        }

        /// <summary>
        /// The closed-form instant of cycle <paramref name="cycle"/>'s dock on a flat unit:
        /// <c>PhaseAnchorUT + cycle * clampedCadence + (recordedDockUT - SpanStartUT)</c>, less
        /// the static cuts before the dock, the
        /// arithmetic <see cref="TryComputeSecondsToNextDockCrossing"/> uses, with the cadence
        /// clamped exactly as the span clock clamps it. Valid only where
        /// <see cref="IsClosedFormDockInstantUnit"/> holds; the caller checks. Pure.
        /// </summary>
        internal static double ComputeClosedFormDockInstant(
            GhostPlaybackLogic.LoopUnit unit, double recordedDockUT, long cycle)
        {
            double cadence = Math.Max(unit.CadenceSeconds, LoopTiming.MinCycleDuration);
            return unit.PhaseAnchorUT + cycle * cadence + PlayedSecondsToDock(unit, recordedDockUT);
        }

        /// <summary>
        /// The INSTANT of a window: the game UT at which the loop clock, as drawn, reaches
        /// the dock phase <paramref name="recordedDockUT"/> in cycle <paramref name="cycle"/>
        /// (docs/dev/done/plans/plan-route-warp-catch-up.md 4.1). That is the first UT whose
        /// <see cref="DockCycleIndexAt"/> is at least <paramref name="cycle"/>, which the
        /// crossing detector reads as the moment the ghost docks there (DEL-2).
        ///
        /// <para>The instant must lie in <c>(loUT, hiUT]</c>. A flat unit
        /// (<see cref="IsClosedFormDockInstantUnit"/>) takes the closed form and needs no
        /// bracket: <paramref name="loUT"/> may be <c>double.NegativeInfinity</c> there.
        /// Every other unit bisects on <see cref="DockCycleIndexAt"/> over the bracket, to
        /// <see cref="DockInstantToleranceSeconds"/> or
        /// <see cref="DockInstantMaxBisectionSteps"/> halvings, and returns the bracket's
        /// reached end, so the returned UT is never before the clock reaches the dock.</para>
        ///
        /// <para>The bisection relies on the dock cycle index being non-decreasing in UT for
        /// the unit (pinned per unit kind by <c>RouteDockInstantTests</c>). A descent-trigger
        /// unit bisects too: its clock's arrival re-stitch offset is built on demand for a
        /// window no scene drew, so the bisection reads the drawn ghost's clock. No logging of
        /// its own (the caller logs a refusal).</para>
        /// </summary>
        internal static bool TryGetDockInstant(
            GhostPlaybackLogic.LoopUnit unit,
            double recordedDockUT,
            long cycle,
            double loUT,
            double hiUT,
            out double ut,
            out DockInstantMethod method,
            out DockInstantRefusal refusal)
        {
            ut = double.NaN;
            method = DockInstantMethod.None;
            if (unit.SpanEndUT - unit.SpanStartUT <= 0.0)
            {
                refusal = DockInstantRefusal.DegenerateSpan;
                return false;
            }
            if (!IsDockUTInSpan(unit, recordedDockUT))
            {
                refusal = DockInstantRefusal.DockOutOfSpan;
                return false;
            }
            if (cycle < 0)
            {
                refusal = DockInstantRefusal.NegativeCycle;
                return false;
            }
            if (double.IsNaN(loUT) || double.IsNaN(hiUT) || double.IsInfinity(hiUT) || loUT >= hiUT)
            {
                refusal = DockInstantRefusal.BadBracket;
                return false;
            }

            if (IsClosedFormDockInstantUnit(unit))
            {
                double instant = ComputeClosedFormDockInstant(unit, recordedDockUT, cycle);
                if (instant > hiUT)
                {
                    refusal = DockInstantRefusal.NotReachedByHigh;
                    return false;
                }
                if (instant <= loUT)
                {
                    refusal = DockInstantRefusal.ReachedAtOrBeforeLow;
                    return false;
                }
                ut = instant;
                method = DockInstantMethod.ClosedForm;
                refusal = DockInstantRefusal.None;
                return true;
            }

            // A station ladder knows when a launch reaches a recorded time.
            if (unit.Launches.TryGetEventUT(cycle, recordedDockUT, out double ladderInstant))
            {
                if (ladderInstant > hiUT)
                {
                    refusal = DockInstantRefusal.NotReachedByHigh;
                    return false;
                }
                if (ladderInstant <= loUT)
                {
                    refusal = DockInstantRefusal.ReachedAtOrBeforeLow;
                    return false;
                }
                // The drawn clock must agree: the dock reached at the instant (or half a
                // tolerance after it, for the rounding of launch + offset) and not one tolerance
                // before it. A unit where it does not falls back to the bisection.
                double reachedAt = ladderInstant;
                if (DockCycleIndexAt(unit, recordedDockUT, reachedAt) < cycle)
                    reachedAt = ladderInstant + 0.5 * DockInstantToleranceSeconds;
                if (reachedAt <= hiUT
                    && DockCycleIndexAt(unit, recordedDockUT, reachedAt) >= cycle
                    && DockCycleIndexAt(unit, recordedDockUT, ladderInstant - DockInstantToleranceSeconds) < cycle)
                {
                    ut = reachedAt;
                    method = DockInstantMethod.Ladder;
                    refusal = DockInstantRefusal.None;
                    return true;
                }
                ParsekLog.WarnRateLimited("Route", "ladder-dock-instant-mismatch",
                    $"RouteLoopClock: ladder dock instant {ladderInstant.ToString("R", IC)} of cycle " +
                    $"{cycle.ToString(IC)} disagrees with the drawn clock; bisecting", 30.0);
            }

            if (double.IsInfinity(loUT))
            {
                refusal = DockInstantRefusal.BadBracket;
                return false;
            }
            if (!TryBisectDockInstant(unit, recordedDockUT, cycle, loUT, hiUT, out ut, out refusal))
                return false;
            method = DockInstantMethod.Bisection;
            return true;
        }

        /// <summary>
        /// The bisection half of <see cref="TryGetDockInstant"/>, on any unit and with no
        /// span or kind gate (the tests compare it with the closed form on flat units).
        /// Requires a finite bracket whose low end has not reached the dock and whose high
        /// end has; returns the high end of the final bracket. Pure.
        /// </summary>
        internal static bool TryBisectDockInstant(
            GhostPlaybackLogic.LoopUnit unit,
            double recordedDockUT,
            long cycle,
            double loUT,
            double hiUT,
            out double ut,
            out DockInstantRefusal refusal)
        {
            ut = double.NaN;
            if (DockCycleIndexAt(unit, recordedDockUT, hiUT) < cycle)
            {
                refusal = DockInstantRefusal.NotReachedByHigh;
                return false;
            }
            if (DockCycleIndexAt(unit, recordedDockUT, loUT) >= cycle)
            {
                refusal = DockInstantRefusal.ReachedAtOrBeforeLow;
                return false;
            }

            double lo = loUT;
            double hi = hiUT;
            for (int step = 0; step < DockInstantMaxBisectionSteps && hi - lo > DockInstantToleranceSeconds; step++)
            {
                double mid = lo + (hi - lo) * 0.5;
                if (mid <= lo || mid >= hi)
                    break; // the doubles between lo and hi are exhausted
                if (DockCycleIndexAt(unit, recordedDockUT, mid) >= cycle)
                    hi = mid;
                else
                    lo = mid;
            }
            ut = hi;
            refusal = DockInstantRefusal.None;
            return true;
        }

        // ==================================================================
        // M5 - inter-body window basis + residual modulo (pure predicates)
        // ==================================================================

        /// <summary>
        /// (M5 D1) Derives the route-side window basis from the resolved unit.
        /// Fail-closed pairs: a re-aim unit classifies
        /// <see cref="RouteWindowBasis.ReaimWindows"/> ONLY on the full
        /// BUILD-level verdict (plan present AND supported, schedule present AND
        /// valid - the same conjunction as <c>LoopUnit.IsReaim</c>); any partial
        /// shape (invalid schedule, unsupported plan, either half missing) falls
        /// back to <see cref="RouteWindowBasis.FlatInterval"/>, today's honest
        /// faithful path (D7). Resolver PER-WINDOW declines never null the unit's
        /// schedule/plan, so they cannot flip the basis (D6, build-level-only
        /// pin). Pure: no logging.
        /// </summary>
        internal static RouteWindowBasis DeriveWindowBasis(GhostPlaybackLogic.LoopUnit unit)
        {
            if (unit.Launches.IsListed)
                return RouteWindowBasis.ZeroDriftSchedule;
            if (unit.ReaimPlan.HasValue && unit.ReaimPlan.Value.Supported
                && unit.ReaimSchedule.HasValue && unit.ReaimSchedule.Value.Valid)
                return RouteWindowBasis.ReaimWindows;
            return RouteWindowBasis.FlatInterval;
        }

        /// <summary>
        /// (M5 D2) The ONE route-side cadence rule: the residual part of
        /// <paramref name="cadenceMultiplier"/> NOT already consumed by the
        /// Missions-side build. 0 = modulo OFF (<see cref="RouteWindowBasis.FlatInterval"/>:
        /// N is fully consumed by the flat cadence <c>DispatchInterval = N x span</c>);
        /// 1 = every rendered window delivers
        /// (<see cref="RouteWindowBasis.ZeroDriftSchedule"/>: N is fully consumed
        /// Missions-side by the schedule's minSpacing throttle - a route-side
        /// modulo on <c>sIdx</c> would double-apply N); N =
        /// <see cref="RouteWindowBasis.ReaimWindows"/> (the build discarded
        /// <c>DispatchInterval</c>; the ghost renders EVERY synodic window and
        /// delivery fires on every Nth of those same rendered UTs). The
        /// firing-path modulo gate is live only when the result is &gt; 1, which
        /// is only possible under ReaimWindows - the behavior-identical-off
        /// guarantee for flat and zero-drift routes. Pure: no logging.
        /// </summary>
        internal static int ResolveResidualCadence(RouteWindowBasis basis, int cadenceMultiplier)
        {
            switch (basis)
            {
                case RouteWindowBasis.ReaimWindows:
                    return Route.ClampCadenceMultiplier(cadenceMultiplier);
                case RouteWindowBasis.ZeroDriftSchedule:
                    return 1;
                default:
                    return 0; // FlatInterval: modulo OFF
            }
        }

        /// <summary>
        /// (M5 D2/D3) True when window <paramref name="windowIndex"/> is
        /// deliverable under the residual modulo:
        /// <c>(windowIndex - anchor) % nResidual == 0</c> (Euclidean modulo, so
        /// negative indices behave). A residual of 0 (off) or 1 makes every
        /// window deliverable. An UNSET anchor (&lt; 0) also returns true: the
        /// first owed crossing after creation / activation / rebase ALWAYS
        /// delivers - the caller adopts <c>anchor = dockCycleIndex</c> on that
        /// crossing (D3 anchor adoption). Pure: no logging.
        /// </summary>
        internal static bool IsDeliverableWindow(long windowIndex, long anchor, int nResidual)
        {
            if (nResidual <= 1)
                return true;
            if (anchor < 0)
                return true; // anchor adoption: first crossing always delivers
            long m = (windowIndex - anchor) % nResidual;
            if (m < 0)
                m += nResidual;
            return m == 0;
        }

        /// <summary>
        /// (M5 D6) Pure basis-flip transition decision: compares the persisted
        /// flip-detector marker (<c>Route.ReaimWindowBasisEngaged</c>) against
        /// the tick's derived <paramref name="basis"/>.
        /// <see cref="WindowBasisTransitionKind.Engage"/> when the marker is
        /// false and the basis is <see cref="RouteWindowBasis.ReaimWindows"/>;
        /// <see cref="WindowBasisTransitionKind.Decline"/> when the marker is
        /// true and the basis is anything else;
        /// <see cref="WindowBasisTransitionKind.None"/> otherwise. Flat &lt;-&gt;
        /// zero-drift flips are deliberately invisible here (they exist pre-M5
        /// and share one index arithmetic through the span clock; the marker
        /// does not track them). Idempotent by construction: a second Engage /
        /// Decline evaluation in the settled state returns None. Pure: no
        /// logging (the orchestrator applier owns the transition Info lines).
        /// </summary>
        internal static WindowBasisTransitionKind EvaluateWindowBasisTransition(
            bool reaimWindowBasisEngaged, RouteWindowBasis basis)
        {
            if (!reaimWindowBasisEngaged && basis == RouteWindowBasis.ReaimWindows)
                return WindowBasisTransitionKind.Engage;
            if (reaimWindowBasisEngaged && basis != RouteWindowBasis.ReaimWindows)
                return WindowBasisTransitionKind.Decline;
            return WindowBasisTransitionKind.None;
        }

        /// <summary>
        /// Formats a one-line diagnostic of the loop-clock state for the
        /// orchestrator's per-tick log. Centralized here so the
        /// <c>ToString("R", InvariantCulture)</c> formatting stays consistent.
        /// </summary>
        internal static string DescribeState(
            GhostPlaybackLogic.LoopUnit unit,
            double currentUT,
            double loopUT,
            long cycleIndex,
            bool isInInterCycleTail,
            double recordedDockUT,
            long lastObservedLoopCycleIndex)
        {
            return $"ut={currentUT.ToString("R", IC)} " +
                   $"spanStart={unit.SpanStartUT.ToString("R", IC)} " +
                   $"spanEnd={unit.SpanEndUT.ToString("R", IC)} " +
                   $"cadence={unit.CadenceSeconds.ToString("R", IC)} " +
                   $"anchor={unit.PhaseAnchorUT.ToString("R", IC)} " +
                   $"loopUT={loopUT.ToString("R", IC)} " +
                   $"cycleIdx={cycleIndex.ToString(IC)} " +
                   $"tail={(isInInterCycleTail ? "1" : "0")} " +
                   $"dockUT={recordedDockUT.ToString("R", IC)} " +
                   $"lastObserved={lastObservedLoopCycleIndex.ToString(IC)}";
        }
        /// <summary>
        /// Carries a loop cursor (a cycle index whose dock has been consumed) from one loop clock
        /// to another (W1 landings PR M: a looped landing's cadence raised to a multiple of the
        /// synodic period, or back). Cycle <paramref name="cursor"/> of the old clock relaunched at
        /// <c>fromAnchor + cursor * fromCadence</c>; the result is the newest cycle of the new clock
        /// that relaunches at or before that instant, within half the shorter cadence. On a clock
        /// raised k-fold that is <c>floor(cursor / k)</c>: the new cycle that flies the delivered
        /// window or the last flown window before it is consumed, and no window is owed twice; back
        /// down it is <c>cursor * k</c>. The two clocks share the synodic window lattice, and the
        /// half-cadence tolerance absorbs the pad alignment's anchor nudge (at most a day and a
        /// half) and its whole-day cadence quantization (at most half a day per window, so the
        /// mapping holds for the first hundred windows and more on every stock pair). A negative
        /// cursor (nothing consumed) stays as it is; a degenerate clock yields -1. Pure.
        /// </summary>
        internal static long ConvertCursorBetweenClocks(
            long cursor, double fromCadence, double fromAnchor, double toCadence, double toAnchor)
        {
            if (cursor < 0)
                return cursor;
            if (double.IsNaN(fromCadence) || double.IsInfinity(fromCadence) || fromCadence <= 0.0
                || double.IsNaN(toCadence) || double.IsInfinity(toCadence) || toCadence <= 0.0
                || double.IsNaN(fromAnchor) || double.IsInfinity(fromAnchor)
                || double.IsNaN(toAnchor) || double.IsInfinity(toAnchor))
                return -1L;
            double relaunch = fromAnchor + cursor * fromCadence;
            double tolerance = 0.5 * Math.Min(fromCadence, toCadence);
            double converted = Math.Floor((relaunch + tolerance - toAnchor) / toCadence);
            if (double.IsNaN(converted) || converted < -1.0)
                return -1L;
            if (converted > long.MaxValue / 2)
                return cursor;
            return (long)converted;
        }

        /// <summary>
        /// The oldest value a converted cursor may keep, so that a clock with a shorter cadence does
        /// not owe the launches it would have flown since the last delivery: they never flew. The
        /// route owes what the old clock owed at <paramref name="ut"/> (the docks passed since
        /// <paramref name="oldCursor"/>), and always the current window, which stands for the run
        /// that was on its way. <paramref name="newestPassed"/> is the newest cycle of
        /// <paramref name="unit"/> whose dock has passed. Pure.
        /// </summary>
        internal static long OldestCursorAfterClockChange(
            long oldCursor, double fromCadence, double fromAnchor,
            GhostPlaybackLogic.LoopUnit unit, double recordedDockUT, long newestPassed, double ut)
        {
            double oldNewest = Math.Floor(
                (ut - PlayedSecondsToDock(unit, recordedDockUT) - fromAnchor) / fromCadence);
            double owed = oldNewest - oldCursor;
            return !(owed > 1.0) ? newestPassed - 1L
                : owed > newestPassed ? -1L
                : newestPassed - (long)owed;
        }

        /// <summary>True when two loop cadences are the same clock step (within 1 s, the
        /// UT-equality epsilon the re-aim planner uses).</summary>
        internal static bool SameLoopCadence(double a, double b)
            => !double.IsNaN(a) && !double.IsNaN(b) && Math.Abs(a - b) <= 1.0;
    }
}
