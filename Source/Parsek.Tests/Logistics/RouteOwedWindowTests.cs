using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Warp catch-up step 1 (docs/dev/plans/plan-route-warp-catch-up.md 4.2): which window a
    /// loop route owes next (<see cref="RouteOrchestrator.NextOwedWindow"/>), one cycle at a
    /// time and in time order, and the two kinds of cursor reset (the anchor-moving restart
    /// clears <see cref="Route.CursorSeedPending"/>, the anchor-keeping reset sets it and the
    /// seed applies it). Nothing in the live tick calls these yet; the cells drive them
    /// directly, and the drain cells stand in for step 2's queue (fire the window, advance its
    /// cursor, ask again).
    /// </summary>
    [Collection("Sequential")]
    public class RouteOwedWindowTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteOwedWindowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
        }

        public void Dispose()
        {
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Flat unit: span [1000, 1300], cadence 300, anchor 1000. A dock at 1150 is reached at
        // 1150 + 300k; docks at 1100 / 1200 at 1100 + 300k / 1200 + 300k.
        private static GhostPlaybackLogic.LoopUnit Flat()
        {
            return RouteDockInstantTests.FlatUnit(cadence: 300.0);
        }

        private static Route SingleStop(double dockUT = 1150.0, long cursor = -1)
        {
            return new Route
            {
                Id = "route-owed-single",
                Status = RouteStatus.Active,
                BackingMissionTreeId = "tree-1",
                RecordedDockUT = dockUT,
                LastObservedLoopCycleIndex = cursor,
                Stops = new List<RouteStop> { new RouteStop() },
            };
        }

        private static Route MultiStop(long cursorA = -1, long cursorB = -1, double dockA = 1100.0, double dockB = 1200.0)
        {
            return new Route
            {
                Id = "route-owed-multi",
                Status = RouteStatus.Active,
                BackingMissionTreeId = "tree-1",
                RecordedDockUT = dockB,
                Stops = new List<RouteStop>
                {
                    new RouteStop { RecordedDockUT = dockA, LastFiredCycleIndex = cursorA },
                    new RouteStop { RecordedDockUT = dockB, LastFiredCycleIndex = cursorB },
                },
            };
        }

        // Step 2's loop in miniature: fly every owed window in time order, advancing the
        // window's own cursor. Returns the windows in the order flown.
        private static List<OwedWindow> Drain(Route route, GhostPlaybackLogic.LoopUnit unit, double tickUT)
        {
            var flown = new List<OwedWindow>();
            while (RouteOrchestrator.NextOwedWindow(route, unit, tickUT, out OwedWindow w))
            {
                flown.Add(w);
                if (w.StopIndex < 0)
                    route.LastObservedLoopCycleIndex = w.Cycle;
                else
                    route.Stops[w.StopIndex].LastFiredCycleIndex = w.Cycle;
                Assert.True(flown.Count < 10000, "drain did not terminate");
            }
            return flown;
        }

        // ==================================================================
        // NextOwedWindow, single-stop
        // ==================================================================

        // catches: the owed window collapsed to the newest passed cycle (today's warp rule)
        // instead of the next cycle after the cursor, or its instant taken as the tick UT.
        [Fact]
        public void SingleStop_OwesTheCycleAfterTheCursor_AtItsOwnInstant()
        {
            var unit = Flat();
            Route route = SingleStop();
            // Tick 2100: docks of cycles 0 (1150), 1 (1450), 2 (1750) and 3 (2050) passed.
            Assert.True(RouteOrchestrator.NextOwedWindow(route, unit, 2100.0, out OwedWindow w));
            Assert.Equal(0L, w.Cycle);
            Assert.Equal(-1, w.StopIndex);
            Assert.Equal(1150.0, w.InstantUT);
            Assert.Equal(DockInstantMethod.ClosedForm, w.Method);
            Assert.False(w.IsInstantApproximate);

            route.LastObservedLoopCycleIndex = 2;
            Assert.True(RouteOrchestrator.NextOwedWindow(route, unit, 2100.0, out w));
            Assert.Equal(3L, w.Cycle);
            Assert.Equal(2050.0, w.InstantUT);

            route.LastObservedLoopCycleIndex = 3;
            Assert.False(RouteOrchestrator.NextOwedWindow(route, unit, 2100.0, out _));
        }

        // catches: a window owed before its dock (the ghost still launching), or one owed on
        // a route that does not drive its ghost, or with a dock outside the span.
        [Fact]
        public void SingleStop_OwesNothing_BeforeTheDock_WhenNotRunning_OrOutOfSpan()
        {
            var unit = Flat();
            Assert.False(RouteOrchestrator.NextOwedWindow(SingleStop(), unit, 1149.0, out _));
            Assert.False(RouteOrchestrator.NextOwedWindow(SingleStop(), unit, 900.0, out _));
            Assert.True(RouteOrchestrator.NextOwedWindow(SingleStop(), unit, 1150.0, out _));

            Route paused = SingleStop();
            paused.Status = RouteStatus.Paused;
            Assert.False(RouteOrchestrator.NextOwedWindow(paused, unit, 5000.0, out _));

            Assert.False(RouteOrchestrator.NextOwedWindow(SingleStop(dockUT: 1400.0), unit, 5000.0, out _));
            Assert.False(RouteOrchestrator.NextOwedWindow(null, unit, 5000.0, out _));
        }

        // catches (R1): a warp that delivers fewer runs than came due. One big tick over a
        // thousand cycles owes every one of them, once, in time order.
        [Fact]
        public void SingleStop_DrainAfterALongWarp_OwesEveryRunOnceInTimeOrder()
        {
            var unit = Flat();
            Route route = SingleStop();
            double tick = 1000.0 + 300.0 * 1000.0 + 10.0; // cycle 1000 not yet docked (1150 + 300000)
            List<OwedWindow> flown = Drain(route, unit, tick);
            Assert.Equal(1000, flown.Count);
            for (int i = 0; i < flown.Count; i++)
            {
                Assert.Equal((long)i, flown[i].Cycle);
                Assert.Equal(1150.0 + 300.0 * i, flown[i].InstantUT, 6);
            }
            Assert.Equal(999L, route.LastObservedLoopCycleIndex);
        }

        // catches: the bisection path (a loiter-cut unit) owing a different set of runs than
        // the crossing detector, or placing an instant after the tick.
        [Fact]
        public void SingleStop_LoiterCutUnit_DrainUsesTheBisection_AndMatchesTheClock()
        {
            var unit = RouteDockInstantTests.LoiterCutUnit(); // dock 1150 reached at 1110 + 300k
            Route route = SingleStop();
            double tick = 1000.0 + 300.0 * 40.0 + 50.0;
            long newest = RouteLoopClock.DockCycleIndexAt(unit, 1150.0, tick);
            List<OwedWindow> flown = Drain(route, unit, tick);
            Assert.Equal(newest + 1, flown.Count);
            for (int i = 0; i < flown.Count; i++)
            {
                Assert.Equal(DockInstantMethod.Bisection, flown[i].Method);
                Assert.Equal(1110.0 + 300.0 * i, flown[i].InstantUT, 2);
                Assert.True(flown[i].InstantUT <= tick);
            }
        }

        // ==================================================================
        // NextOwedWindow, multi-stop
        // ==================================================================

        // catches: the multi-stop owed set read as "every window of the lowest owed cycle"
        // instead of the earliest window, or a later stop owed before an earlier one.
        [Fact]
        public void MultiStop_EarliestWindowWins_ThenItsPartner()
        {
            var unit = Flat();
            Route route = MultiStop();
            // Tick 1250: cycle 0's A (1100) and B (1200) both passed.
            Assert.True(RouteOrchestrator.NextOwedWindow(route, unit, 1250.0, out OwedWindow w));
            Assert.Equal(0, w.StopIndex);
            Assert.Equal(0L, w.Cycle);
            Assert.Equal(1100.0, w.InstantUT);

            route.Stops[0].LastFiredCycleIndex = 0;
            Assert.True(RouteOrchestrator.NextOwedWindow(route, unit, 1250.0, out w));
            Assert.Equal(1, w.StopIndex);
            Assert.Equal(0L, w.Cycle);
            Assert.Equal(1200.0, w.InstantUT);

            // Between A and B of cycle 1 (A at 1400, B at 1500): only A of cycle 1.
            route.Stops[1].LastFiredCycleIndex = 0;
            Assert.True(RouteOrchestrator.NextOwedWindow(route, unit, 1450.0, out w));
            Assert.Equal(0, w.StopIndex);
            Assert.Equal(1L, w.Cycle);
            route.Stops[0].LastFiredCycleIndex = 1;
            Assert.False(RouteOrchestrator.NextOwedWindow(route, unit, 1450.0, out _));
        }

        // catches: two windows with the same instant ordered by list position alone (a later
        // stop listed first) or nondeterministically.
        [Fact]
        public void MultiStop_EqualInstants_TieByDockThenStopOrder()
        {
            var unit = Flat();
            Route same = MultiStop(dockA: 1200.0, dockB: 1200.0);
            Assert.True(RouteOrchestrator.NextOwedWindow(same, unit, 1250.0, out OwedWindow w));
            Assert.Equal(0, w.StopIndex);

            // B (dock 1100) listed second but docking first.
            Route reversed = MultiStop(dockA: 1200.0, dockB: 1100.0);
            Assert.True(RouteOrchestrator.NextOwedWindow(reversed, unit, 1250.0, out w));
            Assert.Equal(1, w.StopIndex);
            Assert.Equal(1100.0, w.InstantUT);
        }

        // catches (R1, multi-stop): a long warp delivering one window per stop instead of
        // every window of every cycle, A, B, A, B in time order.
        [Fact]
        public void MultiStop_DrainAfterALongWarp_AlternatesStopsInTimeOrder()
        {
            var unit = Flat();
            Route route = MultiStop();
            double tick = 1000.0 + 300.0 * 50.0 + 150.0; // cycle 50: A (1100+15000) passed, B not
            List<OwedWindow> flown = Drain(route, unit, tick);
            Assert.Equal(50 * 2 + 1, flown.Count);
            for (int i = 0; i < flown.Count; i++)
            {
                Assert.Equal(i % 2, flown[i].StopIndex);
                Assert.Equal((long)(i / 2), flown[i].Cycle);
                if (i > 0)
                    Assert.True(flown[i].InstantUT > flown[i - 1].InstantUT);
            }
            Assert.Equal(50L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(49L, route.Stops[1].LastFiredCycleIndex);
        }

        // ==================================================================
        // The descent-trigger refusal (REAIM-S4-DELIVERY-OFFSET-COLD-CACHE)
        // ==================================================================

        // catches: a descent-trigger window dropped because its instant cannot be computed
        // yet, or computed through the cold cache. It stays owed, at the tick UT, logged.
        [Fact]
        public void DescentTriggerUnit_WindowStaysOwed_AtTheTickUT_WithALogLine()
        {
            var unit = RouteDockInstantTests.DescentUnit();
            Route route = SingleStop(dockUT: 1250.0);
            Assert.True(RouteOrchestrator.NextOwedWindow(route, unit, 900.0, out OwedWindow w));
            Assert.Equal(0L, w.Cycle);
            Assert.True(w.IsInstantApproximate);
            Assert.Equal(900.0, w.InstantUT);
            Assert.Equal(DockInstantRefusal.DescentTriggerColdCache, w.Refusal);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("instant unresolved (DescentTriggerColdCache)")
                && l.Contains("REAIM-S4-DELIVERY-OFFSET-COLD-CACHE")
                && l.Contains("ut=900"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("Route catch-up"));
        }

        // ==================================================================
        // Bracket helper
        // ==================================================================

        // catches: a low bracket that has already reached the cycle (the bisection would then
        // refuse every backlog window deeper than one step).
        [Fact]
        public void BracketOwedInstantLow_StepsBackPastTheInstant()
        {
            var unit = RouteDockInstantTests.LoiterCutUnit();
            double tick = 1000.0 + 300.0 * 500.0;
            double lo = RouteOrchestrator.BracketOwedInstantLow(unit, 1150.0, 3, tick);
            Assert.True(RouteLoopClock.DockCycleIndexAt(unit, 1150.0, lo) < 3);
            Assert.True(lo < 1110.0 + 300.0 * 3);
            Assert.Equal(0L, RouteOrchestrator.NextCycleAfter(-5));
            Assert.Equal(4L, RouteOrchestrator.NextCycleAfter(3));
        }

        // ==================================================================
        // The two kinds of cursor reset and the seed
        // ==================================================================

        // catches: a seed request written by an anchor-keeping reset but never logged, or
        // re-logged on every call.
        [Fact]
        public void MarkCursorSeedPending_SetsTheFlagOnce_AndLogs()
        {
            Route route = SingleStop(cursor: 7);
            RouteOrchestrator.MarkCursorSeedPending(route, "cadence-change");
            Assert.True(route.CursorSeedPending);
            Assert.Equal(7L, route.LastObservedLoopCycleIndex); // the mark itself moves no cursor
            Assert.Single(logLines.FindAll(l => l.Contains("seed pending (cadence-change)")));
            RouteOrchestrator.MarkCursorSeedPending(route, "cadence-change");
            Assert.Single(logLines.FindAll(l => l.Contains("seed pending")));
            RouteOrchestrator.MarkCursorSeedPending(null, "x");
        }

        // catches (rev 1 review finding 2): Activate leaving a seed request standing, so the
        // seed would drop every run between the press and the next tick. The anchor moves to
        // the press, so nothing is seeded: cycle 0 of the new anchor is owed.
        [Fact]
        public void Activate_MovesTheAnchor_AndClearsAPendingSeed()
        {
            Route route = SingleStop(cursor: 12);
            route.Status = RouteStatus.Paused;
            route.CursorSeedPending = true;
            Assert.True(RouteOrchestrator.TryActivate(route, 5000.0));
            Assert.False(route.CursorSeedPending);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
            Assert.Equal(5000.0, route.LoopAnchorUT);
        }

        // catches: the seed owing a backlog (cursor left at -1) or skipping the newest
        // crossing (cursor seeded to the newest itself).
        [Fact]
        public void Seed_SingleStop_OwesOnlyTheNewestCrossing()
        {
            var unit = Flat();
            Route route = SingleStop();
            route.CursorSeedPending = true;
            // Tick 2600: cycle 4's dock (2350) is the newest passed.
            Assert.True(RouteOrchestrator.SeedPendingCursors(route, unit, 2600.0));
            Assert.False(route.CursorSeedPending);
            Assert.Equal(3L, route.LastObservedLoopCycleIndex);
            List<OwedWindow> flown = Drain(route, unit, 2600.0);
            Assert.Single(flown);
            Assert.Equal(4L, flown[0].Cycle);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Route cursor seed:")
                && l.Contains("newestDockCycle=4") && l.Contains("lastObserved -1->3"));
        }

        // catches: a seed that lowers a cursor (a stale flag would replay delivered runs),
        // or one that runs without the flag.
        [Fact]
        public void Seed_NeverLowersACursor_AndIsANoOpWithoutTheFlag()
        {
            var unit = Flat();
            Route ahead = SingleStop(cursor: 4);
            Assert.False(RouteOrchestrator.SeedPendingCursors(ahead, unit, 2600.0));
            Assert.Equal(4L, ahead.LastObservedLoopCycleIndex);

            ahead.CursorSeedPending = true;
            Assert.True(RouteOrchestrator.SeedPendingCursors(ahead, unit, 2600.0));
            Assert.Equal(4L, ahead.LastObservedLoopCycleIndex);
            Assert.False(ahead.CursorSeedPending);
            Assert.False(RouteOrchestrator.NextOwedWindow(ahead, unit, 2600.0, out _));
        }

        // catches: a seed before the first dock writing a cursor below -1 or above it.
        [Fact]
        public void Seed_BeforeTheFirstDock_LeavesTheCursorAtMinusOne()
        {
            var unit = Flat();
            Route route = SingleStop();
            route.CursorSeedPending = true;
            Assert.True(RouteOrchestrator.SeedPendingCursors(route, unit, 900.0));
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
            Assert.False(route.CursorSeedPending);
        }

        // catches: a multi-stop seed that splits a cycle (the later stop seeded one cycle
        // behind the earlier, owing a stray window of the previous cycle).
        [Fact]
        public void Seed_MultiStop_BetweenTwoDocks_OwesTheCycleWhole()
        {
            var unit = Flat();
            Route route = MultiStop();
            route.CursorSeedPending = true;
            // Tick 2350: cycle 4's A (2300) passed, B (2400) not yet.
            Assert.True(RouteOrchestrator.SeedPendingCursors(route, unit, 2350.0));
            Assert.Equal(3L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(3L, route.Stops[1].LastFiredCycleIndex);
            Assert.Equal(3L, route.LastObservedLoopCycleIndex);

            List<OwedWindow> now = Drain(route, unit, 2350.0);
            Assert.Single(now);
            Assert.Equal(0, now[0].StopIndex);
            Assert.Equal(4L, now[0].Cycle);

            List<OwedWindow> later = Drain(route, unit, 2410.0);
            Assert.Single(later);
            Assert.Equal(1, later[0].StopIndex);
            Assert.Equal(4L, later[0].Cycle);
        }
    }
}
