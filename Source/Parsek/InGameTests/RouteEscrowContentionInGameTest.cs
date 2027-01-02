using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;
using Parsek.InGameTests.Helpers;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The roadmap's Tier C item 10 subject: TWO STORED routes competing for ONE
    /// physical source, driven through the production
    /// <see cref="RouteOrchestrator.Tick(double)"/>.
    ///
    /// <para><b>What was already covered, and what was not.</b>
    /// <c>LogisticsMultiOriginRuntimeTests.Escrow_CompetingRouteSeesReservation_Holds</c>
    /// proves the GATE and the M6 hold TOKEN, but it calls
    /// <c>RouteStore.ReserveCargo</c> by hand for a synthetic route A and evaluates
    /// <c>env.OriginHasCargo</c> by hand for a synthetic route B; neither route is
    /// ever added to <see cref="RouteStore"/> and neither is ever ticked. These cells
    /// close exactly that gap: both routes are STORED, the reservation is produced by
    /// the real <c>ReserveCycleEscrow</c> at a real multi-stop dispatch, and the
    /// competitor's hold comes from its OWN crossing inside the same production tick.
    /// </para>
    ///
    /// <para><b>Why route A must be MULTI-STOP.</b> On the single-stop path
    /// <c>ReserveCycleEscrow</c> and the window's <c>ReleaseWindowEscrow</c> are both
    /// inside one <c>EmitLoopCycle</c>, so the escrow nets to zero before any
    /// competing route is reached and contention is unobservable by construction.
    /// Only a multi-stop route holds across the dispatch-to-window-phase gap: a tick
    /// landing between dock A and dock B fires window A only, leaves
    /// <c>cycleLastDockReached</c> false, so the cycle-complete
    /// <c>RouteStore.DropRouteEscrow</c> does not run and window B's portion stays
    /// reserved across ticks.</para>
    ///
    /// <para><b>THE PRE-IMAGE IDENTITY, AND WHY THERE ARE TWO CELLS.</b> The reserve
    /// is the SUMMED pickup manifest <c>M</c>; each window's release is that window's
    /// own manifest and fires TOGETHER WITH a physical debit of the SAME manifest. So
    /// a competitor's netted availability is
    /// <c>NettedAvailable(S0 - fired, M - fired) == NettedAvailable(S0 - M, 0)</c> -
    /// INVARIANT from A's dispatch through A's cycle completion (pinned headlessly by
    /// <c>RouteCargoEscrowTests.NettedAvailable_*</c>). The escrow is an exact
    /// pre-image of the debit: it cannot double-claim and it cannot over-block. Two
    /// consequences shape these cells:
    /// <list type="number">
    /// <item>Route B CANNOT become eligible from the release at A's window - the same
    /// amount is physically taken at that instant. What DOES change is the hold CAUSE,
    /// which flips <c>escrow</c> -&gt; <c>physical</c> on unchanged numbers. That is
    /// cell 1, and it is the invariant driven rather than asserted.</item>
    /// <item>B becomes eligible only from a release that takes NO cargo. The
    /// player-reachable one is route removal:
    /// <c>RouteStore.RemoveRoute</c> -&gt; <c>DropRouteEscrow</c> mid-cycle. That is
    /// cell 2. It cannot share cell 1's timeline: cell 1 consumes the hold by debiting
    /// it, cell 2 needs the hold released un-debited, and one route A cannot do
    /// both.</item>
    /// </list>
    /// Cell 3 is the live proof of ROUTE-ESCROW-LOST-ON-SCENE-SWITCH: escrow is RAM-only
    /// and a scene switch clears it, so the hold must be rebuilt on the next tick even
    /// when no window of A is due there, before competitor B gates.
    /// Cells 4 and 5 are the live proof of ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW. In
    /// cell 4 the competitor is a DOCKED-ORIGIN route on the shared source (its
    /// cost manifest is gated by the origin gate, not the pickup-source gate): it
    /// must net A's reservation, hold with the escrow token and leave the source
    /// alone, so A's second window and delivery stay full. Cell 5 has no competitor:
    /// the source is drained between A's windows, and A's delivery must be capped at
    /// what A actually picked up.
    /// Cell 6 has no source at all: two Space Center routes deliver to ONE vessel, and
    /// the launch check (design 6.5) keeps the second one's ship at home while the first
    /// one's is on its way to fill the room.
    /// Cell 7 has two routes that start at the shared depot, A the more important one: the depot keeps
    /// A's load (design 6.5 rule 9), so B's second ship stays home and A's finds its cargo.</para>
    ///
    /// <para><b>Determinism, and what is emulated.</b> The route TOPOLOGY and the loop
    /// CLOCK are synthetic (the builder shapes are ported from
    /// <c>LogisticsMultiOriginRuntimeTests</c>, and the loop unit arrives through
    /// <c>RouteOrchestrator.LoopUnitResolverForTesting</c>) - that is the whole of the
    /// emulation. NOT emulated: both routes are really in <see cref="RouteStore"/>,
    /// the tick is the production <c>RouteOrchestrator.Tick</c>, the eligibility gate
    /// is the production <c>RouteDispatchEvaluator.CheckEligibility</c> over a live
    /// <see cref="LiveRouteRuntimeEnvironment"/>, the source is a live auto-spawned
    /// vessel, and every debit is a real resource write. Processing ORDER is pinned by
    /// the production rule that a tick flies the docks it owes in date order: each of B's
    /// docks lies 50 s after one of A's, so A's window always comes first
    /// (<c>DispatchPriority</c> is equal, or the depot would keep a load for A, which is cell 7).</para>
    ///
    /// <para><b>The numeric band, stated because a fixture outside it must SKIP.</b>
    /// With A's windows at 4 + 6 (M = 10) and B needing 8, the source's stored
    /// LiquidFuel <c>S0</c> must satisfy: A eligible (<c>S0 &gt;= 10</c>); the phase-2
    /// short ESCROW-caused (raw <c>S0 - 4 &gt;= 8</c>, i.e. <c>S0 &gt;= 12</c>) and
    /// actually short (netted <c>S0 - 10 &lt; 8</c>, i.e. <c>S0 &lt; 18</c>). The band
    /// is therefore [12, 18) and the fixture is capped to 15. The cap only applies on
    /// the SPAWN path, so a reused pre-existing vessel outside the band SKIPs with its
    /// measured amount named.</para>
    ///
    /// <para><b>Two deliberate log seams.</b> <c>VerboseOverrideForTesting</c> forces
    /// Verbose on for the driven window (the <c>ReserveCycleEscrow</c> and
    /// <c>short-cause=</c> lines are Verbose; the BLOCKED / DropRouteEscrow / removal /
    /// cycle lines are Info and would land regardless), and
    /// <c>ResetRateLimitsForTesting</c> runs before every tick because both
    /// <c>short-cause</c> readings share the rate-limit key
    /// <c>pickup-source-short-cause-&lt;routeId&gt;</c> and the ticks execute inside one
    /// frame - without the reset the second reading would be suppressed and the
    /// cause-flip would be invisible. Both are restored in finally.</para>
    ///
    /// <para><b>Isolation.</b> Isolated tier only: spawns a vessel, wipes and rebuilds
    /// <see cref="RouteStore"/>, commits trees into <c>RecordingStore</c>, arms the
    /// orchestrator seams and writes live resource state. Everything is restored in
    /// finally; the per-test baseline quickload is the outer net.</para>
    /// </summary>
    public sealed class RouteEscrowContentionInGameTest
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string LiquidFuelName = "LiquidFuel";

        // Route A's two pickup windows on the SHARED source; their sum is the
        // dispatch-time reservation M.
        private const double WindowAmountA0 = 4.0;
        private const double WindowAmountA1 = 6.0;
        private const double ReservedTotalA = WindowAmountA0 + WindowAmountA1;
        // Route B's single pickup window, sized so it is covered by the raw stored
        // amount after A's window 0 debits but NOT by the escrow-netted amount.
        private const double NeedB = 8.0;

        // Fixture shaping: target 15 LF, admissible band [12, 18) - see the class
        // remarks for the derivation of both bounds.
        private const double SourceTargetStored = 15.0;
        private const double SourceBandMin = 12.0;
        private const double SourceBandMaxExclusive = 18.0;
        private const double FixtureMinFreeCapacity = 1.0;
        private const double ResourceTolerance = 0.01;

        // Route A's deterministic span clock: docks at 1500 (pickup w0), 2000
        // (pickup w1) and 2500 (delivery, the LAST dock - never reached by cells
        // 1-3, so A's cycle never completes and its escrow is never swept by the
        // cycle-complete DropRouteEscrow).
        private const double SpanStartA = 1000.0;
        private const double SpanEndA = 3000.0;
        private const double CadenceA = SpanEndA - SpanStartA;
        private const double DockUtA0 = 1500.0;
        private const double DockUtA1 = 2000.0;
        private const double DockUtADelivery = 2500.0;

        // Route B's own span clock. A tick flies every dock it owes in date order over all
        // routes, so B's docks must fall AFTER A's of the same tick, and exactly one of them
        // between two ticks: 1550, 2050 and 2550. An earlier first dock would take the cargo
        // before A reserves anything, and a shorter cadence would add blocked runs.
        private const double SpanStartB = 1500.0;
        private const double CadenceB = 500.0;
        private const double DockUtB = 1550.0;
        // Cell 3 needs one more dock of B between tick 1 and its gap tick: 1550, 1650, ...
        private const double GapCadenceB = 100.0;

        // TICK 1 lands after A's dock 0 (1500) and before A's dock 1 (2000), and
        // after B's first dock (1550).
        private const double Tick1UT = 1560.0;
        // TICK 2 lands after A's dock 1 (2000) and before A's delivery dock (2500),
        // and after B's dock at 2050.
        private const double Tick2UT = 2060.0;
        // TICK 3 (cells 4-5) lands after A's delivery dock (2500) and before A's span
        // end (3000), so A's delivery window fires and cycle-0 completes; it is also
        // after the competitor's dock at 2550.
        private const double Tick3UT = 2560.0;
        // Cell 5 drains the shared source to this between A's two pickup windows, so
        // A's second window (6) can take only this much.
        private const double DrainedStored = 2.0;

        // Cell 6. The first route flies route A's clock: it leaves at 1000, docks at 1500
        // and leaves again only at 3000. The second leaves at 1200 and 1700, 400 s before
        // its docks at 1600 and 2100, so its first launch falls on the first ship's way and
        // its first dock after the first ship's.
        private const double SecondLaunchUT0 = 1200.0;
        private const double SecondDockUT0 = 1600.0;
        private const double SecondCadence = 500.0;
        // Each tick lands 1 s after the event it is for: launch and dock of the first route,
        // launch and dock of the second one, and the second one's next launch and dock.
        private const double FirstLaunchTickUT = 1001.0;
        private const double SecondLaunchTickUT = 1201.0;
        private const double FirstDockTickUT = 1501.0;
        private const double SecondDockTickUT = 1601.0;
        private const double SecondRelaunchTickUT = 1701.0;
        private const double SecondRedockTickUT = 2101.0;
        // The first ship carries more than the station has room for, so what lands is the
        // room and not the recorded cargo; the second ship's cargo would fit alone.
        private const double StationRoom = 10.0;
        private const double FirstCargo = 12.0;
        private const double SecondCargo = 4.0;
        private const double StationEmptiedBy = 6.0;

        // Cell 7: B leaves at SecondLaunchUT0 and every SecondCadence, A at ImportantLaunchUT, after B's second
        // launch. 15 in the depot hold A's 8 and B's 4 once (11 are left), not twice.
        private const double ImportantLaunchUT = 1900.0;
        private const double ImportantCargo = 8.0;

        /// <summary>Which competitor route an arrangement stores beside holder A.</summary>
        private enum CompetitorShape
        {
            /// <summary>Cells 1-3: a single-stop PICKUP route on the shared source.</summary>
            PickupSource,
            /// <summary>Cell 4: a single-stop DELIVERY route whose docked ORIGIN is the
            /// shared source and whose cost manifest needs <see cref="NeedB"/>.</summary>
            DockedOrigin,
            /// <summary>Cell 5: no competitor; holder A alone.</summary>
            None,
            /// <summary>Cell 6: no holder and no source; two Space Center routes that
            /// deliver to one station, the active vessel.</summary>
            SharedStation,
            /// <summary>Cell 7: no holder; two routes that start docked at the shared source, the
            /// first the more important one.</summary>
            SharedDepot,
        }

        private const string IsolatedOnlyBatchSkipReason =
            "Isolated-run only - spawns a source vessel, wipes and rebuilds RouteStore, commits " +
            "recording trees, arms the RouteOrchestrator loop-unit seam and the ParsekLog verbose / " +
            "rate-limit test overrides, and writes live vessel resource state under live KSP statics. " +
            "Use Run All + Isolated or the row play button in a disposable FLIGHT session.";

        // ==================================================================
        // Cell 1: hold across the gap, then the cause flips escrow -> physical
        // ==================================================================

        [InGameTest(Category = "RouteEscrowContention", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier C item 10 phases 1-3: TWO STORED routes on ONE physical source, driven " +
                "through the production RouteOrchestrator.Tick. Tick 1 - multi-stop route A dispatches and " +
                "RESERVES its summed pickup manifest (ReserveCycleEscrow reservedSources=1), fires only its " +
                "first window, and the still-reserved second window blocks competitor B on its OWN crossing " +
                "with the M6 escrow token source-reserved:<pid>:<name>:<resource>:<routeA> and " +
                "short-cause=escrow naming route A. Tick 2 - A's second window fires, releasing the hold and " +
                "PHYSICALLY DEBITING the same amount in the same instant, so B stays blocked on UNCHANGED " +
                "numbers with the cause flipped to physical. That flip is the reserve/release pre-image " +
                "invariant driven live: the escrow withholds exactly what the debit takes - no double-claim, " +
                "no over-block. Auto-spawns the shared source; skips with a named reason when it cannot be " +
                "provided or falls outside the [12,18) LiquidFuel band the phases need")]
        public IEnumerator Escrow_MultiStopHoldBlocksStoredCompetitor_ThenCauseFlipsToPhysical()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            var fixture = new UnloadedFuelVesselFixture.EnsureResult();
            try
            {
                IEnumerator ensure = EnsureSharedSource(fixture);
                while (ensure.MoveNext())
                    yield return ensure.Current;

                Vessel source = fixture.Vessel;
                double storedBefore = ProbeSourceStored(source);
                var arrange = new ContentionArrangement("hold-then-cause-flip", source);

                try
                {
                    arrange.Arm();

                    // ---- TICK 1: A dispatches + reserves + fires window 0; B blocks
                    //      on the still-held window-1 portion. ----
                    arrange.RunTick(Tick1UT);

                    double reservedAfterTick1 = ReservedAgainstB(arrange);
                    InGameAssert.ApproxEqual(WindowAmountA1, reservedAfterTick1, ResourceTolerance,
                        "After tick 1 route A must still hold its UN-FIRED window's portion " +
                        $"({WindowAmountA1.ToString("R", IC)} LF) against route B; " +
                        $"OtherRoutesReservedFor read {reservedAfterTick1.ToString("R", IC)}. A zero here " +
                        "means the cycle completed (the delivery dock was reached) and the hold was swept");
                    InGameAssert.IsTrue(RouteStore.HasEscrow(arrange.RouteAId),
                        "Route A must be holding escrow across the dispatch-to-window gap after tick 1");

                    // PHASE 1 (reserved), from the production reserve line.
                    arrange.AssertLogged(
                        "ReserveCycleEscrow: route " + arrange.ShortA + " cycle=cycle-0 context=dispatch "
                        + "reservedSources=1",
                        "the dispatch-time reserve line naming ONE summed source");
                    // A fired only its first window (the cycle is still open).
                    arrange.AssertLogged("LoopRoute(multi): route " + arrange.ShortA + " cycle=cycle-0",
                        "route A's multi-stop cycle line");
                    double storedAfterTick1 = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedBefore - WindowAmountA0, storedAfterTick1, ResourceTolerance,
                        $"Only route A's FIRST window ({WindowAmountA0.ToString("R", IC)} LF) may have been " +
                        $"debited on tick 1 (before={storedBefore.ToString("R", IC)} " +
                        $"after={storedAfterTick1.ToString("R", IC)})");

                    // PHASE 2 (blocked, escrow-caused), from B's OWN crossing.
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route bAfterTick1),
                        "Route B disappeared from the store during tick 1");
                    InGameAssert.AreEqual(0, bAfterTick1.CompletedCycles,
                        "Route B must NOT have completed a cycle while route A holds the source");
                    InGameAssert.AreEqual(1, bAfterTick1.SkippedCycles,
                        "Route B's blocked crossing must have bumped SkippedCycles exactly once");
                    arrange.AssertLogged(
                        "LoopRoute: route " + arrange.ShortB + " cycle=cycle-0 BLOCKED "
                        + "kind=OriginLacksCargo reason=source-reserved:"
                        + source.persistentId.ToString(IC),
                        "route B's BLOCKED line carrying the M6 escrow hold token for the shared source");
                    arrange.AssertLogged(
                        "PickupSourcesHaveCargo: route " + arrange.ShortB + " short-cause=escrow "
                        + "pid=" + source.persistentId.ToString(IC),
                        "the escrow-cause classification line for route B");
                    arrange.AssertLogged("reservingRouteId=" + arrange.ShortA,
                        "the classification line must name route A as the reserving route");

                    // ---- TICK 2: A's window 1 fires - release AND debit in the same
                    //      instant - so B's availability is unchanged and only the
                    //      CAUSE moves. ----
                    arrange.ClearLog();
                    arrange.RunTick(Tick2UT);

                    double storedAfterTick2 = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedBefore - ReservedTotalA, storedAfterTick2, ResourceTolerance,
                        "After tick 2 route A must have physically debited BOTH windows " +
                        $"({ReservedTotalA.ToString("R", IC)} LF total; " +
                        $"after={storedAfterTick2.ToString("R", IC)})");
                    arrange.AssertLogged(
                        "ReleaseWindowEscrow: route " + arrange.ShortA + " cycle=cycle-0 pid="
                        + source.persistentId.ToString(IC),
                        "the window-1 release line against the same source pid the reserve keyed on");
                    double reservedAfterTick2 = ReservedAgainstB(arrange);
                    InGameAssert.ApproxEqual(0.0, reservedAfterTick2, ResourceTolerance,
                        "After route A's last pickup window fires, its reservation must net to zero " +
                        $"(read {reservedAfterTick2.ToString("R", IC)})");

                    // PHASE 3 (cause flip). The numbers B sees did NOT move: the netted
                    // availability during the hold equals the raw availability after the
                    // debit. Only the classification changes.
                    double nettedDuringHold = RoutePickupSourceGate.NettedAvailable(
                        storedAfterTick1, WindowAmountA1);
                    InGameAssert.ApproxEqual(nettedDuringHold, storedAfterTick2, ResourceTolerance,
                        "THE PRE-IMAGE INVARIANT: what route B could rely on WHILE route A held " +
                        $"({nettedDuringHold.ToString("R", IC)}) must equal the raw amount left AFTER route " +
                        $"A's debit ({storedAfterTick2.ToString("R", IC)}) - the escrow withholds exactly " +
                        "what the debit takes");
                    arrange.AssertLogged(
                        "PickupSourcesHaveCargo: route " + arrange.ShortB + " short-cause=physical "
                        + "pid=" + source.persistentId.ToString(IC),
                        "route B's hold cause must have FLIPPED to physical once the reserved cargo was " +
                        "actually taken");
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route bAfterTick2),
                        "Route B disappeared from the store during tick 2");
                    InGameAssert.AreEqual(0, bAfterTick2.CompletedCycles,
                        "Route B must still not have completed a cycle - the cargo went to route A");
                    InGameAssert.AreEqual(2, bAfterTick2.SkippedCycles,
                        "Route B's second blocked crossing must have bumped SkippedCycles to 2");

                    ParsekLog.Info("TestRunner",
                        "EscrowContention: cell=hold-then-cause-flip reserved=1 blocked=1 "
                        + "causeAfterWindow=physical eligibleAfterRouteRemoval=0"
                        + " routeA=" + arrange.ShortA + " routeB=" + arrange.ShortB
                        + " sourcePid=" + source.persistentId.ToString(IC)
                        + " stored=" + storedBefore.ToString("R", IC)
                        + " heldAcrossGap=" + WindowAmountA1.ToString("R", IC)
                        + " nettedDuringHold=" + nettedDuringHold.ToString("R", IC)
                        + " rawAfterDebit=" + storedAfterTick2.ToString("R", IC));
                }
                finally
                {
                    arrange.Teardown();
                }
            }
            finally
            {
                UnloadedFuelVesselFixture.Cleanup(fixture);
            }
            yield break;
        }

        // ==================================================================
        // Cell 2: removing the holder mid-cycle frees the source
        // ==================================================================

        [InGameTest(Category = "RouteEscrowContention", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier C item 10 phases 1-2 then 4: the same two STORED routes on one physical " +
                "source, but instead of letting route A's second window take the reserved cargo, route A is " +
                "REMOVED mid-cycle - the player-reachable release that frees the hold WITHOUT debiting " +
                "anything (RouteStore.RemoveRoute -> DropRouteEscrow). Competitor B, blocked with " +
                "short-cause=escrow on the tick before, is then ELIGIBLE on its next crossing and physically " +
                "picks the cargo up. This is the only shape in which a release makes a competitor eligible: " +
                "a release at A's own window is accompanied by the debit it was the pre-image of, so it " +
                "cannot. Auto-spawns the shared source; skips with a named reason when it cannot be provided " +
                "or falls outside the [12,18) LiquidFuel band the phases need")]
        public IEnumerator Escrow_RouteRemovalMidCycleReleasesHold_CompetitorBecomesEligible()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            var fixture = new UnloadedFuelVesselFixture.EnsureResult();
            try
            {
                IEnumerator ensure = EnsureSharedSource(fixture);
                while (ensure.MoveNext())
                    yield return ensure.Current;

                Vessel source = fixture.Vessel;
                double storedBefore = ProbeSourceStored(source);
                var arrange = new ContentionArrangement("removal-releases-hold", source);

                try
                {
                    arrange.Arm();

                    // ---- TICK 1: identical to cell 1 - A reserves and holds, B blocks. ----
                    arrange.RunTick(Tick1UT);

                    InGameAssert.ApproxEqual(WindowAmountA1, ReservedAgainstB(arrange), ResourceTolerance,
                        "After tick 1 route A must hold its un-fired window's portion against route B");
                    arrange.AssertLogged(
                        "ReserveCycleEscrow: route " + arrange.ShortA + " cycle=cycle-0 context=dispatch "
                        + "reservedSources=1",
                        "the dispatch-time reserve line naming ONE summed source");
                    arrange.AssertLogged(
                        "LoopRoute: route " + arrange.ShortB + " cycle=cycle-0 BLOCKED "
                        + "kind=OriginLacksCargo reason=source-reserved:"
                        + source.persistentId.ToString(IC),
                        "route B's BLOCKED line carrying the M6 escrow hold token");
                    arrange.AssertLogged(
                        "PickupSourcesHaveCargo: route " + arrange.ShortB + " short-cause=escrow",
                        "the escrow-cause classification line for route B");
                    double storedAfterTick1 = ProbeSourceStored(source);

                    // ---- REMOVE route A mid-cycle. Its un-fired window never debits,
                    //      so the drop frees cargo that is still physically there. ----
                    arrange.ClearLog();
                    InGameAssert.IsTrue(RouteStore.RemoveRoute(arrange.RouteAId),
                        "RemoveRoute must report the removal of the holding route A");
                    arrange.RouteARemoved = true;
                    arrange.AssertLogged(
                        "DropRouteEscrow routeId=" + arrange.ShortA + " droppedPids=1 droppedResourceEntries=1",
                        "removing the holder must DROP its live reservation (the no-cargo release)");
                    arrange.AssertLogged("Route " + arrange.ShortA + " removed",
                        "the store's removal line");
                    InGameAssert.IsFalse(RouteStore.HasEscrow(arrange.RouteAId),
                        "Route A must hold no escrow once removed");
                    InGameAssert.ApproxEqual(0.0, ReservedAgainstB(arrange), ResourceTolerance,
                        "Route B must see nothing reserved against it once route A is gone");
                    InGameAssert.ApproxEqual(storedAfterTick1, ProbeSourceStored(source), ResourceTolerance,
                        "Removing route A must NOT move any cargo - the hold is dropped, not debited");

                    // ---- TICK 2: B's next crossing. The source physically covers it
                    //      now that nothing is reserved, so B dispatches and picks up. ----
                    int beforeLedger = RouteEventLog.Events != null ? RouteEventLog.Events.Count : 0;
                    arrange.RunTick(Tick2UT);

                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route bAfterTick2),
                        "Route B disappeared from the store during tick 2");
                    InGameAssert.AreEqual(1, bAfterTick2.CompletedCycles,
                        "Route B must complete exactly one cycle once the hold is gone " +
                        $"(SkippedCycles={bAfterTick2.SkippedCycles.ToString(IC)})");
                    InGameAssert.AreEqual(1, bAfterTick2.SkippedCycles,
                        "Route B's skip count must stay at the ONE blocked crossing from tick 1");
                    double storedAfterTick2 = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedAfterTick1 - NeedB, storedAfterTick2, ResourceTolerance,
                        $"Route B must physically pick up its {NeedB.ToString("R", IC)} LF once eligible " +
                        $"(before={storedAfterTick1.ToString("R", IC)} " +
                        $"after={storedAfterTick2.ToString("R", IC)})");
                    CountNewPickupRows(beforeLedger, arrange.RouteBId,
                        out int dispatchedB, out int pickedUpB);
                    InGameAssert.AreEqual(1, dispatchedB,
                        "Exactly one RouteDispatched row for route B's newly-eligible cycle");
                    InGameAssert.AreEqual(1, pickedUpB,
                        "Exactly one RouteCargoPickedUp row for route B's newly-eligible cycle");
                    arrange.AssertLogged(
                        "EmitLoopCycle: route " + arrange.ShortB + " cycle=cycle-1",
                        "route B's own cycle-emission line (its cycleId advanced past the blocked cycle-0)");

                    ParsekLog.Info("TestRunner",
                        "EscrowContention: cell=removal-releases-hold reserved=1 blocked=1 "
                        + "causeAfterWindow=escrow eligibleAfterRouteRemoval=1"
                        + " routeA=" + arrange.ShortA + " routeB=" + arrange.ShortB
                        + " sourcePid=" + source.persistentId.ToString(IC)
                        + " stored=" + storedBefore.ToString("R", IC)
                        + " freedByRemoval=" + WindowAmountA1.ToString("R", IC)
                        + " pickedUpByB=" + NeedB.ToString("R", IC));
                }
                finally
                {
                    arrange.Teardown();
                }
            }
            finally
            {
                UnloadedFuelVesselFixture.Cleanup(fixture);
            }
            yield break;
        }

        // ==================================================================
        // Cell 3: a scene switch mid-cycle drops the hold; the next tick rebuilds it
        // ==================================================================

        // The gap tick: after A's dock 0 (1500) and before A's dock 1 (2000), with no
        // window of A due, and after B's second dock (1650 on GapCadenceB).
        private const double GapTickUT = 1660.0;

        [InGameTest(Category = "RouteEscrowContention", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "ROUTE-ESCROW-LOST-ON-SCENE-SWITCH live proof (roadmap IR-10): the same two STORED " +
                "routes on one physical source. Tick 1 - multi-stop route A dispatches, reserves its summed " +
                "manifest and fires only its first window. Then the PRODUCTION scene-switch handler " +
                "(ParsekScenario.OnGameSceneSwitchClearEscrow, the onGameSceneSwitchRequested subscriber) " +
                "clears every reservation, as a FLIGHT->FLIGHT switch does. On the next tick, where no window " +
                "of A is due, the tick pre-pass ReEstablishInFlightCycleEscrow must rebuild A's un-fired " +
                "window hold BEFORE competitor B gates, so B stays BLOCKED with short-cause=escrow instead of " +
                "draining the cargo A already dispatched for. Tick 2 - A's second window then debits its FULL " +
                "amount. Before the fix B picked up its 8 LF in the gap and A's second window came up short. " +
                "Auto-spawns the shared source; skips with a named reason when it cannot be provided or falls " +
                "outside the [12,18) LiquidFuel band")]
        public IEnumerator Escrow_SceneSwitchClearMidCycle_HoldRebuiltBeforeCompetitorCrosses()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            var fixture = new UnloadedFuelVesselFixture.EnsureResult();
            try
            {
                IEnumerator ensure = EnsureSharedSource(fixture);
                while (ensure.MoveNext())
                    yield return ensure.Current;

                Vessel source = fixture.Vessel;
                double storedBefore = ProbeSourceStored(source);
                var arrange = new ContentionArrangement(
                    "scene-switch-rebuilds-hold", source, competitorCadence: GapCadenceB);

                try
                {
                    arrange.Arm();

                    // ---- TICK 1: identical to cells 1 and 2 - A reserves and holds. ----
                    arrange.RunTick(Tick1UT);

                    InGameAssert.ApproxEqual(WindowAmountA1, ReservedAgainstB(arrange), ResourceTolerance,
                        "After tick 1 route A must hold its un-fired window's portion against route B");
                    arrange.AssertLogged(
                        "ReserveCycleEscrow: route " + arrange.ShortA + " cycle=cycle-0 context=dispatch "
                        + "reservedSources=1",
                        "the dispatch-time reserve line naming ONE summed source");
                    double storedAfterTick1 = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedBefore - WindowAmountA0, storedAfterTick1, ResourceTolerance,
                        $"Only route A's FIRST window ({WindowAmountA0.ToString("R", IC)} LF) may have been " +
                        $"debited on tick 1 (before={storedBefore.ToString("R", IC)} " +
                        $"after={storedAfterTick1.ToString("R", IC)})");

                    // ---- SCENE SWITCH: the production handler drops every hold. ----
                    arrange.ClearLog();
                    InvokeProductionSceneSwitchEscrowClear();
                    arrange.AssertLogged(
                        "ClearAllEscrow reason=scene-switch FLIGHT->FLIGHT clearedRoutes=1",
                        "the scene-switch handler's clear line");
                    InGameAssert.IsFalse(RouteStore.HasEscrow(arrange.RouteAId),
                        "The scene-switch clear must have dropped route A's escrow");
                    InGameAssert.ApproxEqual(0.0, ReservedAgainstB(arrange), ResourceTolerance,
                        "Right after the clear nothing is reserved against route B");

                    // ---- GAP TICK: no window of A is due. The pre-pass must rebuild
                    //      A's hold before B's crossing gates on the source. ----
                    int beforeGapLedger = RouteEventLog.Events != null ? RouteEventLog.Events.Count : 0;
                    arrange.ClearLog();
                    arrange.RunTick(GapTickUT);

                    arrange.AssertLogged(
                        "ReEstablishInFlightCycleEscrow: route " + arrange.ShortA + " cycle=cycle-0 "
                        + "cycleIdx=0 escrow re-established",
                        "the tick pre-pass line rebuilding route A's in-flight hold");
                    arrange.AssertLogged(
                        "ReserveCycleEscrow: route " + arrange.ShortA + " cycle=cycle-0 "
                        + "context=resume-reestablish reservedSources=1",
                        "the re-reserve line for A's un-fired window on the shared source");
                    InGameAssert.ApproxEqual(WindowAmountA1, ReservedAgainstB(arrange), ResourceTolerance,
                        "After the gap tick route A must again hold exactly its un-fired window's portion " +
                        $"({WindowAmountA1.ToString("R", IC)} LF), not the summed manifest");
                    arrange.AssertLogged(
                        "LoopRoute: route " + arrange.ShortB + " cycle=cycle-1 BLOCKED "
                        + "kind=OriginLacksCargo reason=source-reserved:"
                        + source.persistentId.ToString(IC),
                        "route B's gap-tick BLOCKED line carrying the rebuilt escrow hold token");
                    arrange.AssertLogged(
                        "PickupSourcesHaveCargo: route " + arrange.ShortB + " short-cause=escrow "
                        + "pid=" + source.persistentId.ToString(IC),
                        "the escrow-cause classification line for route B in the gap");
                    InGameAssert.ApproxEqual(storedAfterTick1, ProbeSourceStored(source), ResourceTolerance,
                        "No cargo may leave the source in the gap: route B must not drain what route A " +
                        "dispatched for");
                    CountNewPickupRows(beforeGapLedger, arrange.RouteBId,
                        out int gapDispatchedB, out int gapPickedUpB);
                    InGameAssert.AreEqual(0, gapPickedUpB,
                        "Route B must write no pickup row in the gap (dispatched=" +
                        gapDispatchedB.ToString(IC) + ")");
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route bAfterGap),
                        "Route B disappeared from the store during the gap tick");
                    InGameAssert.AreEqual(0, bAfterGap.CompletedCycles,
                        "Route B must not complete a cycle while route A's rebuilt hold stands");
                    InGameAssert.AreEqual(2, bAfterGap.SkippedCycles,
                        "Route B's gap-tick blocked crossing must have bumped SkippedCycles to 2");

                    // ---- TICK 2: A's second window takes its FULL amount. ----
                    arrange.ClearLog();
                    arrange.RunTick(Tick2UT);

                    double storedAfterTick2 = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedBefore - ReservedTotalA, storedAfterTick2, ResourceTolerance,
                        "After tick 2 route A must have physically debited BOTH windows in full " +
                        $"({ReservedTotalA.ToString("R", IC)} LF total; " +
                        $"after={storedAfterTick2.ToString("R", IC)})");
                    arrange.AssertLogged(
                        "ReleaseWindowEscrow: route " + arrange.ShortA + " cycle=cycle-0 pid="
                        + source.persistentId.ToString(IC),
                        "the window-1 release line against the rebuilt reservation");
                    InGameAssert.ApproxEqual(0.0, ReservedAgainstB(arrange), ResourceTolerance,
                        "After route A's last pickup window fires, its reservation must net to zero");
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route bAfterTick2),
                        "Route B disappeared from the store during tick 2");
                    InGameAssert.AreEqual(0, bAfterTick2.CompletedCycles,
                        "Route B must still not have completed a cycle - the cargo went to route A");

                    ParsekLog.Info("TestRunner",
                        "EscrowContention: cell=scene-switch-rebuilds-hold reserved=1 clearedBySceneSwitch=1 "
                        + "reestablishedInGap=1 blockedInGap=1 fullSecondWindow=1"
                        + " routeA=" + arrange.ShortA + " routeB=" + arrange.ShortB
                        + " sourcePid=" + source.persistentId.ToString(IC)
                        + " stored=" + storedBefore.ToString("R", IC)
                        + " heldAcrossSwitch=" + WindowAmountA1.ToString("R", IC)
                        + " rawAfterDebit=" + storedAfterTick2.ToString("R", IC));
                }
                finally
                {
                    arrange.Teardown();
                }
            }
            finally
            {
                UnloadedFuelVesselFixture.Cleanup(fixture);
            }
            yield break;
        }

        // ==================================================================
        // Cell 4: a docked-origin route nets the other route's escrow at its origin
        // ==================================================================

        [InGameTest(Category = "RouteEscrowContention", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW live proof: multi-stop route A reserves its two " +
                "pickup windows (4 + 6 LF) at depot D and fires only the first; competitor route O, whose " +
                "DOCKED ORIGIN is D and whose cost manifest needs 8 LF, must HOLD on its own crossing with the " +
                "M6 escrow token source-reserved:<pid>:<name>:LiquidFuel:<routeA> (D physically holds 11, but " +
                "only 5 are not reserved) and must NOT debit D. A's second window then takes its full 6, the " +
                "competitor's cause flips to physical, and A's delivery window writes exactly what A picked up " +
                "(10), with no supply-cap line. Before the fix O debited 8 at dispatch, A's second window came " +
                "up short and the delivery still wrote the full 10. Auto-spawns the shared source; skips with a " +
                "named reason when it cannot be provided or falls outside the [12,18) LiquidFuel band")]
        public IEnumerator Escrow_DockedOriginCompetitorHoldsOnReservedDepot_HolderDeliversWhatItPickedUp()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            var fixture = new UnloadedFuelVesselFixture.EnsureResult();
            try
            {
                IEnumerator ensure = EnsureSharedSource(fixture);
                while (ensure.MoveNext())
                    yield return ensure.Current;

                Vessel source = fixture.Vessel;
                double storedBefore = ProbeSourceStored(source);
                var arrange = new ContentionArrangement(
                    "docked-origin-holds", source, CompetitorShape.DockedOrigin);

                try
                {
                    arrange.Arm();
                    Vessel target = arrange.DeliveryTarget;
                    if (target == null || target == source)
                        InGameAssert.Skip("PRECONDITION: no live active vessel to take route A's delivery");
                    double targetBefore = ProbeDeliveryTargetStored(target);
                    int ledgerStart = RouteEventLog.Events != null ? RouteEventLog.Events.Count : 0;
                    string pid = source.persistentId.ToString(IC);

                    // ---- TICK 1: A dispatches, reserves 10 and fires window 0 (4).
                    //      O's origin gate sees raw 11, netted 5 against its need of 8. ----
                    arrange.RunTick(Tick1UT);

                    InGameAssert.ApproxEqual(WindowAmountA1, ReservedAgainstB(arrange), ResourceTolerance,
                        "After tick 1 route A must still hold its un-fired window's portion against the " +
                        "docked-origin competitor");
                    arrange.AssertLogged(
                        "ReserveCycleEscrow: route " + arrange.ShortA + " cycle=cycle-0 context=dispatch "
                        + "reservedSources=1",
                        "the dispatch-time reserve line naming ONE summed source");
                    double storedAfterTick1 = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedBefore - WindowAmountA0, storedAfterTick1, ResourceTolerance,
                        "Only route A's FIRST window may have left depot D on tick 1 - the docked-origin " +
                        $"competitor must NOT have debited its {NeedB.ToString("R", IC)} LF cost " +
                        $"(before={storedBefore.ToString("R", IC)} after={storedAfterTick1.ToString("R", IC)})");
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route oAfterTick1),
                        "The docked-origin competitor disappeared from the store during tick 1");
                    InGameAssert.AreEqual(0, oAfterTick1.CompletedCycles,
                        "The docked-origin competitor must NOT run a cycle on cargo route A reserved");
                    InGameAssert.AreEqual(1, oAfterTick1.SkippedCycles,
                        "The docked-origin competitor's blocked crossing must bump SkippedCycles exactly once");
                    arrange.AssertLogged(
                        "LoopRoute: route " + arrange.ShortB + " cycle=cycle-0 BLOCKED "
                        + "kind=OriginLacksCargo reason=source-reserved:" + pid,
                        "the docked-origin competitor's BLOCKED line carrying the M6 escrow token for depot D");
                    arrange.AssertLogged(
                        "OriginHasCargo: route " + arrange.ShortB + " short-cause=escrow pid=" + pid,
                        "the ORIGIN gate's escrow-cause classification line");
                    arrange.AssertLogged("reservingRouteId=" + arrange.ShortA,
                        "the origin classification line must name route A as the reserving route");
                    double nettedAtOrigin = RoutePickupSourceGate.NettedAvailable(
                        storedAfterTick1, WindowAmountA1);

                    // ---- TICK 2: A's window 1 takes its FULL 6; the competitor's
                    //      short is now physical (5 left, nothing reserved). ----
                    arrange.ClearLog();
                    arrange.RunTick(Tick2UT);

                    double storedAfterTick2 = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedBefore - ReservedTotalA, storedAfterTick2, ResourceTolerance,
                        "After tick 2 route A must have taken BOTH windows in full " +
                        $"({ReservedTotalA.ToString("R", IC)} LF; after={storedAfterTick2.ToString("R", IC)})");
                    arrange.AssertNotLogged(
                        "PickupDebit: route " + arrange.ShortA + " cycle=cycle-0 SHORT at apply",
                        "route A pickup SHORT line - the reserved cargo must still be there for its window");
                    arrange.AssertLogged(
                        "OriginHasCargo: route " + arrange.ShortB + " short-cause=physical pid=" + pid,
                        "the competitor's origin short must read PHYSICAL once A took the reserved cargo");

                    // ---- TICK 3: A's delivery window; it must write exactly what A
                    //      picked up, with no supply cap needed. ----
                    arrange.ClearLog();
                    arrange.RunTick(Tick3UT);

                    arrange.AssertNotLogged("supply short this cycle",
                        "delivery supply-cap line - route A's supply was full");
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteAId, out Route aAfterTick3),
                        "Route A disappeared from the store during tick 3");
                    InGameAssert.AreEqual(1, aAfterTick3.CompletedCycles,
                        "Route A must complete cycle-0 at its delivery dock");
                    double pickedUpA = SumRouteRowAmount(ledgerStart, arrange.RouteAId,
                        RouteEventType.RouteCargoPickedUp, -1);
                    double deliveredA = SumRouteRowAmount(ledgerStart, arrange.RouteAId,
                        RouteEventType.RouteCargoDelivered, -1);
                    double targetDelta = ProbeDeliveryTargetStored(target) - targetBefore;
                    InGameAssert.ApproxEqual(ReservedTotalA, pickedUpA, ResourceTolerance,
                        $"Route A's pickup rows must total its full {ReservedTotalA.ToString("R", IC)} LF");
                    InGameAssert.ApproxEqual(pickedUpA, deliveredA, ResourceTolerance,
                        $"Route A must deliver exactly what it picked up (pickedUp={pickedUpA.ToString("R", IC)} " +
                        $"delivered={deliveredA.ToString("R", IC)})");
                    InGameAssert.ApproxEqual(deliveredA, targetDelta, ResourceTolerance,
                        $"The delivery target's LiquidFuel must rise by the delivered amount " +
                        $"(delivered={deliveredA.ToString("R", IC)} rise={targetDelta.ToString("R", IC)})");
                    InGameAssert.ApproxEqual(storedAfterTick2, ProbeSourceStored(source), ResourceTolerance,
                        "Nothing may leave depot D on tick 3");

                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route oAfterTick3),
                        "The docked-origin competitor disappeared from the store during tick 3");
                    InGameAssert.AreEqual(0, oAfterTick3.CompletedCycles,
                        "The docked-origin competitor must never run a cycle in this cell");
                    int oDispatched = CountRouteRows(ledgerStart, arrange.RouteBId, RouteEventType.RouteDispatched);
                    int oDebited = CountRouteRows(ledgerStart, arrange.RouteBId, RouteEventType.RouteCargoDebited);
                    InGameAssert.AreEqual(0, oDispatched + oDebited,
                        "The docked-origin competitor must write no dispatch or origin-debit row " +
                        $"(dispatched={oDispatched.ToString(IC)} debited={oDebited.ToString(IC)})");

                    ParsekLog.Info("TestRunner",
                        "EscrowContention: cell=docked-origin-holds reserved=1 originBlocked=1 "
                        + "originCauseAfterWindow=physical originDebited=0 supplyCapped=0"
                        + " routeA=" + arrange.ShortA + " routeO=" + arrange.ShortB
                        + " sourcePid=" + pid
                        + " stored=" + Amt(storedBefore)
                        + " heldAcrossGap=" + Amt(WindowAmountA1)
                        + " originNeed=" + Amt(NeedB)
                        + " originRaw=" + Amt(storedAfterTick1)
                        + " originNetted=" + Amt(nettedAtOrigin)
                        + " rawAfterDebit=" + Amt(storedAfterTick2)
                        + " pickedUpByA=" + Amt(pickedUpA)
                        + " deliveredByA=" + Amt(deliveredA));
                }
                finally
                {
                    arrange.Teardown();
                }
            }
            finally
            {
                UnloadedFuelVesselFixture.Cleanup(fixture);
            }
            yield break;
        }

        // ==================================================================
        // Cell 5: a short pickup caps the delivery at what was picked up
        // ==================================================================

        [InGameTest(Category = "RouteEscrowContention", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW delivery cap, live: multi-stop route A dispatches, " +
                "reserves 4 + 6 LF at depot D and fires its first window; the depot is then drained to 2 LF " +
                "(the player emptying it between dispatch and the pickup window), so A's second window picks up " +
                "only 2 of its 6. A's delivery window must then write exactly what A picked up (6, not the " +
                "recorded 10) and log the supply-cap warning naming the 4 LF deficit. Before the fix the " +
                "delivery wrote the full recorded 10 and created 4 LF. Auto-spawns the shared source; skips with " +
                "a named reason when it cannot be provided or falls outside the [12,18) LiquidFuel band")]
        public IEnumerator Escrow_DepotDrainedBeforePickupWindow_DeliveryCappedAtWhatWasPickedUp()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            var fixture = new UnloadedFuelVesselFixture.EnsureResult();
            try
            {
                IEnumerator ensure = EnsureSharedSource(fixture);
                while (ensure.MoveNext())
                    yield return ensure.Current;

                Vessel source = fixture.Vessel;
                double storedBefore = ProbeSourceStored(source);
                var arrange = new ContentionArrangement(
                    "short-pickup-caps-delivery", source, CompetitorShape.None);

                try
                {
                    arrange.Arm();
                    Vessel target = arrange.DeliveryTarget;
                    if (target == null || target == source)
                        InGameAssert.Skip("PRECONDITION: no live active vessel to take route A's delivery");
                    double targetBefore = ProbeDeliveryTargetStored(target);
                    int ledgerStart = RouteEventLog.Events != null ? RouteEventLog.Events.Count : 0;

                    // ---- TICK 1: A dispatches, reserves and fires window 0 (4). ----
                    arrange.RunTick(Tick1UT);
                    arrange.AssertLogged(
                        "ReserveCycleEscrow: route " + arrange.ShortA + " cycle=cycle-0 context=dispatch "
                        + "reservedSources=1",
                        "the dispatch-time reserve line naming ONE summed source");
                    InGameAssert.ApproxEqual(storedBefore - WindowAmountA0, ProbeSourceStored(source),
                        ResourceTolerance, "Only route A's FIRST window may have been debited on tick 1");

                    // ---- DRAIN depot D between the dispatch and A's second window. ----
                    DrainSourceLiquidFuelTo(source, DrainedStored);
                    InGameAssert.ApproxEqual(DrainedStored, ProbeSourceStored(source), ResourceTolerance,
                        $"The drain must leave depot D holding exactly {DrainedStored.ToString("R", IC)} LF");
                    ParsekLog.Verbose("TestRunner",
                        $"EscrowContention: cell={arrange.Label} drained source pid={arrange.SourcePid.ToString(IC)} "
                        + $"to {DrainedStored.ToString("R", IC)} LF between route A's windows");

                    // ---- TICK 2: A's window 1 wants 6 and gets the 2 left. ----
                    arrange.ClearLog();
                    arrange.RunTick(Tick2UT);
                    arrange.AssertLogged(
                        "PickupDebit: route " + arrange.ShortA + " cycle=cycle-0 SHORT at apply",
                        "route A's short pickup line on its second window");
                    double pickedUpWindow0 = SumRouteRowAmount(ledgerStart, arrange.RouteAId,
                        RouteEventType.RouteCargoPickedUp, 0);
                    double pickedUpWindow1 = SumRouteRowAmount(ledgerStart, arrange.RouteAId,
                        RouteEventType.RouteCargoPickedUp, 1);
                    InGameAssert.ApproxEqual(WindowAmountA0, pickedUpWindow0, ResourceTolerance,
                        "Route A's first window must have picked up its full amount");
                    InGameAssert.ApproxEqual(DrainedStored, pickedUpWindow1, ResourceTolerance,
                        "Route A's second window must have picked up only what the drained depot held");

                    // ---- TICK 3: the delivery is capped at what A picked up. ----
                    arrange.ClearLog();
                    arrange.RunTick(Tick3UT);

                    arrange.AssertLogged(
                        "Delivery: route " + arrange.ShortA + " cycle=cycle-0 stop=2 supply short this cycle - "
                        + "capping delivery to what is aboard: LiquidFuel=",
                        "the delivery supply-cap warning");
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteAId, out Route aAfterTick3),
                        "Route A disappeared from the store during tick 3");
                    InGameAssert.AreEqual(1, aAfterTick3.CompletedCycles,
                        "Route A must complete cycle-0 at its delivery dock");
                    double pickedUpA = pickedUpWindow0 + pickedUpWindow1;
                    double deliveredA = SumRouteRowAmount(ledgerStart, arrange.RouteAId,
                        RouteEventType.RouteCargoDelivered, -1);
                    double targetDelta = ProbeDeliveryTargetStored(target) - targetBefore;
                    InGameAssert.ApproxEqual(pickedUpA, deliveredA, ResourceTolerance,
                        $"Route A must deliver exactly what it picked up, not the recorded " +
                        $"{ReservedTotalA.ToString("R", IC)} (pickedUp={pickedUpA.ToString("R", IC)} " +
                        $"delivered={deliveredA.ToString("R", IC)})");
                    InGameAssert.ApproxEqual(deliveredA, targetDelta, ResourceTolerance,
                        $"The delivery target's LiquidFuel must rise by the delivered amount " +
                        $"(delivered={deliveredA.ToString("R", IC)} rise={targetDelta.ToString("R", IC)})");

                    ParsekLog.Info("TestRunner",
                        "EscrowContention: cell=short-pickup-caps-delivery reserved=1 shortPickup=1 "
                        + "deliveryCapped=1"
                        + " routeA=" + arrange.ShortA
                        + " sourcePid=" + arrange.SourcePid.ToString(IC)
                        + " stored=" + Amt(storedBefore)
                        + " drainedTo=" + Amt(DrainedStored)
                        + " pickedUpWindow0=" + Amt(pickedUpWindow0)
                        + " pickedUpWindow1=" + Amt(pickedUpWindow1)
                        + " recordedDelivery=" + Amt(ReservedTotalA)
                        + " supplyDeficit=" + Amt(ReservedTotalA - pickedUpA)
                        + " pickedUp=" + Amt(pickedUpA)
                        + " delivered=" + Amt(deliveredA));
                }
                finally
                {
                    arrange.Teardown();
                }
            }
            finally
            {
                UnloadedFuelVesselFixture.Cleanup(fixture);
            }
            yield break;
        }

        // ==================================================================
        // Cell 6: a launch waits while ships on the way will fill the station
        // ==================================================================

        [InGameTest(Category = "RouteEscrowContention", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "ROUTE-SHIPS-SENT-TO-A-STATION-THAT-WILL-BE-FULL live proof: two STORED Space Center " +
                "routes deliver LiquidFuel to ONE live station (the active vessel) with room for 10. The first " +
                "route's ship leaves with 12 aboard; the second route's launch comes while it is on the way and is " +
                "HELD with on-the-way:LiquidFuel, and no ship is shown for it. The first ship docks and delivers " +
                "exactly the room, 10. The second route's dock passes: no dispatch or delivery row, its run counts " +
                "as skipped. The station then uses 6; the second route's next ship leaves, is shown, and delivers " +
                "its 4. Skips only when there is no loaded active vessel")]
        public IEnumerator LaunchCheck_StationFilledByShipOnTheWay_SecondRouteWaitsUntilThereIsRoom()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            Vessel station = FlightGlobals.ActiveVessel;
            if (!RouteOrchestrator.EndpointStoreIsLiveParts(station))
                InGameAssert.Skip("PRECONDITION: no loaded active vessel to serve as the station");

            var arrange = new ContentionArrangement(
                "launch-waits-for-room", null, CompetitorShape.SharedStation, SecondCadence);
            try
            {
                arrange.Arm();
                int ledgerStart = RouteEventLog.Events != null ? RouteEventLog.Events.Count : 0;
                SetStationRoom(station, StationRoom);
                double storedBefore = ProbeDeliveryTargetStored(station);
                InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteAId, out Route first),
                    "The first route is not in the store");
                InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route second),
                    "The second route is not in the store");

                // ---- The first ship leaves: there is room and nothing is on the way. ----
                arrange.RunTick(FirstLaunchTickUT);

                arrange.AssertLogged(
                    "LaunchCheck: route " + arrange.ShortA + " loopCycle=0 leaves launchUT=1000 otherShipsUnderWay=0",
                    "the first route's launch line");
                InGameAssert.IsFalse(RouteLaunchGate.ShowsNoShip(first, FirstLaunchTickUT),
                    "The first route's ship must be shown from its launch on");

                // ---- The second launch: the ship on the way will fill the whole room. ----
                arrange.RunTick(SecondLaunchTickUT);

                arrange.AssertLogged(
                    "LaunchCheck: route " + arrange.ShortB + " loopCycle=0 HELD kind=DestinationFull "
                    + "reason=on-the-way:LiquidFuel shortfall=0 launchUT=1200 otherShipsUnderWay=1",
                    "the second route's held launch line");
                InGameAssert.AreEqual(
                    RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull, second.LastHoldKind,
                    "The second route's launch must be held as destination full");
                InGameAssert.AreEqual("on-the-way:LiquidFuel", second.LastHoldDetail,
                    "The hold must name the cargo on the way, not a full station");
                bool heldShipHidden = RouteLaunchGate.ShowsNoShip(second, SecondLaunchTickUT);
                InGameAssert.IsTrue(heldShipHidden, "No ship may be shown for the held launch");
                InGameAssert.IsFalse(RouteLaunchGate.ShowsNoShip(first, SecondLaunchTickUT),
                    "The first route's ship on the way must still be shown");
                InGameAssert.ApproxEqual(storedBefore, ProbeDeliveryTargetStored(station), ResourceTolerance,
                    "No launch may move cargo at the station");

                // ---- The first ship docks and fills the room. ----
                arrange.RunTick(FirstDockTickUT);

                double storedFull = ProbeDeliveryTargetStored(station);
                double roomLeft = ProbeStationRoom(station);
                double deliveredFirst = SumRouteRowAmount(ledgerStart, arrange.RouteAId,
                    RouteEventType.RouteCargoDelivered, -1);
                InGameAssert.AreEqual(1, first.CompletedCycles, "The first route must complete its run at its dock");
                InGameAssert.ApproxEqual(StationRoom, deliveredFirst, ResourceTolerance,
                    $"The first ship must deliver exactly the room (delivered={deliveredFirst.ToString("R", IC)})");
                InGameAssert.ApproxEqual(StationRoom, storedFull - storedBefore, ResourceTolerance,
                    "The station's LiquidFuel must rise by exactly the room it had " +
                    $"(before={storedBefore.ToString("R", IC)} after={storedFull.ToString("R", IC)})");
                InGameAssert.ApproxEqual(0.0, roomLeft, ResourceTolerance,
                    $"The station must be full after the first dock (room={roomLeft.ToString("R", IC)})");

                // ---- The second route's dock passes with no ship to arrive. ----
                arrange.RunTick(SecondDockTickUT);

                arrange.AssertLogged(
                    "LoopRoute: route " + arrange.ShortB + " cycle=cycle-0 BLOCKED "
                    + "kind=DestinationFull reason=on-the-way:LiquidFuel",
                    "the second route's skipped run at its dock");
                InGameAssert.AreEqual(1, second.SkippedCycles, "The held run must count as skipped exactly once");
                InGameAssert.AreEqual(0, second.CompletedCycles, "The held run must not complete");
                int heldRunRows =
                    CountRouteRows(ledgerStart, arrange.RouteBId, RouteEventType.RouteDispatched)
                    + CountRouteRows(ledgerStart, arrange.RouteBId, RouteEventType.RouteCargoDelivered);
                InGameAssert.AreEqual(0, heldRunRows, "The held run must write no dispatch or delivery row");
                InGameAssert.ApproxEqual(storedFull, ProbeDeliveryTargetStored(station), ResourceTolerance,
                    "Nothing may arrive with the held run");

                // ---- The station uses some of its fuel; the next launch leaves. ----
                SetStationRoom(station, StationEmptiedBy);
                double storedEmptied = ProbeDeliveryTargetStored(station);
                arrange.RunTick(SecondRelaunchTickUT);

                arrange.AssertLogged(
                    "LaunchCheck: route " + arrange.ShortB + " loopCycle=1 leaves launchUT=1700 otherShipsUnderWay=0",
                    "the second route's next launch line");
                bool nextShipShown = !RouteLaunchGate.ShowsNoShip(second, SecondRelaunchTickUT);
                InGameAssert.IsTrue(nextShipShown, "The second route's next ship must be shown");
                InGameAssert.AreEqual(
                    RouteDispatchEvaluator.EligibilityFailureKind.None, second.LastHoldKind,
                    "The hold must be gone once a ship leaves");

                arrange.RunTick(SecondRedockTickUT);

                double deliveredSecond = SumRouteRowAmount(ledgerStart, arrange.RouteBId,
                    RouteEventType.RouteCargoDelivered, -1);
                double rise = ProbeDeliveryTargetStored(station) - storedEmptied;
                InGameAssert.AreEqual(1, second.CompletedCycles, "The second route must complete its next run");
                InGameAssert.AreEqual(1, second.SkippedCycles, "The second route's skip count must stay at 1");
                InGameAssert.AreEqual(1, first.CompletedCycles, "The first route must not fly again in this cell");
                InGameAssert.ApproxEqual(SecondCargo, deliveredSecond, ResourceTolerance,
                    $"The second ship must deliver its whole cargo (delivered={deliveredSecond.ToString("R", IC)})");
                InGameAssert.ApproxEqual(deliveredSecond, rise, ResourceTolerance,
                    "The station's LiquidFuel must rise by the delivered amount " +
                    $"(delivered={deliveredSecond.ToString("R", IC)} rise={rise.ToString("R", IC)})");

                ParsekLog.Info("TestRunner",
                    "EscrowContention: cell=launch-waits-for-room heldOnTheWay=1"
                    + " heldShipShown=" + (heldShipHidden ? "0" : "1")
                    + " skipped=" + second.SkippedCycles.ToString(IC)
                    + " nextShipShown=" + (nextShipShown ? "1" : "0")
                    + " routeA=" + arrange.ShortA + " routeB=" + arrange.ShortB
                    + " stationPid=" + station.persistentId.ToString(IC)
                    + " room=" + Amt(StationRoom)
                    + " firstCargo=" + Amt(FirstCargo)
                    + " deliveredByA=" + Amt(deliveredFirst)
                    + " roomAfterFirst=" + Amt(roomLeft)
                    + " heldRunRows=" + heldRunRows.ToString(IC)
                    + " emptiedBy=" + Amt(storedFull - storedEmptied)
                    + " deliveredByB=" + Amt(deliveredSecond));
            }
            finally
            {
                arrange.Teardown();
            }
            yield break;
        }

        // ==================================================================
        // Cell 7: the depot keeps a load for the more important route
        // ==================================================================

        [InGameTest(Category = "RouteEscrowContention", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "ROUTE-PRIORITY-AT-A-SHARED-DEPOT live proof: two STORED routes start at ONE depot with 15 " +
                "LiquidFuel. The busy route takes 4 each time; the important one (priority +1) takes 8 and leaves " +
                "later. The busy route's first ship leaves, because 4 fit above the kept 8. Its second launch finds " +
                "11 and is HELD with source-kept:<pid>:<name>:LiquidFuel:<important route>, short of 1. Then the " +
                "important ship leaves and delivers its 8. Skips with a named reason when the depot cannot be " +
                "provided or falls outside the [12,18) LiquidFuel band")]
        public IEnumerator Priority_DepotKeepsTheImportantRoutesLoad_BusyRouteWaits()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            var fixture = new UnloadedFuelVesselFixture.EnsureResult();
            try
            {
                IEnumerator ensure = EnsureSharedSource(fixture);
                while (ensure.MoveNext())
                    yield return ensure.Current;

                Vessel source = fixture.Vessel;
                Vessel station = FlightGlobals.ActiveVessel;
                if (!RouteOrchestrator.EndpointStoreIsLiveParts(station) || station == source)
                    InGameAssert.Skip("PRECONDITION: no loaded active vessel to serve as the station");
                double storedBefore = ProbeSourceStored(source);
                var arrange = new ContentionArrangement(
                    "priority-keeps-a-load", source, CompetitorShape.SharedDepot, SecondCadence);
                try
                {
                    arrange.Arm();
                    int ledgerStart = RouteEventLog.Events != null ? RouteEventLog.Events.Count : 0;
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteAId, out Route important),
                        "The important route is not in the store");
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(arrange.RouteBId, out Route busy),
                        "The busy route is not in the store");
                    string token = "source-kept:" + source.persistentId.ToString(IC) + ":";

                    // ---- The busy route's first ship: its 4 fit above the kept 8. ----
                    SetStationRoom(station, StationRoom);
                    arrange.RunTick(SecondLaunchTickUT);
                    arrange.AssertLogged("LaunchCheck: route " + arrange.ShortB + " loopCycle=0 leaves launchUT=1200",
                        "the busy route's first launch line");
                    arrange.RunTick(SecondDockTickUT);
                    double storedAfterBusy = ProbeSourceStored(source);
                    InGameAssert.ApproxEqual(storedBefore - SecondCargo, storedAfterBusy, ResourceTolerance,
                        $"The busy ship must take its whole cargo (stored={storedAfterBusy.ToString("R", IC)})");

                    // ---- Its second launch: the depot holds enough for it, but not above the kept load. ----
                    arrange.RunTick(SecondRelaunchTickUT);
                    arrange.AssertLogged(
                        "LaunchCheck: route " + arrange.ShortB + " loopCycle=1 HELD kind=OriginLacksCargo reason=" + token,
                        "the busy route's held launch line");
                    arrange.AssertLogged("KeptCargo: route " + arrange.ShortB + " waits at depot pid=",
                        "the line with the amounts of the kept load");
                    InGameAssert.AreEqual(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo, busy.LastHoldKind,
                        "The busy route must be held for lack of cargo");
                    InGameAssert.IsTrue(RouteKeptCargo.TryReadToken(busy.LastHoldDetail, out RouteKeptCargo.KeptToken told)
                            && told.Route == important.Name && told.Cargo == LiquidFuelName,
                        "The hold must name the important route and the cargo, got " + busy.LastHoldDetail);
                    double shortBy = busy.LastHoldShortfall;
                    InGameAssert.ApproxEqual(ImportantCargo + SecondCargo - storedAfterBusy, shortBy, ResourceTolerance,
                        "The hold must be short by what is missing above the kept load");
                    bool heldShipHidden = RouteLaunchGate.ShowsNoShip(busy, SecondRelaunchTickUT);
                    InGameAssert.IsTrue(heldShipHidden, "No ship may be shown for the held launch");

                    // ---- The important ship finds its cargo, leaves and delivers it. ----
                    SetStationRoom(station, StationRoom);
                    arrange.RunTick(ImportantLaunchUT + 1.0);
                    arrange.AssertLogged("LaunchCheck: route " + arrange.ShortA + " loopCycle=0 leaves launchUT=1900",
                        "the important route's launch line");
                    arrange.RunTick(ImportantLaunchUT + DockUtA0 - SpanStartA + 1.0);
                    double delivered = SumRouteRowAmount(ledgerStart, arrange.RouteAId, RouteEventType.RouteCargoDelivered, -1);
                    double storedAfter = ProbeSourceStored(source);
                    InGameAssert.AreEqual(1, important.CompletedCycles, "The important route must complete its run");
                    InGameAssert.ApproxEqual(ImportantCargo, delivered, ResourceTolerance,
                        $"The important ship must deliver its whole cargo (delivered={delivered.ToString("R", IC)})");
                    InGameAssert.ApproxEqual(storedAfterBusy - ImportantCargo, storedAfter, ResourceTolerance,
                        $"The depot must have paid for it and for nothing else (stored={storedAfter.ToString("R", IC)})");
                    InGameAssert.AreEqual(1, busy.CompletedCycles, "The busy route must have flown once only");

                    ParsekLog.Info("TestRunner",
                        "EscrowContention: cell=priority-keeps-a-load busyHeld=1"
                        + " heldShipShown=" + (heldShipHidden ? "0" : "1")
                        + " routeA=" + arrange.ShortA + " routeB=" + arrange.ShortB
                        + " sourcePid=" + source.persistentId.ToString(IC)
                        + " stored=" + Amt(storedBefore)
                        + " afterBusy=" + Amt(storedAfterBusy)
                        + " kept=" + Amt(ImportantCargo)
                        + " busyNeeds=" + Amt(SecondCargo)
                        + " shortBy=" + Amt(shortBy)
                        + " deliveredByA=" + Amt(delivered)
                        + " storedAfter=" + Amt(storedAfter));
                }
                finally
                {
                    arrange.Teardown();
                }
            }
            finally
            {
                UnloadedFuelVesselFixture.Cleanup(fixture);
            }
            yield break;
        }

        /// <summary>
        /// Runs the production <c>onGameSceneSwitchRequested</c> escrow handler on the
        /// live scenario with a FLIGHT -&gt; FLIGHT action, without raising the stock
        /// event itself (that would run every other subscriber's scene-exit work). The
        /// handler is private by the KSP EventData contract, so it is reached by name.
        /// </summary>
        private static void InvokeProductionSceneSwitchEscrowClear()
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            if (scenario == null)
                InGameAssert.Skip("PRECONDITION: no live ParsekScenario instance to run the scene-switch handler on");
            System.Reflection.MethodInfo handler = typeof(ParsekScenario).GetMethod(
                "OnGameSceneSwitchClearEscrow",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            InGameAssert.IsNotNull(handler,
                "ParsekScenario.OnGameSceneSwitchClearEscrow (the scene-switch escrow handler) was not found");
            handler.Invoke(scenario, new object[]
            {
                new GameEvents.FromToAction<GameScenes, GameScenes>(GameScenes.FLIGHT, GameScenes.FLIGHT)
            });
        }

        // ==================================================================
        // Shared arrangement (store, trees, seams, log capture, teardown)
        // ==================================================================

        /// <summary>
        /// Owns everything the cells share: the two stored routes, their backing
        /// committed trees, the route-scoped loop-unit resolver seam, the log capture
        /// and the log test overrides - plus the exact-restore teardown. Constructed
        /// AFTER the source vessel is provisioned (the last yielding step), so the
        /// whole arrange / tick / assert / teardown sequence runs yield-free on the
        /// main thread and the background 1 Hz scenario tick can never interleave with
        /// an armed seam or a wiped store (the same re-entry discipline
        /// <c>LogisticsMultiOriginRuntimeTests</c> documents).
        /// </summary>
        private sealed class ContentionArrangement
        {
            internal readonly string Label;
            internal readonly string RouteAId;
            internal readonly string RouteBId;
            internal readonly string ShortA;
            internal readonly string ShortB;
            /// <summary>The shared source's live pid - the key the reserve, the
            /// release and the gate's net all agree on.</summary>
            internal readonly uint SourcePid;
            internal readonly CompetitorShape Shape;
            internal bool RouteARemoved;

            private readonly Vessel source;
            private readonly double spanStartB;
            private readonly double cadenceB;
            private readonly string treeAId;
            private readonly string treeBId;
            private readonly List<string> captured = new List<string>();
            private readonly List<Recording> committedAdded = new List<Recording>();
            private List<Route> preExistingRoutes;
            private List<KeyValuePair<ProtoPartResourceSnapshot, double>> sourceSnapshot;
            private List<KeyValuePair<PartResource, double>> deliverySnapshot;
            private Func<Route, double, GhostPlaybackLogic.LoopUnit?> previousResolver;
            private Action<string> previousObserver;
            private bool? previousVerboseOverride;
            private bool treesAdded, storeWiped, resolverArmed, logArmed;

            internal ContentionArrangement(string label, Vessel source,
                CompetitorShape shape = CompetitorShape.PickupSource, double competitorCadence = CadenceB)
            {
                Label = label;
                this.source = source;
                spanStartB = shape == CompetitorShape.SharedStation || shape == CompetitorShape.SharedDepot
                    ? SecondLaunchUT0 : SpanStartB;
                cadenceB = competitorCadence;
                Shape = shape;
                SourcePid = source != null ? source.persistentId : 0u;
                // The prefixes are EXACTLY 8 characters, which is RouteIds.Short's
                // truncation width - so ShortA / ShortB are the stable literals
                // "escrowA-" / "escrowB-" rather than per-run noise, and every asserted
                // line (and every H60 token) tells the holder from the competitor with
                // no ambiguity. A shorter shared prefix would truncate both to the same
                // 8 chars and the reserving-route segment of the M6 hold token could
                // not be pinned to A.
                RouteAId = (shape == CompetitorShape.SharedStation ? "launchA-" : shape == CompetitorShape.SharedDepot ? "depotsA-" : "escrowA-") + Guid.NewGuid().ToString("N").Substring(0, 8);
                // The docked-origin competitor and the two routes of cells 6 and 7 get their own
                // 8-character prefixes so a pinned token can never confuse them with the
                // holder and the pickup-source competitor.
                RouteBId = (shape == CompetitorShape.SharedStation ? "launchB-" : shape == CompetitorShape.SharedDepot ? "depotsB-"
                        : shape == CompetitorShape.DockedOrigin ? "escrowO-" : "escrowB-")
                    + Guid.NewGuid().ToString("N").Substring(0, 8);
                ShortA = RouteIds.Short(RouteAId);
                ShortB = RouteIds.Short(RouteBId);
                treeAId = "esc-treeA-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                treeBId = "esc-treeB-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            }

            /// <summary>The vessel route A's delivery stop (and a docked-origin
            /// competitor's delivery stop) targets; in cell 6 the shared station.</summary>
            internal Vessel DeliveryTarget { get; private set; }

            internal void Arm()
            {
                Vessel deliveryTarget = FlightGlobals.ActiveVessel ?? source;
                DeliveryTarget = deliveryTarget;

                sourceSnapshot = SnapshotProtoLiquidFuel(source);
                // The eligibility gate runs DestinationHasCapacity at A's dispatch,
                // and cells 4-5 reach A's delivery dock, so the target must be able
                // to hold the manifest. Snapshot first so the teardown restores
                // whatever the headroom drain and the delivery moved.
                deliverySnapshot = SnapshotLoadedLiquidFuel(deliveryTarget);
                // Cells 6 and 7 set the station's room themselves, to the exact amount.
                if (Shape != CompetitorShape.SharedStation && Shape != CompetitorShape.SharedDepot
                    && !DestinationHeadroomFixture.TryEnsureDestinationHeadroom(
                        deliveryTarget, LiquidFuelName, ReservedTotalA, out _, out string headroomSkip))
                    InGameAssert.Skip(headroomSkip);

                RecordingTree treeA = BuildBackingTree(treeAId, SpanStartA, SpanEndA);
                RecordingTree treeB = BuildBackingTree(treeBId, spanStartB, spanStartB + cadenceB);
                RecordingStore.AddCommittedTreeForTesting(treeA);
                RecordingStore.AddCommittedTreeForTesting(treeB);
                treesAdded = true;
                foreach (RecordingTree tree in new[] { treeA, treeB })
                {
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        if (rec == null) continue;
                        RecordingStore.AddCommittedInternal(rec);
                        committedAdded.Add(rec);
                    }
                }

                preExistingRoutes = SnapshotRoutes();
                RouteStore.ResetForTesting();
                storeWiped = true;
                if (Shape == CompetitorShape.SharedStation)
                {
                    AddSpaceCenterRoute(RouteAId, treeAId, deliveryTarget, FirstCargo, 0,
                        SpanStartA, DockUtA0, CadenceA);
                    AddSpaceCenterRoute(RouteBId, treeBId, deliveryTarget, SecondCargo, 1,
                        SecondLaunchUT0, SecondDockUT0, cadenceB);
                }
                else if (Shape == CompetitorShape.SharedDepot)
                {
                    AddDepotRoute(RouteAId, treeAId, source, deliveryTarget, "Parsek Important In-Game", ImportantCargo, +1,
                        ImportantLaunchUT, DockUtA0, CadenceA);
                    AddDepotRoute(RouteBId, treeBId, source, deliveryTarget, "Parsek Busy In-Game", SecondCargo, 0,
                        SecondLaunchUT0, SecondDockUT0, cadenceB);
                }
                else
                    RouteStore.AddRoute(BuildMultiStopHolderRoute(RouteAId, treeAId, source, deliveryTarget));
                if (Shape == CompetitorShape.PickupSource)
                    RouteStore.AddRoute(BuildSingleStopCompetitorRoute(RouteBId, treeBId, source, cadenceB));
                else if (Shape == CompetitorShape.DockedOrigin)
                    RouteStore.AddRoute(BuildDockedOriginCompetitorRoute(
                        RouteBId, treeBId, source, deliveryTarget, cadenceB));
                InGameAssert.IsTrue(RouteStore.TryGetRoute(RouteAId, out _),
                    "Route A was not stored");
                if (Shape != CompetitorShape.None)
                    InGameAssert.IsTrue(RouteStore.TryGetRoute(RouteBId, out _),
                        "The competitor route B was not stored");

                GhostPlaybackLogic.LoopUnit unitA = new GhostPlaybackLogic.LoopUnit(
                    ownerIndex: 0, memberIndices: new[] { 0 },
                    spanStartUT: SpanStartA, spanEndUT: SpanEndA,
                    cadenceSeconds: CadenceA,
                    phaseAnchorUT: Shape == CompetitorShape.SharedDepot ? ImportantLaunchUT : SpanStartA);
                GhostPlaybackLogic.LoopUnit unitB = new GhostPlaybackLogic.LoopUnit(
                    ownerIndex: 1, memberIndices: new[] { 1 },
                    spanStartUT: spanStartB, spanEndUT: spanStartB + cadenceB,
                    cadenceSeconds: cadenceB, phaseAnchorUT: spanStartB);

                previousResolver = RouteOrchestrator.LoopUnitResolverForTesting;
                RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) =>
                {
                    if (r != null && string.Equals(r.Id, RouteAId, StringComparison.Ordinal))
                        return unitA;
                    if (r != null && string.Equals(r.Id, RouteBId, StringComparison.Ordinal))
                        return unitB;
                    return previousResolver != null
                        ? previousResolver(r, ut)
                        : (GhostPlaybackLogic.LoopUnit?)null;
                };
                resolverArmed = true;

                previousObserver = ParsekLog.TestObserverForTesting;
                ParsekLog.TestObserverForTesting = line =>
                {
                    captured.Add(line);
                    previousObserver?.Invoke(line);
                };
                // The reserve line and both short-cause classification lines are
                // Verbose; force them on so a host with verbose logging off still
                // produces the phase tokens this cell (and the H60 lane) reads.
                previousVerboseOverride = ParsekLog.VerboseOverrideForTesting;
                ParsekLog.VerboseOverrideForTesting = true;
                logArmed = true;
            }

            /// <summary>
            /// One production tick, with the rate-limit state cleared first. Both
            /// <c>short-cause</c> readings share the key
            /// <c>pickup-source-short-cause-&lt;routeBId&gt;</c> and the ticks run
            /// inside a single frame, so without the reset the second reading is
            /// suppressed and the escrow -&gt; physical cause flip is invisible.
            /// </summary>
            internal void RunTick(double ut)
            {
                ParsekLog.ResetRateLimitsForTesting();
                ParsekLog.Verbose("TestRunner",
                    $"EscrowContention: cell={Label} tick ut={ut.ToString("R", IC)} "
                    + $"routeA={ShortA} routeB={ShortB}");
                RouteOrchestrator.TickWithFrozenCatchUpClockForTesting(ut);
            }

            internal void ClearLog()
            {
                captured.Clear();
            }

            internal void AssertNotLogged(string needle, string what)
            {
                for (int i = 0; i < captured.Count; i++)
                {
                    if (captured[i] != null
                        && captured[i].IndexOf(needle, StringComparison.Ordinal) >= 0)
                        InGameAssert.Fail(
                            $"Expected no {what}, but a captured log line contained '{needle}': "
                            + captured[i]);
                }
            }

            internal void AssertLogged(string needle, string what)
            {
                for (int i = 0; i < captured.Count; i++)
                {
                    if (captured[i] != null
                        && captured[i].IndexOf(needle, StringComparison.Ordinal) >= 0)
                        return;
                }
                InGameAssert.Fail(
                    $"Expected {what} - no captured log line contained '{needle}' "
                    + $"(captured={captured.Count.ToString(IC)} lines)");
            }

            internal void Teardown()
            {
                if (logArmed)
                {
                    ParsekLog.VerboseOverrideForTesting = previousVerboseOverride;
                    ParsekLog.TestObserverForTesting = previousObserver;
                    ParsekLog.ResetRateLimitsForTesting();
                }
                if (resolverArmed)
                    RouteOrchestrator.LoopUnitResolverForTesting = previousResolver;
                if (storeWiped)
                {
                    RouteStore.ResetForTesting();
                    if (preExistingRoutes != null)
                        for (int i = 0; i < preExistingRoutes.Count; i++)
                            if (preExistingRoutes[i] != null)
                                RouteStore.AddRoute(preExistingRoutes[i]);
                }
                for (int i = 0; i < committedAdded.Count; i++)
                    RecordingStore.RemoveCommittedInternal(committedAdded[i]);
                if (treesAdded)
                {
                    RemoveCommittedTree(treeAId);
                    RemoveCommittedTree(treeBId);
                    MissionStore.PruneOrphans(RecordingStore.CommittedTrees);
                }
                try
                {
                    RestoreProtoLiquidFuel(sourceSnapshot);
                    RestoreLoadedLiquidFuel(deliverySnapshot);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("TestRunner",
                        $"EscrowContention cell={Label} cleanup: failed to restore resource state "
                        + $"({ex.GetType().Name}: {ex.Message})");
                }
            }
        }

        // ==================================================================
        // Fixture provisioning + probes
        // ==================================================================

        private static IEnumerator EnsureSharedSource(UnloadedFuelVesselFixture.EnsureResult fixture)
        {
            IEnumerator ensure = UnloadedFuelVesselFixture.EnsureUnloadedLiquidFuelVessel(
                SourceTargetStored, FixtureMinFreeCapacity, fixture,
                excludeReusePids: null, capStoredLf: SourceTargetStored);
            while (ensure.MoveNext())
                yield return ensure.Current;

            if (fixture.Vessel == null)
                InGameAssert.Skip(
                    "PRECONDITION: could not provide the shared source vessel (>= "
                    + $"{SourceTargetStored.ToString("R", IC)} LF). Provide a fueled PRELAUNCH pad rocket");

            double stored = ProbeSourceStored(fixture.Vessel);
            if (stored < SourceBandMin || stored >= SourceBandMaxExclusive)
                InGameAssert.Skip(
                    $"Shared source '{fixture.Vessel.vesselName}' holds {stored.ToString("R", IC)} LF, "
                    + $"outside the [{SourceBandMin.ToString("R", IC)}, "
                    + $"{SourceBandMaxExclusive.ToString("R", IC)}) band the contention phases need "
                    + "(below it route A cannot dispatch or the block reads PHYSICAL rather than ESCROW; "
                    + "at or above it the source covers both routes and nothing contends). The spawn path "
                    + "caps the amount exactly; a REUSED pre-existing vessel does not take the cap");
        }

        private static double ProbeSourceStored(Vessel v)
        {
            return new LiveOriginCargoProbe(v, false).ProbeResourceStored(LiquidFuelName);
        }

        /// <summary>
        /// What route B may NOT rely on: the sum every OTHER route holds on the shared
        /// source's (pid, LiquidFuel). This is the exact quantity
        /// <see cref="LiveRouteRuntimeEnvironment"/>'s netted reader subtracts, read
        /// through the same production accessor.
        /// </summary>
        private static double ReservedAgainstB(ContentionArrangement arrange)
        {
            return RouteStore.OtherRoutesReservedFor(
                arrange.RouteBId, arrange.SourcePid, LiquidFuelName);
        }

        /// <summary>
        /// A measured amount for a summary line: at most three decimals, so a
        /// multi-tank read like 5.9999999999999991 prints as the 6 it is.
        /// </summary>
        private static string Amt(double v)
        {
            return v.ToString("0.###", IC);
        }

        /// <summary>LiquidFuel on the delivery target, read on the branch the
        /// production delivery writes (live parts when loaded and unpacked).</summary>
        private static double ProbeDeliveryTargetStored(Vessel v)
        {
            return new LiveOriginCargoProbe(v, RouteOrchestrator.EndpointStoreIsLiveParts(v))
                .ProbeResourceStored(LiquidFuelName);
        }

        /// <summary>The station's LiquidFuel room, read as the launch check and the delivery
        /// read it.</summary>
        private static double ProbeStationRoom(Vessel station)
        {
            return new LiveDeliveryCapacityProbe(station, RouteOrchestrator.EndpointStoreIsLiveParts(station))
                .ProbeResourceFreeCapacity(LiquidFuelName);
        }

        /// <summary>
        /// Leaves the loaded station with exactly <paramref name="room"/> LiquidFuel room in
        /// the tanks a delivery fills: every one filled up, then the room taken out in part
        /// order. The arrangement's snapshot (taken before) restores them.
        /// </summary>
        private static void SetStationRoom(Vessel station, double room)
        {
            double left = room;
            int tanks = 0;
            for (int i = 0; i < station.parts.Count; i++)
            {
                Part p = station.parts[i];
                PartResource pr = p != null && p.Resources != null ? p.Resources.Get(LiquidFuelName) : null;
                if (pr == null) continue;
                bool moves = RouteOrchestrator.StockMovesResource(pr.info);
                if (!RouteOrchestrator.ShouldDeliverToResource(pr.flowState, moves)) continue;
                double take = Math.Min(left, pr.maxAmount);
                pr.amount = pr.maxAmount - take;
                left -= take;
                tanks++;
            }
            double measured = ProbeStationRoom(station);
            InGameAssert.ApproxEqual(room, measured, ResourceTolerance,
                $"The station '{station.vesselName}' must have exactly {room.ToString("R", IC)} LF room " +
                $"(measured={measured.ToString("R", IC)} tanks={tanks.ToString(IC)})");
            ParsekLog.Verbose("TestRunner",
                $"EscrowContention: station '{station.vesselName}' set to {room.ToString("R", IC)} LF room " +
                $"({tanks.ToString(IC)} tanks)");
        }

        /// <summary>
        /// Sums the LiquidFuel actual of every <paramref name="type"/> row of
        /// <paramref name="routeId"/> appended since <paramref name="fromIndex"/>;
        /// <paramref name="stopIndex"/> &gt;= 0 limits it to that stop's rows.
        /// </summary>
        private static double SumRouteRowAmount(int fromIndex, string routeId, RouteEventType type, int stopIndex)
        {
            double sum = 0.0;
            var events = RouteEventLog.Events;
            if (events == null) return sum;
            for (int i = fromIndex; i < events.Count; i++)
            {
                RouteEvent e = events[i];
                if (e == null || e.Type != type) continue;
                if (!string.Equals(e.RouteId, routeId, StringComparison.Ordinal)) continue;
                if (stopIndex >= 0 && e.RouteStopIndex != stopIndex) continue;
                if (e.RouteResourceManifest != null
                    && e.RouteResourceManifest.TryGetValue(LiquidFuelName, out double v) && v > 0.0)
                    sum += v;
            }
            return sum;
        }

        private static int CountRouteRows(int fromIndex, string routeId, RouteEventType type)
        {
            int count = 0;
            var events = RouteEventLog.Events;
            if (events == null) return count;
            for (int i = fromIndex; i < events.Count; i++)
            {
                RouteEvent e = events[i];
                if (e == null || e.Type != type) continue;
                if (string.Equals(e.RouteId, routeId, StringComparison.Ordinal)) count++;
            }
            return count;
        }

        /// <summary>
        /// Leaves the unloaded source holding exactly <paramref name="total"/>
        /// deliverable LiquidFuel: the first deliverable tank that already holds at
        /// least that much keeps exactly it, every other LiquidFuel tank is emptied.
        /// One tank keeps the later pickup's actual an exact difference. The
        /// arrangement's proto snapshot (taken before any tick) restores it.
        /// </summary>
        private static void DrainSourceLiquidFuelTo(Vessel vessel, double total)
        {
            ProtoVessel pv = vessel != null ? vessel.protoVessel : null;
            if (pv == null || pv.protoPartSnapshots == null)
                InGameAssert.Skip("PRECONDITION: the shared source has no proto snapshot to drain");
            bool moves = RouteOrchestrator.StockMovesResource(LiquidFuelName);
            ProtoPartResourceSnapshot keeper = null;
            int emptied = 0;
            for (int i = 0; i < pv.protoPartSnapshots.Count; i++)
            {
                ProtoPartSnapshot pps = pv.protoPartSnapshots[i];
                if (pps == null || pps.resources == null) continue;
                for (int j = 0; j < pps.resources.Count; j++)
                {
                    ProtoPartResourceSnapshot prs = pps.resources[j];
                    if (prs == null) continue;
                    if (!string.Equals(prs.resourceName, LiquidFuelName, StringComparison.Ordinal)) continue;
                    if (keeper == null && prs.amount >= total
                        && RouteOrchestrator.ShouldDeliverToResource(prs.flowState, moves))
                    {
                        keeper = prs;
                        prs.amount = total;
                        continue;
                    }
                    prs.amount = 0.0;
                    emptied++;
                }
            }
            if (keeper == null)
                InGameAssert.Skip(
                    $"PRECONDITION: no deliverable LiquidFuel tank on the shared source held {total.ToString("R", IC)} " +
                    "LF to drain down to");
            ParsekLog.Verbose("TestRunner",
                $"EscrowContention: drained '{vessel.vesselName}' LiquidFuel to {total.ToString("R", IC)} " +
                $"(one tank kept, {emptied.ToString(IC)} emptied)");
        }

        private static void CountNewPickupRows(int fromIndex, string routeId,
            out int dispatchedCount, out int pickedUpCount)
        {
            dispatchedCount = 0;
            pickedUpCount = 0;
            var actions = RouteEventLog.Events;
            if (actions == null) return;
            for (int i = fromIndex; i < actions.Count; i++)
            {
                RouteEvent a = actions[i];
                if (a == null) continue;
                if (!string.Equals(a.RouteId, routeId, StringComparison.Ordinal)) continue;
                if (a.Type == RouteEventType.RouteDispatched) dispatchedCount++;
                else if (a.Type == RouteEventType.RouteCargoPickedUp) pickedUpCount++;
            }
        }

        // ==================================================================
        // Route + tree builders (shapes ported from LogisticsMultiOriginRuntimeTests)
        // ==================================================================

        private static RouteEndpoint EndpointForVessel(Vessel v)
        {
            return new RouteEndpoint
            {
                VesselPersistentId = v != null ? v.persistentId : 0u,
                BodyName = v != null && v.mainBody != null ? v.mainBody.bodyName : "Kerbin",
                IsSurface = false,
            };
        }

        /// <summary>
        /// Route A: the HOLDER. Two pickup windows on the SAME shared source (so the
        /// gate groups them into ONE source and <c>ReserveCycleEscrow</c> reserves
        /// their SUM once, which is what makes the residual observable) plus a
        /// delivery stop carrying the LAST dock. Priority 0 so
        /// <c>CompareRoutesForTick</c> always processes it before the competitor.
        /// </summary>
        private static Route BuildMultiStopHolderRoute(
            string routeId, string treeId, Vessel source, Vessel deliveryTarget)
        {
            return new Route
            {
                Id = routeId,
                Name = "Parsek Escrow Holder In-Game",
                Status = RouteStatus.Active,
                IsKscOrigin = false,
                IsHarvestOrigin = false,
                DispatchPriority = 0,
                BackingMissionTreeId = treeId,
                ExcludedIntervalKeys = new HashSet<string>(),
                RecordedDockUT = DockUtADelivery,
                DockMemberRecordingId = "dockedLast",
                LoopAnchorUT = SpanStartA,
                LastObservedLoopCycleIndex = -1,
                TransitDuration = CadenceA,
                DispatchInterval = CadenceA,
                NextDispatchUT = Tick1UT + CadenceA,
                CompletedCycles = 0,
                SkippedCycles = 0,
                CostManifest = new Dictionary<string, double>(StringComparer.Ordinal),
                InventoryCostManifest = new List<InventoryPayloadItem>(),
                Origin = EndpointForVessel(source),
                RecordingIds = new List<string> { "launch", "mid", "dockedLast" },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "launch", TreeId = treeId },
                    new RouteSourceRef { RecordingId = "mid", TreeId = treeId },
                    new RouteSourceRef { RecordingId = "dockedLast", TreeId = treeId },
                },
                Stops = new List<RouteStop>
                {
                    PickupStop(source, WindowAmountA0, 0, DockUtA0),
                    PickupStop(source, WindowAmountA1, 1, DockUtA1),
                    new RouteStop
                    {
                        Endpoint = EndpointForVessel(deliveryTarget),
                        ConnectionKind = RouteConnectionKind.DockingPort,
                        PickupManifest = new Dictionary<string, double>(StringComparer.Ordinal),
                        InventoryPickupManifest = new List<InventoryPayloadItem>(),
                        DeliveryManifest = new Dictionary<string, double>(StringComparer.Ordinal)
                        {
                            { LiquidFuelName, ReservedTotalA },
                        },
                        InventoryDeliveryManifest = new List<InventoryPayloadItem>(),
                        SegmentIndexBefore = 2,
                        RecordedDockUT = DockUtADelivery,
                        LastFiredCycleIndex = -1,
                    },
                },
            };
        }

        /// <summary>
        /// Route B: the COMPETITOR. A single-stop PICKUP-only route on the same shared
        /// source. Single-stop deliberately: B is the route whose CROSSING is the
        /// subject, and the single-stop path is the one an ordinary competing route
        /// takes.
        /// </summary>
        private static Route BuildSingleStopCompetitorRoute(
            string routeId, string treeId, Vessel source, double cadence)
        {
            return new Route
            {
                Id = routeId,
                Name = "Parsek Escrow Competitor In-Game",
                Status = RouteStatus.Active,
                IsKscOrigin = false,
                IsHarvestOrigin = false,
                DispatchPriority = 0,
                BackingMissionTreeId = treeId,
                ExcludedIntervalKeys = new HashSet<string>(),
                RecordedDockUT = DockUtB,
                DockMemberRecordingId = "dockedLast",
                LoopAnchorUT = SpanStartB,
                LastObservedLoopCycleIndex = -1,
                TransitDuration = cadence,
                DispatchInterval = cadence,
                NextDispatchUT = Tick1UT + cadence,
                CompletedCycles = 0,
                SkippedCycles = 0,
                CostManifest = new Dictionary<string, double>(StringComparer.Ordinal),
                InventoryCostManifest = new List<InventoryPayloadItem>(),
                Origin = EndpointForVessel(source),
                RecordingIds = new List<string> { "launch", "mid", "dockedLast" },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "launch", TreeId = treeId },
                    new RouteSourceRef { RecordingId = "mid", TreeId = treeId },
                    new RouteSourceRef { RecordingId = "dockedLast", TreeId = treeId },
                },
                Stops = new List<RouteStop> { PickupStop(source, NeedB, 0, DockUtB) },
            };
        }

        /// <summary>
        /// Cell 4's competitor: a single-stop DELIVERY route whose DOCKED ORIGIN is the
        /// shared source and whose <see cref="Route.CostManifest"/> needs
        /// <see cref="NeedB"/> LiquidFuel - the shape the origin gate
        /// (<c>OriginProvenanceHasCargo</c>) serves rather than the pickup-source gate.
        /// Same loop clock as the pickup-source competitor.
        /// </summary>
        private static Route BuildDockedOriginCompetitorRoute(
            string routeId, string treeId, Vessel source, Vessel deliveryTarget, double cadence)
        {
            Route r = BuildSingleStopCompetitorRoute(routeId, treeId, source, cadence);
            r.Name = "Parsek Escrow Docked Origin In-Game";
            r.CostManifest = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                { LiquidFuelName, NeedB },
            };
            r.Stops = new List<RouteStop> { DeliveryStop(deliveryTarget, NeedB, DockUtB) };
            return r;
        }

        /// <summary>
        /// Stores one of cell 6's routes: single-stop, from the Space Center (nothing to
        /// pay, so only the station's room can hold it), delivering <paramref name="cargo"/>
        /// to the station. Its loop starts through the production restart, which is what
        /// makes the very first launch one that is checked.
        /// </summary>
        private static void AddSpaceCenterRoute(string routeId, string treeId, Vessel station, double cargo,
            int priority, double launchUT, double dockUT, double cadence)
        {
            Route r = BuildSingleStopCompetitorRoute(routeId, treeId, station, cadence);
            r.Name = "Parsek Launch Check In-Game " + priority.ToString(IC);
            r.DispatchPriority = priority;
            r.IsKscOrigin = true;
            r.Origin = default(RouteEndpoint);
            r.RecordedDockUT = dockUT;
            r.Stops = new List<RouteStop> { DeliveryStop(station, cargo, dockUT) };
            RouteStore.AddRoute(r);
            RouteOrchestrator.RestartLoopObservation(r, launchUT);
        }

        /// <summary>Stores one of cell 7's routes: single-stop, docked at the depot at its start.
        /// <paramref name="shownPriority"/> as the window shows it, + = more important.</summary>
        private static void AddDepotRoute(string routeId, string treeId, Vessel depot, Vessel station, string name,
            double cargo, int shownPriority, double launchUT, double dockUT, double cadence)
        {
            Route r = BuildDockedOriginCompetitorRoute(routeId, treeId, depot, station, cadence);
            r.Name = name;
            r.DispatchPriority = RoutePriority.Step(0, shownPriority);
            r.CostManifest[LiquidFuelName] = cargo;
            r.RecordedDockUT = dockUT;
            r.Stops = new List<RouteStop> { DeliveryStop(station, cargo, dockUT) };
            RouteStore.AddRoute(r);
            RouteOrchestrator.RestartLoopObservation(r, launchUT);
        }

        private static RouteStop DeliveryStop(Vessel target, double amount, double dockUT)
        {
            return new RouteStop
            {
                Endpoint = EndpointForVessel(target),
                ConnectionKind = RouteConnectionKind.DockingPort,
                PickupManifest = new Dictionary<string, double>(StringComparer.Ordinal),
                InventoryPickupManifest = new List<InventoryPayloadItem>(),
                DeliveryManifest = new Dictionary<string, double>(StringComparer.Ordinal)
                {
                    { LiquidFuelName, amount },
                },
                InventoryDeliveryManifest = new List<InventoryPayloadItem>(),
                SegmentIndexBefore = 0,
                RecordedDockUT = dockUT,
                LastFiredCycleIndex = -1,
            };
        }

        private static RouteStop PickupStop(Vessel source, double amount, int segmentIndex, double dockUT)
        {
            return new RouteStop
            {
                Endpoint = EndpointForVessel(source),
                ConnectionKind = RouteConnectionKind.DockingPort,
                PickupManifest = new Dictionary<string, double>(StringComparer.Ordinal)
                {
                    { LiquidFuelName, amount },
                },
                InventoryPickupManifest = new List<InventoryPayloadItem>(),
                DeliveryManifest = new Dictionary<string, double>(StringComparer.Ordinal),
                InventoryDeliveryManifest = new List<InventoryPayloadItem>(),
                SegmentIndexBefore = segmentIndex,
                RecordedDockUT = dockUT,
                LastFiredCycleIndex = -1,
            };
        }

        // The member recordings only need to be COMMITTED (the ERS membership gate
        // resolves the route's SourceRefs through them); the fire path takes its loop
        // unit from the resolver seam, so the exact composition is not load-bearing.
        private static RecordingTree BuildBackingTree(string treeId, double spanStart, double spanEnd)
        {
            double mid = spanStart + (spanEnd - spanStart) * 0.5;
            var tree = new RecordingTree { Id = treeId, RootRecordingId = "launch" };
            tree.Recordings["launch"] = Leg("launch", "C0", 0, spanStart, mid);
            tree.Recordings["mid"] = Leg("mid", "C0", 1, mid, spanEnd);
            tree.Recordings["dockedLast"] = Leg("dockedLast", "C0", 2, spanEnd, spanEnd + 500.0);
            tree.BranchPoints.Add(BP("dock-bp", BranchPointType.Dock,
                new[] { "mid" }, new[] { "dockedLast" }, spanEnd));
            return tree;
        }

        private static Recording Leg(string id, string chainId, int chainIndex, double start, double end)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "EscrowContentionTransport",
                ChainId = chainId,
                ChainIndex = chainIndex,
                ChainBranch = 0,
                IsDebris = false,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
            };
        }

        private static BranchPoint BP(string id, BranchPointType type,
            string[] parents, string[] children, double ut)
        {
            return new BranchPoint
            {
                Id = id,
                Type = type,
                UT = ut,
                SplitCause = type == BranchPointType.Undock ? "UNDOCK" : null,
                MergeCause = type == BranchPointType.Dock ? "DOCK" : null,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string>(children),
            };
        }

        // ==================================================================
        // Snapshot / restore (same shapes as LogisticsMultiOriginRuntimeTests)
        // ==================================================================

        private static List<Route> SnapshotRoutes()
        {
            var snapshot = new List<Route>();
            IReadOnlyList<Route> committed = RouteStore.CommittedRoutes;
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null)
                    snapshot.Add(committed[i]);
            return snapshot;
        }

        private static void RemoveCommittedTree(string treeId)
        {
            var trees = RecordingStore.CommittedTrees;
            if (trees == null)
                return;
            var survivors = new List<RecordingTree>(trees.Count);
            for (int i = 0; i < trees.Count; i++)
            {
                RecordingTree t = trees[i];
                if (t != null && string.Equals(t.Id, treeId, StringComparison.Ordinal))
                    continue;
                survivors.Add(t);
            }
            RecordingStore.ClearCommittedTreesInternal();
            for (int i = 0; i < survivors.Count; i++)
                RecordingStore.AddCommittedTreeForTesting(survivors[i]);
        }

        private static List<KeyValuePair<PartResource, double>> SnapshotLoadedLiquidFuel(Vessel vessel)
        {
            var snapshot = new List<KeyValuePair<PartResource, double>>();
            if (vessel == null || !vessel.loaded || vessel.parts == null) return snapshot;
            for (int i = 0; i < vessel.parts.Count; i++)
            {
                Part p = vessel.parts[i];
                if (p == null || p.Resources == null) continue;
                PartResource pr = p.Resources.Get(LiquidFuelName);
                if (pr == null) continue;
                snapshot.Add(new KeyValuePair<PartResource, double>(pr, pr.amount));
            }
            return snapshot;
        }

        private static void RestoreLoadedLiquidFuel(List<KeyValuePair<PartResource, double>> snapshot)
        {
            if (snapshot == null) return;
            for (int i = 0; i < snapshot.Count; i++)
                if (snapshot[i].Key != null)
                    snapshot[i].Key.amount = snapshot[i].Value;
        }

        private static List<KeyValuePair<ProtoPartResourceSnapshot, double>> SnapshotProtoLiquidFuel(Vessel vessel)
        {
            var snapshot = new List<KeyValuePair<ProtoPartResourceSnapshot, double>>();
            ProtoVessel pv = vessel != null ? vessel.protoVessel : null;
            if (pv == null || pv.protoPartSnapshots == null) return snapshot;
            for (int i = 0; i < pv.protoPartSnapshots.Count; i++)
            {
                ProtoPartSnapshot pps = pv.protoPartSnapshots[i];
                if (pps == null || pps.resources == null) continue;
                for (int j = 0; j < pps.resources.Count; j++)
                {
                    ProtoPartResourceSnapshot prs = pps.resources[j];
                    if (prs == null) continue;
                    if (!string.Equals(prs.resourceName, LiquidFuelName, StringComparison.Ordinal)) continue;
                    snapshot.Add(new KeyValuePair<ProtoPartResourceSnapshot, double>(prs, prs.amount));
                }
            }
            return snapshot;
        }

        private static void RestoreProtoLiquidFuel(List<KeyValuePair<ProtoPartResourceSnapshot, double>> snapshot)
        {
            if (snapshot == null) return;
            for (int i = 0; i < snapshot.Count; i++)
                if (snapshot[i].Key != null)
                    snapshot[i].Key.amount = snapshot[i].Value;
        }
    }
}
