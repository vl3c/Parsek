using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// W1 landings PR M: a looped landing whose arrival hold does not fit its cadence flies every
    /// second window (the landing room reserve raises the unit's cadence to a multiple of the
    /// synodic period). A supply route riding such a unit counts its loop cursors on the unit's
    /// clock; a route saved before the reserve counted them on the unreserved clock. These cells
    /// pin that the route delivers on the flown windows only, never stalls and never owes a
    /// window twice, across a cold load (the codec), an in-session load (the loop position
    /// restore), a warp jump, a cadence multiplier and every cursor reset.
    ///
    /// <para>The clocks: unreserved cadence 300 s, reserved 600 s, both anchored at 1000, span
    /// [1000, 1300], dock at 1150. Unreserved window w relaunches at 1000 + 300 w; reserved
    /// cycle c at 1000 + 600 c, which is unreserved window 2c.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteReservedCadenceTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public RouteReservedCadenceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.ResetWindowBasisTransitionCountsForTesting();
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.ResetWindowBasisTransitionCountsForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ==================================================================
        // Helpers
        // ==================================================================

        private const double Unreserved = 300.0;
        private const double Reserved = 600.0;
        private const double Anchor = 1000.0;

        private static GhostPlaybackLogic.LoopUnit ReservedFlatUnit()
        {
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: Reserved, phaseAnchorUT: Anchor,
                overlapCadenceSeconds: Reserved, memberWindows: null,
                relaunchSchedule: null, reaimPlan: null, reaimSchedule: null,
                unreservedCadenceSeconds: Unreserved, unreservedPhaseAnchorUT: Anchor);
        }

        private static GhostPlaybackLogic.LoopUnit UnreservedFlatUnit()
        {
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: Unreserved, phaseAnchorUT: Anchor);
        }

        // A re-aim (windowed) unit flying every second synodic window: synodic 3000, cadence 6000.
        private static GhostPlaybackLogic.LoopUnit ReservedReaimUnit()
        {
            var plan = new ReaimMissionPlan { Supported = true, TargetBody = "Moho" };
            var sched = new ReaimWindowPlanner.ReaimWindowSchedule
            {
                Valid = true,
                FirstDepartureUT = Anchor + 50.0,
                SynodicPeriodSeconds = 3000.0,
                PhaseAnchorUT = Anchor,
                CadenceSeconds = 6000.0,
            };
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 6000.0, phaseAnchorUT: Anchor,
                overlapCadenceSeconds: 6000.0, memberWindows: null,
                relaunchSchedule: null, reaimPlan: plan, reaimSchedule: sched,
                unreservedCadenceSeconds: 3000.0, unreservedPhaseAnchorUT: Anchor);
        }

        private static Route LoopRoute(long cursor, RouteStatus status = RouteStatus.Active)
        {
            return new Route
            {
                Id = "route-reserved",
                Name = "Reserved",
                Status = status,
                IsKscOrigin = true,
                BackingMissionTreeId = "tree-1",
                RecordedDockUT = 1150.0,
                DockMemberRecordingId = "rec-dock",
                LoopAnchorUT = 1000.0,
                LastObservedLoopCycleIndex = cursor,
                DispatchInterval = 300.0,
                TransitDuration = 300.0,
                CadenceMultiplier = 1,
                CostManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = 42u },
                        DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                        LastFiredCycleIndex = cursor,
                    },
                },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-dock", TreeId = "tree-1", RouteProofHash = "deadbeef" },
                },
            };
        }

        private static void Stamp(Route route, double cadence, double anchor)
        {
            route.BackingCadenceSeconds = cadence;
            route.BackingPhaseAnchorUT = anchor;
        }

        private static Route RoundTrip(Route route)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            return RouteCodec.DeserializeFrom(node);
        }

        private void Install(GhostPlaybackLogic.LoopUnit unit)
        {
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            RouteOrchestrator.DeliveryApplierForTesting = (route, currentUT, env) =>
            {
                string cycleId = "cycle-" + (route.CompletedCycles + route.SkippedCycles).ToString(IC);
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered,
                    UT = currentUT,
                    RouteId = route.Id,
                    RouteCycleId = cycleId,
                    RouteStopIndex = 0,
                    Sequence = 0,
                });
                route.CompletedCycles += 1;
                route.PendingDeliveryUT = null;
                route.PendingStopIndex = -1;
                route.TransitionTo(RouteStatus.Active, "delivered-loop-fake");
            };
        }

        private static List<double> DeliveryUTs() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered)
            .Select(e => e.UT).ToList();

        private static List<double> DeliveryRunUTs() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered)
            .Select(e => e.RunUT).ToList();

        private int ClockLines() => logLines.Count(l =>
            l.Contains("[Route]") && l.Contains("Route cursor clock:") && l.Contains("[INFO]"));

        private sealed class EligibleEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = string.Empty; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = string.Empty; return true; }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) { shortfall = 0.0; lackingResource = string.Empty; return true; }
            public bool DestinationHasCapacity(Route route, out string fullResource) { fullResource = string.Empty; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // ==================================================================
        // Existing saves (cursors on the unreserved clock, no stamp)
        // ==================================================================

        // catches: a route saved before the reserve reading its unreserved cursor 10 (window 10,
        // delivered at 4150) as reserved cycle 10 (UT 7150): it would stall five flown windows.
        // Converted, cycle 5 (the same instant) is consumed and cycle 6 delivers at its dock.
        [Fact]
        public void ExistingSave_EvenCursor_ConvertsAndDeliversTheNextFlownWindow()
        {
            Route route = LoopRoute(cursor: 10);
            RouteStore.AddRoute(route);
            Install(ReservedFlatUnit());
            var env = new EligibleEnv();

            RouteOrchestrator.Tick(4500.0, env); // cycle 5's dock (4150) already consumed
            Assert.Empty(DeliveryUTs());
            Assert.Equal(5L, route.LastObservedLoopCycleIndex);
            Assert.Equal(5L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(Reserved, route.BackingCadenceSeconds);
            Assert.Equal(Anchor, route.BackingPhaseAnchorUT);
            Assert.Equal(1, ClockLines());

            RouteOrchestrator.Tick(4800.0, env); // cycle 6 dock at 4750
            Assert.Equal(new[] { 4800.0 }, DeliveryUTs());
            Assert.Equal(6L, route.LastObservedLoopCycleIndex);
            Assert.Equal(1, ClockLines()); // converted once
        }

        // catches: an odd cursor (window 11 delivered at 4450, a window the reserve drops)
        // either stalling or owing reserved cycle 5 (UT 4150, before what was delivered) again.
        [Fact]
        public void ExistingSave_OddCursor_NoDoubleDelivery_NoStall()
        {
            Route route = LoopRoute(cursor: 11);
            RouteStore.AddRoute(route);
            Install(ReservedFlatUnit());
            var env = new EligibleEnv();

            RouteOrchestrator.Tick(4500.0, env);
            Assert.Empty(DeliveryUTs());
            Assert.Equal(5L, route.LastObservedLoopCycleIndex);

            RouteOrchestrator.Tick(4800.0, env);
            RouteOrchestrator.Tick(5000.0, env);
            Assert.Equal(new[] { 4800.0 }, DeliveryUTs());
        }

        // catches: a cold load of an old save made while a window the reserve drops was in
        // flight (window 12 delivered at 4750, saved at 4900 in window 13): the loaded route
        // must deliver once at reserved cycle 7 (dock 5350) and nothing in the dropped window.
        [Fact]
        public void ColdLoad_SavedDuringADroppedWindow_DeliversOnceAtTheNextFlownWindow()
        {
            Route saved = LoopRoute(cursor: 12);
            saved.CompletedCycles = 13; // windows 0..12 delivered
            Route route = RoundTrip(saved);
            Assert.False(route.HasBackingClock);
            RouteStore.AddRoute(route);
            Install(ReservedFlatUnit());
            var env = new EligibleEnv();

            foreach (double ut in new[] { 4900.0, 5100.0, 5300.0 })
                RouteOrchestrator.Tick(ut, env);
            Assert.Empty(DeliveryUTs());
            Assert.Equal(6L, route.LastObservedLoopCycleIndex);

            RouteOrchestrator.Tick(5400.0, env);
            RouteOrchestrator.Tick(5500.0, env);
            Assert.Equal(new[] { 5400.0 }, DeliveryUTs());
            Assert.Equal(14, route.CompletedCycles);
            Assert.Equal("cycle-13", RouteEventLog.Events.Single(
                e => e.Type == RouteEventType.RouteCargoDelivered).RouteCycleId);
        }

        // catches: a warp jump over several reserved cycles right after the load firing nothing
        // (cursor read on the wrong clock) or owing the wrong runs. Warp catch-up (owner ruling
        // 2026-12-16) delivers every run that was due: converted cursor 5, so docks 6, 7 and 8,
        // each row stamped with its own run instant, in order.
        [Fact]
        public void WarpJump_AfterConversion_DeliversEveryDueRun_InOrder()
        {
            Route route = LoopRoute(cursor: 10);
            RouteStore.AddRoute(route);
            Install(ReservedFlatUnit());

            RouteOrchestrator.Tick(6400.0, new EligibleEnv()); // cycle 9 relaunch, dock cycle 8
            Assert.Equal(new[] { 6400.0, 6400.0, 6400.0 }, DeliveryUTs());
            List<double> runs = DeliveryRunUTs();
            Assert.Equal(3, runs.Count);
            Assert.True(runs[0] < runs[1] && runs[1] < runs[2] && runs[2] <= 6400.0,
                "run instants " + string.Join(",", runs));
            Assert.Equal(8L, route.LastObservedLoopCycleIndex);
        }

        // ==================================================================
        // Stamped routes (cursors already on the reserved clock)
        // ==================================================================

        // catches: the stamp not surviving the codec (a reloaded route would convert reserved
        // cursor 6 a second time, to 3, and owe cycles 4..6 again); and the conversion line on a
        // route that needs none.
        [Fact]
        public void StampedRoute_SurvivesTheCodec_AndIsNotConvertedAgain()
        {
            Route saved = LoopRoute(cursor: 6);
            Stamp(saved, Reserved, Anchor);
            Route route = RoundTrip(saved);
            Assert.Equal(Reserved, route.BackingCadenceSeconds);
            Assert.Equal(Anchor, route.BackingPhaseAnchorUT);
            RouteStore.AddRoute(route);
            Install(ReservedFlatUnit());
            var env = new EligibleEnv();

            RouteOrchestrator.Tick(5300.0, env);
            Assert.Empty(DeliveryUTs());
            RouteOrchestrator.Tick(5400.0, env);
            Assert.Equal(new[] { 5400.0 }, DeliveryUTs());
            Assert.Equal(7L, route.LastObservedLoopCycleIndex);
            Assert.Equal(0, ClockLines());
        }

        // catches: a conversion that is not idempotent (a second reconcile on the same unit
        // halving the cursor again).
        [Fact]
        public void Conversion_Twice_IsIdempotent()
        {
            Route route = LoopRoute(cursor: 10);
            route.WindowAnchorCycleIndex = 10;
            GhostPlaybackLogic.LoopUnit unit = ReservedFlatUnit();

            Assert.True(RouteOrchestrator.ReconcileCursorClock(route, unit));
            Assert.Equal(5L, route.LastObservedLoopCycleIndex);
            Assert.Equal(-1L, route.WindowAnchorCycleIndex);

            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit));
            Assert.Equal(5L, route.LastObservedLoopCycleIndex);
            Assert.Equal(5L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(1, ClockLines());
        }

        // catches: a route stamped on the reserved clock whose unit is back to today's cadence
        // (the reserve no longer needed) keeping reserved cursor 5 on the 300 s clock, where it
        // would owe windows 6..10 again. Back down it is 10, and the stamp names the 300 s clock.
        [Fact]
        public void ReverseConversion_BackToTheUnreservedClock_ClearsTheStamp()
        {
            Route route = LoopRoute(cursor: 5);
            Stamp(route, Reserved, Anchor);
            RouteStore.AddRoute(route);
            Install(UnreservedFlatUnit());
            var env = new EligibleEnv();

            RouteOrchestrator.Tick(4200.0, env); // window 10's dock at 4150, consumed
            Assert.Empty(DeliveryUTs());
            Assert.Equal(10L, route.LastObservedLoopCycleIndex);
            Assert.Equal(Unreserved, route.BackingCadenceSeconds);
            Assert.Equal(Anchor, route.BackingPhaseAnchorUT);

            RouteOrchestrator.Tick(4500.0, env); // window 11 dock at 4450
            Assert.Equal(new[] { 4500.0 }, DeliveryUTs());
        }

        // catches (todo ROUTES-FINISH-1-0-6 C3): a route saved before the stamp, on a unit the
        // reserve never touched, converted (its cursors count this clock: today's rule, no
        // stall and no window owed twice) or left unstamped (a later change of the clock, a
        // destination station moved, could not be carried over). It is stamped with the unit's
        // clock, which the codec then writes, and no conversion line is printed.
        [Fact]
        public void UnreservedUnit_NoStamp_StampsItsClockWithoutConverting()
        {
            Route route = LoopRoute(cursor: 10);
            RouteStore.AddRoute(route);
            Install(UnreservedFlatUnit());

            RouteOrchestrator.Tick(4500.0, new EligibleEnv());
            Assert.Equal(new[] { 4500.0 }, DeliveryUTs());
            Assert.Equal(11L, route.LastObservedLoopCycleIndex);
            Assert.Equal(Unreserved, route.BackingCadenceSeconds);
            Assert.Equal(Anchor, route.BackingPhaseAnchorUT);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.Equal("300", node.GetValue("backingCadenceSeconds"));
            Assert.Equal("1000", node.GetValue("backingPhaseAnchorUT"));
            Assert.Equal(0, ClockLines());
            Assert.Contains(logLines, l => l.Contains("Route cursor clock:")
                && l.Contains("cursors stamped with the unit's clock cadence=300 anchor=1000"));
        }

        // catches (review of PR #3323, the stall direction): a 1.0.5 two-station route, whose
        // unit ran its own 300 s clock, now locked to the destination station's 2000 s period
        // (owner ruling Q5: the new timing at once). Its unstamped cursor 12 counted the 300 s
        // clock; read verbatim on the 2000 s clock it is ten cycles ahead and the route stalls
        // for ten windows. Clamped into the first stamping tick's cycle (dock cycle 2, cursor
        // 12 -> 2), window 2 is consumed and every later window delivers once: 3..12, ten runs.
        [Fact]
        public void UnstampedOldSave_LongerNewClock_ClampsAndDoesNotStall()
        {
            var locked = new GhostPlaybackLogic.LoopUnit(ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0, cadenceSeconds: 2000.0, phaseAnchorUT: 2500.0);
            Route route = LoopRoute(cursor: 12); // unstamped: counted on the 300 s clock
            route.WindowAnchorCycleIndex = 12;
            RouteStore.AddRoute(route);
            Install(locked);
            var env = new EligibleEnv();

            RouteOrchestrator.Tick(2500.0 + 2 * 2000.0 + 200.0, env);
            Assert.Empty(DeliveryUTs());
            Assert.Equal(2L, route.LastObservedLoopCycleIndex);
            Assert.Equal(2L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(-1L, route.WindowAnchorCycleIndex);
            Assert.Equal(2000.0, route.BackingCadenceSeconds);
            Assert.Equal(2500.0, route.BackingPhaseAnchorUT);
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains("Route cursor clock:")
                && l.Contains("(no stamp: clamped into the current cycle) dockCycle=2")
                && l.Contains("lastObserved 12->2") && l.Contains("cursorsClamped=2"));

            for (int c = 3; c <= 12; c++)
                RouteOrchestrator.Tick(2500.0 + c * 2000.0 + 200.0, env);
            Assert.Equal(10, DeliveryUTs().Count);
            Assert.Equal(2500.0 + 3 * 2000.0 + 200.0, DeliveryUTs()[0]);
            Assert.Equal(12L, route.LastObservedLoopCycleIndex);
            Assert.Equal(1, ClockLines()); // clamped once, never again
        }

        // catches: a stamped route whose clock gets a much shorter cadence (its loop no longer waits
        // out the attempt a Re-Fly replaced) paid at once for every launch of the new clock since its
        // last delivery. It owes what the old clock owed, at least the current window.
        [Theory]
        [InlineData(1, 1)]  // old clock: cursor 2 delivered, launch 3 on its way
        [InlineData(4, 3)]  // three launches of the old clock passed their dock in a warp
        public void StampedShorterClock_OwesNoLaunchThatNeverFlew(int oldLaunchesAgo, int delivered)
        {
            const double oldCadence = 10 * Unreserved;
            Route route = LoopRoute(cursor: 2);
            Stamp(route, oldCadence, Anchor);
            RouteStore.AddRoute(route);
            Install(UnreservedFlatUnit());
            double now = Anchor + (2 + oldLaunchesAgo) * oldCadence + (oldLaunchesAgo == 1 ? -100.0 : 100.0);

            Assert.True(RouteOrchestrator.ReconcileCursorClock(route, UnreservedFlatUnit(), now));

            long newest = RouteOrchestrator.NewestPassedCycleDockIndex(route, UnreservedFlatUnit(), now, out _);
            Assert.Equal(newest - delivered, route.LastObservedLoopCycleIndex);
            Assert.Equal(newest - delivered, route.Stops[0].LastFiredCycleIndex);
        }

        // catches: the same for a route that delivered only its first launch, or none yet: on a clock
        // that starts later the first launch has no counterpart and the cursor fell back to "none",
        // so every launch of the new clock since then was owed.
        [Theory]
        [InlineData(0, 3)]
        [InlineData(-1, 4)]
        public void StampedShorterClock_AFirstLaunchOwesNoMore(int cursor, int owed)
        {
            const double oldCadence = 10 * Unreserved;
            Route route = LoopRoute(cursor);
            Stamp(route, oldCadence, Anchor - 0.6 * Unreserved);
            RouteStore.AddRoute(route);
            Install(UnreservedFlatUnit());
            double now = Anchor + 3 * oldCadence + 100.0;

            Assert.True(RouteOrchestrator.ReconcileCursorClock(route, UnreservedFlatUnit(), now));

            long newest = RouteOrchestrator.NewestPassedCycleDockIndex(route, UnreservedFlatUnit(), now, out _);
            Assert.Equal(newest - owed, route.LastObservedLoopCycleIndex);
            Assert.Equal(newest - owed, route.Stops[0].LastFiredCycleIndex);
        }

        // catches (review of PR #3323, the owes-too-many direction): an unstamped cursor counted
        // on a longer clock (2000 s, cursor 2) is far behind on the 300 s clock the route loads
        // on (window 50 at the first tick). Read verbatim it owes 48 windows (a multi-stop
        // catch-up, or the warp catch-up, would deliver them all). Clamped it owes the current
        // window only: one run now, then one per window.
        [Fact]
        public void UnstampedOldSave_ShorterNewClock_OwesOnlyTheCurrentWindow()
        {
            Route route = LoopRoute(cursor: 2);
            GhostPlaybackLogic.LoopUnit unit = UnreservedFlatUnit();
            double firstTick = Anchor + 50 * Unreserved + 200.0; // window 50, past its dock

            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, firstTick));
            Assert.Equal(49L, route.LastObservedLoopCycleIndex);
            Assert.Equal(49L, route.Stops[0].LastFiredCycleIndex);
            Assert.True(route.HasBackingClock);
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains("Route cursor clock:")
                && l.Contains("dockCycle=50") && l.Contains("lastObserved 2->49"));

            Route ticked = LoopRoute(cursor: 2);
            ticked.Id = "route-ticked";
            RouteStore.AddRoute(ticked);
            Install(unit);
            var env = new EligibleEnv();
            for (int w = 50; w <= 53; w++)
                RouteOrchestrator.Tick(Anchor + w * Unreserved + 200.0, env);
            Assert.Equal(4, DeliveryUTs().Count);
            Assert.Equal(firstTick, DeliveryUTs()[0]);
            Assert.Equal(53L, ticked.LastObservedLoopCycleIndex);
        }

        // catches: the owes-too-many direction on a multi-stop route, where the catch-up loop
        // processes one owed cycle per pass: unstamped cursors far behind (2) fire cycle 49's
        // later windows as well as cycle 50's first (three deliveries in the first tick; the warp
        // catch-up would owe every cycle since 2). Clamped to the newest cycle whose FIRST window
        // has passed, minus one, cycle 50 is owed whole and only its passed window delivers.
        [Fact]
        public void UnstampedOldSave_MultiStop_ClampsEveryStopWithoutSplittingACycle()
        {
            Route route = LoopRoute(cursor: 2);
            route.Stops.Add(new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = 43u },
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                RecordedDockUT = 1200.0,
                LastFiredCycleIndex = 2,
            });
            route.Stops[0].RecordedDockUT = 1150.0;
            route.Stops.Add(new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = 44u },
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                RecordedDockUT = 1250.0,
                LastFiredCycleIndex = 2,
            });
            RouteStore.AddRoute(route);
            Install(UnreservedFlatUnit());

            // Window 50, between stop 0's dock (+150) and stop 1's (+200).
            RouteOrchestrator.Tick(Anchor + 50 * Unreserved + 170.0, new EligibleEnv());
            Assert.Single(DeliveryUTs()); // cycle 50's first window only, nothing before it
            Assert.Equal(50L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(49L, route.Stops[1].LastFiredCycleIndex);
            Assert.Equal(49L, route.Stops[2].LastFiredCycleIndex);
            Assert.True(route.HasBackingClock);
        }

        // catches (mirror): a route stamped on the clock it loads on, with a genuine backlog,
        // clamped as if its clock were unknown (the clamp only reads an ABSENT stamp); and an
        // unstamped route whose first tick is before the anchor stamped with no dock cycle.
        [Fact]
        public void StampedRoute_IsNeverClamped_AndAnUnknownCycleDefersTheStamp()
        {
            Route stamped = LoopRoute(cursor: 2);
            Stamp(stamped, Unreserved, Anchor);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(
                stamped, UnreservedFlatUnit(), Anchor + 50 * Unreserved + 200.0));
            Assert.Equal(2L, stamped.LastObservedLoopCycleIndex);
            Assert.Equal(2L, stamped.Stops[0].LastFiredCycleIndex);
            Assert.False(RouteOrchestrator.ClampUnstampedCursorsToLoadClock(
                stamped, UnreservedFlatUnit(), Anchor + 50 * Unreserved + 200.0));
            Assert.Equal(2L, stamped.LastObservedLoopCycleIndex);

            Route early = LoopRoute(cursor: 7);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(early, UnreservedFlatUnit(), 500.0));
            Assert.False(early.HasBackingClock);
            Assert.Equal(7L, early.LastObservedLoopCycleIndex);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(early, UnreservedFlatUnit()));
            Assert.False(early.HasBackingClock);

            Route never = LoopRoute(cursor: -1);
            Assert.True(RouteOrchestrator.ClampUnstampedCursorsToLoadClock(
                never, UnreservedFlatUnit(), Anchor + 50 * Unreserved + 200.0));
            Assert.Equal(-1L, never.LastObservedLoopCycleIndex);
            Assert.Equal(-1L, never.Stops[0].LastFiredCycleIndex);
            Assert.True(never.HasBackingClock);
            Assert.Equal(0, ClockLines());
        }

        // catches: a scheduled unit (its cycle index counts its launch list, not a lattice)
        // stamped, which would let a later change convert its cursors through a lattice it does
        // not run. It keeps today's rule: no stamp, no conversion; an earlier stamp is dropped.
        [Fact]
        public void ScheduledUnit_IsNotStamped()
        {
            var sched = new MissionRelaunchSchedule(0.0, 100.0, new[] { 777.0 }, new[] { 0.001 }, 0.0, 64, 0.0);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: Unreserved, phaseAnchorUT: Anchor,
                overlapCadenceSeconds: Unreserved, memberWindows: null,
                relaunchSchedule: sched, reaimPlan: null, reaimSchedule: null,
                unreservedCadenceSeconds: double.NaN, unreservedPhaseAnchorUT: double.NaN);
            Assert.False(RouteOrchestrator.IsStampableClock(unit));
            Assert.True(RouteOrchestrator.IsStampableClock(UnreservedFlatUnit()));
            Assert.True(RouteOrchestrator.IsStampableClock(ReservedFlatUnit()));

            Route route = LoopRoute(cursor: 4);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit));
            Assert.False(route.HasBackingClock);
            Assert.Equal(4L, route.LastObservedLoopCycleIndex);
        }

        // catches (todo ROUTES-FINISH-1-0-6 C3): an unreserved lattice clock change (a station
        // lock dropped and back) not converting: the cursor counted on a 300 s clock carried
        // verbatim onto a 2000 s clock stalls the route for months. Window 12 of the 300 s clock
        // (relaunch 4600) is cycle 1 of the 2000 s clock anchored at 2500; back down it is 12.
        [Fact]
        public void UnreservedClockChange_ConvertsBothWays()
        {
            var plain = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: Unreserved, phaseAnchorUT: Anchor);
            var locked = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 2000.0, phaseAnchorUT: 2500.0);
            Route route = LoopRoute(cursor: 12);
            Stamp(route, Unreserved, Anchor);

            Assert.True(RouteOrchestrator.ReconcileCursorClock(route, locked));
            Assert.Equal(1L, route.LastObservedLoopCycleIndex);
            Assert.Equal(1L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(2000.0, route.BackingCadenceSeconds);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, locked));

            Assert.True(RouteOrchestrator.ReconcileCursorClock(route, plain));
            Assert.Equal(12L, route.LastObservedLoopCycleIndex);
            Assert.Equal(Unreserved, route.BackingCadenceSeconds);
            Assert.Contains(logLines, l => l.Contains("Route cursor clock:") && l.Contains("[INFO]")
                && l.Contains("(reserved=0): lastObserved 12->1"));
        }

        // catches: the codec writing a NaN stamp, losing precision, or reading a half stamp as a
        // clock.
        [Fact]
        public void Codec_RoundTripsTheStamp_ExactlyAndSparsely()
        {
            Route route = LoopRoute(cursor: 3);
            Stamp(route, 18642316.123456789, 2512.5);
            Route back = RoundTrip(route);
            Assert.Equal(18642316.123456789, back.BackingCadenceSeconds);
            Assert.Equal(2512.5, back.BackingPhaseAnchorUT);

            var half = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(LoopRoute(cursor: 3), half);
            half.AddValue("backingCadenceSeconds", "600");
            Route halfBack = RouteCodec.DeserializeFrom(half);
            Assert.False(halfBack.HasBackingClock);
            Assert.True(double.IsNaN(halfBack.BackingCadenceSeconds));
        }

        // ==================================================================
        // In-session load across the conversion
        // ==================================================================

        // catches: an in-session load putting the save's unreserved cursor (10) back on a route
        // whose stamp says reserved: the next tick would read 10 as reserved and stall. The
        // restore carries the save's (absent) stamp with its cursors, so the next tick converts
        // again and delivers the next flown window exactly once.
        [Fact]
        public void InSessionLoad_AcrossTheConversion_RestoresTheSavesClockWithItsCursors()
        {
            Route saved = LoopRoute(cursor: 10);
            Route kept = LoopRoute(cursor: 10);
            RouteStore.AddRoute(kept);
            Install(ReservedFlatUnit());
            var env = new EligibleEnv();
            RouteOrchestrator.Tick(4500.0, env);
            Assert.True(kept.HasBackingClock);
            Assert.Equal(5L, kept.LastObservedLoopCycleIndex);

            RouteRewindClassifier.ResetCycleStateForRewind(kept, 4600.0);
            Assert.False(kept.HasBackingClock);
            int restored = RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { kept }, new[] { saved }, 4600.0, 4100.0, out int changed, out _);
            Assert.Equal(1, restored);
            Assert.Equal(0, changed);
            Assert.Equal(10L, kept.LastObservedLoopCycleIndex);
            Assert.False(kept.HasBackingClock);

            RouteOrchestrator.Tick(4800.0, env);
            Assert.Equal(new[] { 4800.0 }, DeliveryUTs());
            Assert.Equal(6L, kept.LastObservedLoopCycleIndex);
            Assert.True(kept.HasBackingClock);

            // The other way: a save taken after the conversion restores its stamp.
            Route savedStamped = LoopRoute(cursor: 6);
            Stamp(savedStamped, Reserved, Anchor);
            RouteRewindClassifier.ResetCycleStateForRewind(kept, 5000.0);
            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { kept }, new[] { savedStamped }, 5000.0, 4900.0, out _, out _);
            Assert.Equal(Reserved, kept.BackingCadenceSeconds);
            Assert.Equal(Anchor, kept.BackingPhaseAnchorUT);
        }

        // ==================================================================
        // Cadence multiplier on a windowed reserved unit
        // ==================================================================

        // catches: CadenceMultiplier 2 on a re-aim unit flying every second synodic window
        // counting its modulo over the unreserved windows (it would deliver every fourth reserved
        // cycle or never). Converted, the anchor is re-adopted at the next flown window and every
        // second reserved cycle delivers: cycles 6 and 8, never 7 or 9.
        [Fact]
        public void CadenceMultiplierTwo_OnAReservedWindowedUnit_DeliversEverySecondFlownWindow()
        {
            Route route = LoopRoute(cursor: 10);
            route.ReaimWindowBasisEngaged = true;
            route.WindowAnchorCycleIndex = 10;
            route.CadenceMultiplier = 2;
            RouteStore.AddRoute(route);
            Install(ReservedReaimUnit());
            var env = new EligibleEnv();

            var fired = new List<long>();
            for (long c = 5; c <= 10; c++)
            {
                int before = DeliveryUTs().Count;
                RouteOrchestrator.Tick(Anchor + 6000.0 * c + 200.0, env); // past cycle c's dock
                if (DeliveryUTs().Count > before)
                    fired.Add(c);
            }
            Assert.Equal(new long[] { 6, 8, 10 }, fired);
            Assert.Equal(6L, route.WindowAnchorCycleIndex);
        }

        // ==================================================================
        // Multi-stop and the cursor resets
        // ==================================================================

        // catches: a stop cursor left on the old clock (the multi-stop gate would read it as a
        // far-future cycle and never fire that stop again). A cycle half-fired in a flown window
        // (stop 0 at 10, stop 1 at 9) resumes: stop 1 still owes reserved cycle 5, the same window.
        [Fact]
        public void MultiStop_EveryStopCursorConverts()
        {
            Route route = LoopRoute(cursor: 10);
            route.Stops.Add(new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = 43u },
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                RecordedDockUT = 1200.0,
                LastFiredCycleIndex = 9,
            });
            route.Stops.Add(new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = 44u },
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                RecordedDockUT = 1250.0,
                LastFiredCycleIndex = -1,
            });

            Assert.True(RouteOrchestrator.ReconcileCursorClock(route, ReservedFlatUnit()));
            Assert.Equal(5L, route.LastObservedLoopCycleIndex);
            Assert.Equal(5L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(4L, route.Stops[1].LastFiredCycleIndex);
            Assert.Equal(-1L, route.Stops[2].LastFiredCycleIndex);
            Assert.Contains(logLines, l => l.Contains("Route cursor clock:")
                && l.Contains("lastObserved 10->5") && l.Contains("cursorsConverted=3"));
        }

        // catches: a cursor reset that leaves the stamp behind (the reset -1 cursors count no
        // clock; a kept stamp would then name a clock the next cursors were never counted on).
        [Fact]
        public void EveryCursorReset_ClearsTheStamp()
        {
            Route paused = LoopRoute(cursor: 6, status: RouteStatus.Paused);
            Stamp(paused, Reserved, Anchor);
            Assert.True(RouteOrchestrator.TryActivate(paused, 5000.0));
            Assert.False(paused.HasBackingClock);

            Route flat = LoopRoute(cursor: 6);
            Stamp(flat, Reserved, Anchor);
            Assert.True(RouteCadence.ApplyMultiplier(flat, 2, -1.0));
            Assert.Equal(-1L, flat.LastObservedLoopCycleIndex);
            Assert.False(flat.HasBackingClock);

            Route rewound = LoopRoute(cursor: 6);
            Stamp(rewound, Reserved, Anchor);
            RouteRewindClassifier.ResetCycleStateForRewind(rewound, 5000.0);
            Assert.False(rewound.HasBackingClock);

            Route materialized = LoopRoute(cursor: 6);
            Stamp(materialized, Reserved, Anchor);
            RouteRewindClassifier.ResetToFreshForMaterialize(materialized);
            Assert.False(materialized.HasBackingClock);
        }

        // catches: the windowed cadence rebase snapping the cursors to the reserved unit's
        // current cycle without stamping that clock (the next tick would convert the fresh
        // reserved cursor as if it were unreserved and owe a window again).
        [Fact]
        public void WindowedCadenceRebase_StampsTheReservedClock()
        {
            Route route = LoopRoute(cursor: 3);
            route.ReaimWindowBasisEngaged = true;
            RouteStore.AddRoute(route);
            Install(ReservedReaimUnit());

            Assert.True(RouteCadence.ApplyMultiplier(route, 2, Anchor + 6000.0 * 4 + 200.0));
            Assert.Equal(4L, route.LastObservedLoopCycleIndex);
            Assert.Equal(6000.0, route.BackingCadenceSeconds);
            Assert.Equal(Anchor, route.BackingPhaseAnchorUT);
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, ReservedReaimUnit()));
            Assert.Equal(4L, route.LastObservedLoopCycleIndex);
        }

        // ==================================================================
        // The pure conversion
        // ==================================================================

        [Theory]
        [InlineData(-1L, -1L)]
        [InlineData(0L, 0L)]
        [InlineData(1L, 0L)]
        [InlineData(10L, 5L)]
        [InlineData(11L, 5L)]
        [InlineData(199L, 99L)]
        public void ConvertCursor_RaisedTwoFold_IsTheFloorOfHalf(long cursor, long expected)
        {
            Assert.Equal(expected, RouteLoopClock.ConvertCursorBetweenClocks(
                cursor, Unreserved, Anchor, Reserved, Anchor));
        }

        // catches: the pad alignment's anchor nudge (up to a day and a half) and its whole-day
        // cadence quantization moving a converted cursor by one window.
        [Fact]
        public void ConvertCursor_AbsorbsTheAnchorNudgeAndQuantization()
        {
            const double synodic = 3000.0;
            // Reserved clock anchored 40 s later with a cadence 10 s off twice the synodic period.
            for (long w = 0; w <= 40; w++)
                Assert.Equal(w / 2, RouteLoopClock.ConvertCursorBetweenClocks(
                    w, synodic, Anchor, 2 * synodic + 10.0, Anchor + 40.0));
            // Back down.
            Assert.Equal(10L, RouteLoopClock.ConvertCursorBetweenClocks(
                5, 2 * synodic + 10.0, Anchor + 40.0, synodic, Anchor));
            Assert.Equal(-1L, RouteLoopClock.ConvertCursorBetweenClocks(
                5, double.NaN, Anchor, synodic, Anchor));
        }
    }
}
