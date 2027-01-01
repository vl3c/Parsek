using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Warp catch-up step 2b (docs/dev/done/plans/plan-route-warp-catch-up.md 4.2 to 4.6, todo
    /// ROUTES-FINISH-1-0-6 A1): the route tick's run queue flies every run a route owes, in
    /// time order, under a per-tick budget, reading <see cref="Route.CursorSeedPending"/> to
    /// owe nothing for the time before a kind-2 reset. Each cell drives
    /// <see cref="RouteOrchestrator.Tick(double, IRouteRuntimeEnvironment)"/> through the
    /// loop-unit and delivery seams. Flat unit: span [1000, 1300], cadence 300, anchor 1000,
    /// so the dock at 1150 of cycle k is reached at 1150 + 300 k.
    /// </summary>
    [Collection("Sequential")]
    public class RouteWarpCatchUpTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public RouteWarpCatchUpTests()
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
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.ResetWindowBasisTransitionCountsForTesting();
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.ResetWindowBasisTransitionCountsForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ==================================================================
        // Fixture
        // ==================================================================

        private const double Cadence = 300.0;

        private static GhostPlaybackLogic.LoopUnit Unit(double anchor = 1000.0)
        {
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: anchor, spanEndUT: anchor + Cadence,
                cadenceSeconds: Cadence, phaseAnchorUT: anchor);
        }

        private static double DockInstant(long cycle, double anchor = 1000.0) => anchor + 150.0 + Cadence * cycle;

        private static Route SingleStop(
            string id = "route-warp", long cursor = -1, bool ksc = true,
            RouteStatus status = RouteStatus.Active, double anchor = 1000.0)
        {
            return new Route
            {
                Id = id,
                Name = id,
                Status = status,
                IsKscOrigin = ksc,
                Origin = ksc ? default(RouteEndpoint) : new RouteEndpoint { VesselPersistentId = 77u, RootPartUId = 1u },
                BackingMissionTreeId = "tree-1",
                RecordedDockUT = anchor + 150.0,
                DockMemberRecordingId = "rec-dock",
                LoopAnchorUT = anchor,
                LastObservedLoopCycleIndex = cursor,
                DispatchInterval = Cadence,
                TransitDuration = Cadence,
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

        // Stop A docks at 1100 (phase 100), stop B at 1200 (phase 200).
        private static Route TwoStop(long cursorA, long cursorB, long observed, RouteStatus status = RouteStatus.Active)
        {
            Route route = SingleStop(id: "route-warp-multi", cursor: observed, status: status);
            route.RecordedDockUT = 1200.0;
            route.Stops = new List<RouteStop>
            {
                new RouteStop
                {
                    RecordedDockUT = 1100.0, LastFiredCycleIndex = cursorA,
                    Endpoint = new RouteEndpoint { VesselPersistentId = 42u },
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                },
                new RouteStop
                {
                    RecordedDockUT = 1200.0, LastFiredCycleIndex = cursorB,
                    Endpoint = new RouteEndpoint { VesselPersistentId = 43u },
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                },
            };
            return route;
        }

        private void InstallUnit(GhostPlaybackLogic.LoopUnit unit)
        {
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
        }

        // A destination of a fixed number of runs: each delivery fills one slot; a full
        // destination holds the run. The origin (a vessel origin only) carries a fixed number
        // of runs' cargo: a dry origin holds the run (R6).
        private sealed class CountingEnv : IRouteRuntimeEnvironment
        {
            internal int RoomForRuns = int.MaxValue;
            internal int OriginRuns = int.MaxValue;
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = string.Empty; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = string.Empty; return true; }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall)
            {
                bool ok = OriginRuns > 0;
                lackingResource = ok ? string.Empty : "LiquidFuel";
                shortfall = ok ? 0.0 : 100.0;
                return ok;
            }
            public bool DestinationHasCapacity(Route route, out string fullResource)
            {
                bool ok = RoomForRuns > 0;
                fullResource = ok ? string.Empty : "LiquidFuel";
                return ok;
            }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private void InstallFakeDelivery(CountingEnv env)
        {
            RouteOrchestrator.DeliveryApplierForTesting = (route, currentUT, e) =>
            {
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered,
                    UT = currentUT,
                    RouteId = route.Id,
                    RouteCycleId = "cycle-" + (route.CompletedCycles + route.SkippedCycles).ToString(IC),
                    RouteStopIndex = 0,
                    Sequence = 0,
                });
                route.CompletedCycles += 1;
                if (env != null && env.RoomForRuns != int.MaxValue)
                    env.RoomForRuns--;
                route.TransitionTo(RouteStatus.Active, "delivered-loop-fake");
            };
            RouteOrchestrator.OriginDebitApplierForTesting = (route, ut, e, due) =>
            {
                if (env != null && env.OriginRuns != int.MaxValue)
                    env.OriginRuns--;
                return new RouteOrchestrator.OriginDebitOutcome
                {
                    ActualDebited = new Dictionary<string, double>(StringComparer.Ordinal) { { "LiquidFuel", 100.0 } },
                    OriginVesselPid = 77u,
                };
            };
        }

        // The multi-stop row emitter: the real per-window path, a delivered row per window.
        private void InstallRowEmitter()
        {
            RouteOrchestrator.DeliveryRowEmitterForTesting =
                (route, currentUT, env, cycleId, stopIndex, bumpCompletedCycle) =>
                {
                    RouteEventLog.Add(new RouteEvent
                    {
                        Type = RouteEventType.RouteCargoDelivered,
                        UT = currentUT,
                        RouteId = route.Id,
                        RouteCycleId = cycleId,
                        RouteStopIndex = stopIndex,
                        Sequence = 0,
                    });
                };
        }

        private static List<RouteEvent> Rows(RouteEventType type, string routeId = null) =>
            RouteEventLog.Events.Where(e => e != null && e.Type == type
                && (routeId == null || e.RouteId == routeId)).ToList();

        private static Route Live(string id) => RouteStore.CommittedRoutes.Single(r => r.Id == id);

        private static ConfigNode SaveRoutes()
        {
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            return node;
        }

        // ==================================================================
        // Every run, in time order, held where a gate holds it
        // ==================================================================

        // catches: a warp over a destination that fills part way through delivering past the
        // capacity, debiting a held run, or losing the place of the later runs. Room for three
        // runs, ten owed: three delivered, seven held (one hold row per episode), no dispatch
        // or debit for a held run.
        [Fact]
        public void DestinationFillsMidWarp_LaterRunsHeld_NoDebit()
        {
            var env = new CountingEnv { RoomForRuns = 3 };
            RouteStore.AddRoute(SingleStop(ksc: false));
            InstallUnit(Unit());
            InstallFakeDelivery(env);

            RouteOrchestrator.Tick(DockInstant(9) + 10.0, env);

            Route r = Live("route-warp");
            Assert.Equal(3, r.CompletedCycles);
            Assert.Equal(7, r.SkippedCycles);
            Assert.Equal(9L, r.LastObservedLoopCycleIndex);
            Assert.Equal(3, Rows(RouteEventType.RouteDispatched).Count);
            Assert.Equal(3, Rows(RouteEventType.RouteCargoDebited).Count);
            Assert.Equal(new[] { DockInstant(0), DockInstant(1), DockInstant(2) },
                Rows(RouteEventType.RouteCargoDelivered).Select(e => e.RunUT).ToArray());
            Assert.Contains(logLines, l => l.Contains("BLOCKED kind=") && l.Contains("runUT=" + DockInstant(3).ToString("R", IC)));
            Assert.Contains(logLines, l => l.Contains("Route catch-up: flew 10 window(s)") && l.Contains("held=7"));
        }

        // catches: R6 under warp: a source that runs dry part way through still dispatching
        // (creating cargo), or a later run debiting an empty source. Cargo for four runs, ten
        // owed: four delivered and debited, six held.
        [Fact]
        public void DrySourceMidWarp_LaterRunsHeld()
        {
            var env = new CountingEnv { OriginRuns = 4 };
            RouteStore.AddRoute(SingleStop(ksc: false));
            InstallUnit(Unit());
            InstallFakeDelivery(env);

            RouteOrchestrator.Tick(DockInstant(9) + 10.0, env);

            Route r = Live("route-warp");
            Assert.Equal(4, r.CompletedCycles);
            Assert.Equal(6, r.SkippedCycles);
            Assert.Equal(4, Rows(RouteEventType.RouteCargoDebited).Count);
            Assert.Equal(0, env.OriginRuns);
            Assert.Contains(logLines, l => l.Contains("BLOCKED kind=OriginLacksCargo"));
        }

        // catches: two routes' runs flown route by route instead of in time order across
        // routes (a chain would then read a state from the wrong moment). Route A docks at
        // 1150 + 300k, route B (anchor 1100) at 1250 + 300k: the queue alternates A, B.
        [Fact]
        public void TwoRoutes_RunsInterleaveByInstant()
        {
            var env = new CountingEnv();
            RouteStore.AddRoute(SingleStop(id: "route-a"));
            RouteStore.AddRoute(SingleStop(id: "route-b", anchor: 1100.0));
            var unitA = Unit();
            var unitB = Unit(anchor: 1100.0);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => r.Id == "route-a" ? unitA : unitB;
            InstallFakeDelivery(env);

            RouteOrchestrator.Tick(2100.0, env);

            var order = Rows(RouteEventType.RouteDispatched).Select(e => e.RouteId + "@" + e.RunUT.ToString("R", IC)).ToArray();
            Assert.Equal(new[]
            {
                "route-a@1150", "route-b@1250", "route-a@1450", "route-b@1550",
                "route-a@1750", "route-b@1850", "route-a@2050",
            }, order);
        }

        // catches: a linked round trip whose partner gate reads its partner's state from the
        // wrong moment under warp (logistics design 9, plan 4.6): every window is gated at
        // its own instant, so a pair whose dock phases are 100 s apart alternates A, B, A, B
        // in one big tick exactly as it does at 1 s ticks.
        [Fact]
        public void LinkedRoundTrip_OneBigTick_AlternatesAsAtOneSecondTicks()
        {
            string[] RunPair(bool oneBigTick)
            {
                RouteStore.ResetForTesting();
                RouteEventLog.ResetForTesting();
                RouteOrchestrator.FreezeCatchUpClockForTesting();
                var env = new CountingEnv();
                Route a = SingleStop(id: "route-a");
                Route b = SingleStop(id: "route-b");
                b.RecordedDockUT = 1250.0;
                a.LinkedRouteId = "route-b";
                b.LinkedRouteId = "route-a";
                a.DispatchPriority = 0;
                b.DispatchPriority = 1;
                RouteStore.AddRoute(a);
                RouteStore.AddRoute(b);
                InstallUnit(Unit());
                InstallFakeDelivery(env);
                if (oneBigTick)
                    RouteOrchestrator.Tick(2200.0, env);
                else
                    for (double ut = 1001.0; ut <= 2200.0; ut += 1.0)
                        RouteOrchestrator.Tick(ut, env);
                Assert.Equal(4, Live("route-a").CompletedCycles);
                Assert.Equal(4, Live("route-b").CompletedCycles);
                return Rows(RouteEventType.RouteDispatched)
                    .OrderBy(e => e.HistoryUT)
                    .Select(e => e.RouteId + "@" + e.HistoryUT.ToString("R", IC))
                    .ToArray();
            }

            string[] slow = RunPair(oneBigTick: false);
            string[] fast = RunPair(oneBigTick: true);
            Assert.Equal(new[]
            {
                "route-a@1150", "route-b@1250", "route-a@1450", "route-b@1550",
                "route-a@1750", "route-b@1850", "route-a@2050", "route-b@2150",
            }, fast);
            Assert.Equal(slow, fast);
        }

        // catches: a run of a warp whose cargo is booked at the tick instead of at the run's own
        // instant (ruling A2 at warp), a run lost or moved by folding, and a warp that never folds.
        // The same 40 runs flown one second at a time and by warp ticks of 3.3 runs each write the
        // same rows at the same instants; only the ticks that wrote them differ.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Warp_EveryRunsCargoLandsAtItsInstant_AsAtNormalSpeed(bool twoStops)
        {
            string[] Fly(double step, double clockRate)
            {
                RouteStore.ResetForTesting();
                RouteEventLog.ResetForTesting();
                RouteOrchestrator.FreezeCatchUpClockForTesting();
                RouteOrchestrator.SetClockRate(clockRate);
                var env = new CountingEnv();
                RouteStore.AddRoute(twoStops ? TwoStop(-1, -1, -1) : SingleStop(ksc: false));
                InstallUnit(Unit());
                if (twoStops)
                    InstallRowEmitter();
                else
                    InstallFakeDelivery(env);
                double end = DockInstant(39) + 60.0;
                for (double ut = 1000.0 + step; ut < end; ut += step)
                    RouteOrchestrator.Tick(ut, env);
                RouteOrchestrator.Tick(end, env);
                Assert.Equal(40, RouteStore.CommittedRoutes.Single().CompletedCycles);
                return RouteEventLog.Events
                    .Select(e => e.Type + " " + e.RouteCycleId + " stop=" + e.RouteStopIndex + "@" + e.RunUT.ToString("F3", IC))
                    .ToArray();
            }

            string[] slow = Fly(1.0, 1.0);
            Assert.DoesNotContain(RouteEventLog.StoredRows, e => e.RunTable != null);
            string[] fast = Fly(1000.0, 50000.0);
            Assert.True(RouteEventLog.StoredRows.Count < 8, "stored rows " + RouteEventLog.StoredRows.Count);
            Assert.Equal(slow, fast);
            Assert.Contains("RouteCargoDelivered cycle-17 stop=0@"
                + (twoStops ? 1100.0 + 17 * Cadence : DockInstant(17)).ToString("F3", IC), fast);
        }

        // catches: the runs of a Parsek time jump (1x clock, one big backlog) kept as rows of
        // their own, and the next run at 1x still counted to the jump's catch-up.
        [Fact]
        public void TimeJumpAndTheRunsAfterIt_FoldOnlyTheJump()
        {
            var env = new CountingEnv();
            RouteStore.AddRoute(SingleStop(ksc: false));
            InstallUnit(Unit());
            InstallFakeDelivery(env);
            RouteOrchestrator.Tick(1001.0, env);
            RouteOrchestrator.NoteTimeJump("forward", 1001.0, DockInstant(19) + 1.0);
            RouteOrchestrator.Tick(DockInstant(19) + 1.0, env);
            Assert.Equal(20, Assert.Single(RouteEventLog.StoredRows).RunTable.RunCount);

            RouteOrchestrator.Tick(DockInstant(19) + 2.0, env);
            RouteOrchestrator.Tick(DockInstant(20) + 0.5, env);
            Assert.Equal(20, RouteEventLog.StoredRows[0].RunTable.RunCount);
            Assert.All(RouteEventLog.StoredRows.Skip(1), e => Assert.True(double.IsNaN(e.CatchUpUT)));
            Assert.Equal(21, Rows(RouteEventType.RouteCargoDelivered).Count);
        }

        // ==================================================================
        // The budget and the carry-over
        // ==================================================================

        // catches: a tick flying more than its budget (a frame stall under a long backlog), or
        // a carried window lost or flown twice. 65 owed windows: 64 now, the 65th on the next
        // tick (the scenario ticks every Update while the backlog is open); the same totals
        // as flying them one tick each.
        [Fact]
        public void SixtyFiveOwed_SixtyFourNow_OneNextTick()
        {
            var env = new CountingEnv();
            RouteStore.AddRoute(SingleStop());
            InstallUnit(Unit());
            InstallFakeDelivery(env);
            double ut = DockInstant(64) + 1.0;

            RouteOrchestrator.Tick(ut, env);
            Route r = Live("route-warp");
            Assert.Equal(64, r.CompletedCycles);
            Assert.Equal(63L, r.LastObservedLoopCycleIndex);
            Assert.True(RouteOrchestrator.HasOpenCatchUpBacklog);
            Assert.Equal(0.0, RouteOrchestrator.CurrentTickIntervalSec);
            Assert.Contains(logLines, l => l.Contains("Route catch-up: flew 64 window(s)")
                && l.Contains("carried=1") && l.Contains("budget=hit"));

            RouteOrchestrator.Tick(ut, env);
            Assert.Equal(65, r.CompletedCycles);
            Assert.Equal(64L, r.LastObservedLoopCycleIndex);
            Assert.False(RouteOrchestrator.HasOpenCatchUpBacklog);
            Assert.Equal(RouteOrchestrator.TickIntervalSec, RouteOrchestrator.CurrentTickIntervalSec);
            Assert.Equal(65, Rows(RouteEventType.RouteCargoDelivered).Select(e => e.RouteCycleId).Distinct().Count());
            Assert.Equal(DockInstant(64), Rows(RouteEventType.RouteCargoDelivered).Last().RunUT, 6);
        }

        // catches: a backlog that does not survive a save and load (the cursors lag, nothing
        // else is stored): 64 flown, the routes saved and loaded back, the next tick flies the
        // 65th, and no run is flown twice.
        [Fact]
        public void ReloadMidBacklog_ContinuesTheSameBacklog()
        {
            var env = new CountingEnv();
            RouteStore.AddRoute(SingleStop());
            InstallUnit(Unit());
            InstallFakeDelivery(env);
            double ut = DockInstant(64) + 1.0;
            RouteOrchestrator.Tick(ut, env);
            Assert.True(RouteOrchestrator.HasOpenCatchUpBacklog);

            ConfigNode saved = SaveRoutes();
            RouteStore.LoadRoutesFrom(saved);
            Assert.False(RouteOrchestrator.HasOpenCatchUpBacklog); // recomputed, not stored
            Assert.Equal(63L, Live("route-warp").LastObservedLoopCycleIndex);

            RouteOrchestrator.Tick(ut, env);
            Route r = Live("route-warp");
            Assert.Equal(65, r.CompletedCycles);
            Assert.Equal(64L, r.LastObservedLoopCycleIndex);
            Assert.Equal(65, Rows(RouteEventType.RouteDispatched)
                .Select(e => e.RouteCycleId).Distinct().Count());
        }

        // catches (plan 4.6): a run flown after a save and kept again after a load back to that
        // save, or lost. A tick at 1149 owes nothing, a save at 1149.5, the tick at 1150.5
        // flies the run whose instant (1150) is before the save but whose rows are written
        // after it; the load back to the save retires those rows and restores the cursor, and
        // the next tick flies the run again: delivered exactly once in the log.
        [Fact]
        public void SaveBetweenTicks_LoadBack_DeliveredExactlyOnce()
        {
            var env = new CountingEnv();
            RouteStore.AddRoute(SingleStop());
            InstallUnit(Unit());
            InstallFakeDelivery(env);

            RouteOrchestrator.Tick(1149.0, env);
            List<Route> savedRoutes = RouteStore.CommittedRoutes.Select(CopyOf).ToList();
            RouteOrchestrator.Tick(1150.5, env);
            Assert.Single(Rows(RouteEventType.RouteCargoDelivered));

            RouteLoadReconcile.ReconcileAtInSessionLoad(LoadKind.DiscardReFly, 1149.5, 1149.5, savedRoutes);
            Assert.Empty(Rows(RouteEventType.RouteCargoDelivered));

            RouteOrchestrator.Tick(1150.5, env);
            var delivered = Rows(RouteEventType.RouteCargoDelivered);
            Assert.Single(delivered);
            Assert.Equal(1150.0, delivered[0].RunUT, 6);
            Assert.Equal(1, Live("route-warp").CompletedCycles);
        }

        // The same with 65 owed windows and the save between the 64th and the 65th: the load
        // back keeps the 64 (written before the save) and the next tick flies the 65th once.
        [Fact]
        public void SaveBetweenTheBudgetsTicks_LoadBack_EveryRunOnce()
        {
            var env = new CountingEnv();
            RouteStore.AddRoute(SingleStop());
            InstallUnit(Unit());
            InstallFakeDelivery(env);
            double ut = DockInstant(64) + 1.0;

            RouteOrchestrator.Tick(ut, env);
            List<Route> savedRoutes = RouteStore.CommittedRoutes.Select(CopyOf).ToList();
            RouteOrchestrator.Tick(ut + 0.5, env);
            Assert.Equal(65, Rows(RouteEventType.RouteCargoDelivered).Count);

            RouteLoadReconcile.ReconcileAtInSessionLoad(LoadKind.DiscardReFly, ut + 0.25, ut + 0.25, savedRoutes);
            Assert.Equal(64, Rows(RouteEventType.RouteCargoDelivered).Count);

            RouteOrchestrator.Tick(ut + 0.5, env);
            var delivered = Rows(RouteEventType.RouteCargoDelivered);
            Assert.Equal(65, delivered.Count);
            Assert.Equal(65, delivered.Select(e => e.RouteCycleId).Distinct().Count());
            Assert.Equal(65, Live("route-warp").CompletedCycles);
        }

        private static Route CopyOf(Route route)
        {
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            return Route.DeserializeFrom(node);
        }

        // catches (R7): a Parsek time jump draining over many frames at the ordinary budget.
        // After NoteTimeJump the next tick flies 200 owed windows at once under the raised
        // budget and closes the drain.
        [Fact]
        public void TimeJump_DrainsUnderTheRaisedBudget()
        {
            var env = new CountingEnv();
            RouteStore.AddRoute(SingleStop());
            InstallUnit(Unit());
            InstallFakeDelivery(env);
            RouteOrchestrator.Tick(1000.0, env);

            double to = DockInstant(199) + 1.0;
            RouteOrchestrator.NoteTimeJump("forward", 1000.0, to);
            Assert.True(RouteOrchestrator.HasOpenCatchUpBacklog);
            RouteOrchestrator.Tick(to, env);

            Assert.Equal(200, Live("route-warp").CompletedCycles);
            Assert.False(RouteOrchestrator.HasOpenCatchUpBacklog);
            Assert.Contains(logLines, l => l.Contains("Route catch-up: time jump forward"));
            Assert.Contains(logLines, l => l.Contains("Route catch-up: flew 200 window(s)") && l.Contains("jump=1"));
            Assert.Contains(logLines, l => l.Contains("time jump backlog drained"));
        }

        // A station a saved flight holds until ReturnUT, real in the world only from the tick on that
        // put it back (InWorld): what a run finds now, and what stood there at its own time.
        private sealed class ReturningStationEnv : IRouteRuntimeEnvironment, IRouteShipAwayProbe
        {
            internal double ReturnUT;
            internal bool InWorld
            {
                get { return inWorld; }
                set
                {
                    if (value && !inWorld)
                        RouteEndpointChainHold.NoteReturnedAt(OnlyPid == 0u ? 42u : OnlyPid, ReturnUT);
                    inWorld = value;
                }
            }
            private bool inWorld;
            internal Func<Route, bool> OriginFull;
            internal uint OnlyPid; // the other ends always stand; 0: every end is the station
            private bool IsStation(RouteEndpoint endpoint) => OnlyPid == 0u || endpoint.VesselPersistentId == OnlyPid;
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason)
            {
                bool there = InWorld || !IsStation(endpoint);
                reason = there ? string.Empty : RouteEndpointChainHold.FormatReason(double.NaN);
                return there;
            }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
            {
                vessel = null;
                return TryResolveEndpoint(endpoint, out reason);
            }
            public bool WasAwayAt(RouteEndpoint endpoint, double runUT, bool found, out string reason)
            {
                bool away = IsStation(endpoint) && runUT < ReturnUT;
                reason = RouteEndpointChainHold.FormatReason(away ? ReturnUT : double.NaN);
                return away || (!found && IsStation(endpoint));
            }
            public bool CameBackSince(RouteEndpoint endpoint, int seenReturns, out double returnUT)
            {
                returnUT = ReturnUT;
                return InWorld && IsStation(endpoint) && RouteEndpointChainHold.ReturnCount > seenReturns;
            }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall)
            {
                lackingResource = string.Empty;
                shortfall = 0.0;
                return OriginFull == null || OriginFull(route);
            }
            public bool DestinationHasCapacity(Route route, out string fullResource) { fullResource = string.Empty; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // catches: a later stop of a run under way is not checked again before it moves cargo, so a
        // stop flown late took cargo from a ship that was a replay at the stop's own time.
        [Fact]
        public void LaterStopFlownLate_TakesNothingFromAShipThatWasAwayThen()
        {
            var env = new ReturningStationEnv { ReturnUT = 2000.0, InWorld = true };
            var stop = new RouteEndpoint { VesselPersistentId = 7u };
            var ore = new Dictionary<string, double> { ["Ore"] = 5.0 };
            var parts = new List<InventoryPayloadItem> { new InventoryPayloadItem { PartName = "evaRepairKit", Quantity = 1 } };
            int Away() => logLines.Count(l => l.Contains("unresolved at debit (reason=endpoint-chain-ghosted:2000)"));

            // In the world now and back since before the stop: only the missing live vessel of a unit test stops it.
            RouteEventLog.BeginRunStamp("r", 2100.0);
            Assert.True(RouteEndpointChainHold.ResolveVesselAtRun(env, stop, "r", out _, out _));
            RouteOrchestrator.ApplyPickupDebit(stop, ore, env, "r");
            RouteOrchestrator.ApplyInventoryPickupDebit(stop, parts, env, "r");
            Assert.Equal(0, Away());

            RouteEventLog.BeginRunStamp("r", 1500.0);
            Assert.False(RouteEndpointChainHold.ResolveVesselAtRun(env, stop, "r", out _, out string reason));
            Assert.Equal("endpoint-chain-ghosted:2000", reason);
            Assert.True(RouteOrchestrator.ApplyPickupDebit(stop, ore, env, "r").Unresolved);
            Assert.True(RouteOrchestrator.ApplyInventoryPickupDebit(stop, parts, env, "r").Unresolved);
            Assert.Equal(2, Away());

            // Another route's run, or none under way, is checked by now.
            Assert.True(RouteEndpointChainHold.ResolveVesselAtRun(env, stop, "other", out _, out _));
            RouteEventLog.EndRunStamp();
            Assert.True(RouteEndpointChainHold.ResolveVesselAtRun(env, stop, "r", out _, out _));
        }

        // catches (lane RSC-20): a run that fell due while the station was still a replay delivered
        // after all, because the tick's budget ended after the run before it and the station was real
        // by the next frame. Runs 0 to 2 come before the station is back, 3 and 4 after it: with one run a
        // tick the answer is the same wherever the station turns up between them.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void StationBackBetweenTwoCarriedRuns_EachRunIsCheckedAtItsOwnTime(int ticksBeforeTheStationIsReal)
        {
            var env = new ReturningStationEnv { ReturnUT = DockInstant(2) + 10.0 };
            RouteStore.AddRoute(SingleStop(ksc: false));
            InstallUnit(Unit());
            InstallFakeDelivery(null);
            RouteOrchestrator.CatchUpElapsedMsForTesting = () => 1000.0; // every run spends the whole budget
            double ut = DockInstant(4) + 1.0;

            for (int tick = 0; tick < 5; tick++)
            {
                env.InWorld = tick >= ticksBeforeTheStationIsReal;
                RouteOrchestrator.Tick(ut, env);
                Assert.Equal((long)tick, Live("route-warp").LastObservedLoopCycleIndex);
            }

            Assert.Equal(new[] { DockInstant(3), DockInstant(4) },
                Rows(RouteEventType.RouteCargoDelivered).Select(e => e.RunUT).ToArray());
            Assert.Equal(3, Live("route-warp").SkippedCycles);
            RouteEvent held = Assert.Single(Rows(RouteEventType.RouteHeld));
            Assert.Equal("stop-0-" + RouteEndpointChainHold.FormatReason(env.ReturnUT), held.RouteEndpointReason);
        }

        // catches: runs lost in a time warp in flight. The station is back from run 2 on, but stands in the
        // world only when the warp ends, after run 5: at normal speed runs 3 to 5 would have delivered.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StationBackInsideAWarp_TheRunsAfterItsReturnWaitForIt(bool byJump)
        {
            var env = new ReturningStationEnv { ReturnUT = DockInstant(2) + 10.0 };
            RouteStore.AddRoute(SingleStop(ksc: false));
            InstallUnit(Unit());
            InstallFakeDelivery(null);
            RouteOrchestrator.Tick(DockInstant(0) - 1.0, env);

            if (byJump)
                RouteOrchestrator.NoteTimeJump("test", DockInstant(0) - 1.0, DockInstant(5) + 1.0);
            else
                RouteOrchestrator.SetClockRate(1000.0);
            for (long run = byJump ? 5 : 2; run <= 5; run++)
                RouteOrchestrator.Tick(DockInstant(run) + 1.0, env);
            Assert.Equal(2L, Live("route-warp").LastObservedLoopCycleIndex);
            Assert.True(RouteOrchestrator.HasOpenCatchUpBacklog);
            Assert.Empty(Rows(RouteEventType.RouteCargoDelivered));

            RouteOrchestrator.SetClockRate(1.0);
            RouteOrchestrator.Tick(DockInstant(5) + 2.0, env);
            Assert.Equal(2L, Live("route-warp").LastObservedLoopCycleIndex);
            env.InWorld = true;
            RouteOrchestrator.Tick(DockInstant(5) + 2.1, env);

            Assert.Equal(new[] { DockInstant(3), DockInstant(4), DockInstant(5) },
                Rows(RouteEventType.RouteCargoDelivered).Select(e => e.RunUT).ToArray());
            Assert.Equal(3, Live("route-warp").SkippedCycles);
            Assert.False(RouteOrchestrator.HasOpenCatchUpBacklog);
        }

        // catches: a return that stays blocked keeping its runs owed for good. At normal speed they are held,
        // so they are after a warp too, once the ship had its time to come back.
        [Fact]
        public void ReturnThatStaysBlocked_HoldsItsRunsAfterTheGrace()
        {
            var env = new ReturningStationEnv { ReturnUT = DockInstant(0) - 10.0 };
            RouteStore.AddRoute(SingleStop(ksc: false));
            InstallUnit(Unit());
            InstallFakeDelivery(null);
            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(DockInstant(1) + 1.0, env);
            RouteOrchestrator.SetClockRate(1.0);

            // The warp's last step can be longer than the grace: it counts from the first tick at normal speed.
            double normal = DockInstant(1) + 41.0;
            RouteOrchestrator.Tick(normal, env);
            RouteOrchestrator.Tick(normal + RouteOrchestrator.ReturnWaitGraceSeconds, env);
            Assert.Equal(-1L, Live("route-warp").LastObservedLoopCycleIndex);
            RouteOrchestrator.Tick(normal + 0.1 + RouteOrchestrator.ReturnWaitGraceSeconds, env);
            Assert.Equal(1L, Live("route-warp").LastObservedLoopCycleIndex);
            Assert.Equal(2, Live("route-warp").SkippedCycles);
            Assert.False(RouteOrchestrator.HasOpenCatchUpBacklog);

            // At normal speed nothing waits.
            RouteOrchestrator.Tick(DockInstant(2) + 1.0, env);
            Assert.Equal(2L, Live("route-warp").LastObservedLoopCycleIndex);
        }

        // catches: a waiting route holding up every other one, or a route that shares a ship or its turn with
        // it running ahead of it and reading tanks the waiting run has not emptied or filled.
        [Fact]
        public void RouteThatSharesNothing_GoesOnWhileAnotherWaits()
        {
            var env = new ReturningStationEnv { ReturnUT = DockInstant(0) - 10.0, OnlyPid = 42u };
            Route waits = SingleStop("a-waits", ksc: false);
            Route sharesOrigin = SingleStop("b-shares", ksc: false);
            sharesOrigin.Stops[0].Endpoint = new RouteEndpoint { VesselPersistentId = 43u };
            Route free = SingleStop("c-free", ksc: false);
            free.Origin = new RouteEndpoint { VesselPersistentId = 78u, RootPartUId = 2u };
            free.Stops[0].Endpoint = new RouteEndpoint { VesselPersistentId = 44u };
            Route linked = SingleStop("d-linked");
            linked.Stops[0].Endpoint = new RouteEndpoint { VesselPersistentId = 45u };
            linked.LinkedRouteId = "a-waits";
            foreach (Route route in new[] { waits, sharesOrigin, free, linked })
                RouteStore.AddRoute(route);
            InstallUnit(Unit());
            InstallFakeDelivery(null);

            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(DockInstant(1) + 1.0, env);
            Assert.Equal(2, Rows(RouteEventType.RouteCargoDelivered).Count);
            Assert.Equal(2, Rows(RouteEventType.RouteCargoDelivered, "c-free").Count);
            Assert.Empty(Rows(RouteEventType.RouteHeld));

            env.InWorld = true;
            RouteOrchestrator.Tick(DockInstant(1) + 2.0, env);
            Assert.Equal(2, Rows(RouteEventType.RouteCargoDelivered, "a-waits").Count);
            Assert.Equal(2, Rows(RouteEventType.RouteCargoDelivered, "b-shares").Count);
            Assert.NotEmpty(Rows(RouteEventType.RouteCargoDelivered, "d-linked"));
        }

        // catches: the launch of a route that shares a ship with a waiting one judged before the waiting run has
        // flown: its ship stays home for cargo that run brings, and its own run is lost.
        [Fact]
        public void LaunchAfterAWaitingRun_IsJudgedByWhatThatRunLeaves()
        {
            var env = new ReturningStationEnv { ReturnUT = DockInstant(0) - 10.0, OnlyPid = 42u };
            env.OriginFull = route => route.Id != "b-later"
                || Rows(RouteEventType.RouteCargoDelivered, "a-waits").Count > 0;
            Route later = SingleStop("b-later", ksc: false, anchor: 1200.0);
            later.Stops[0].Endpoint = new RouteEndpoint { VesselPersistentId = 43u };
            RouteStore.AddRoute(SingleStop("a-waits", ksc: false));
            RouteStore.AddRoute(later);
            RouteOrchestrator.LoopUnitResolverForTesting = (route, ut) => Unit(route.Id == "b-later" ? 1200.0 : 1000.0);
            InstallFakeDelivery(null);
            RouteOrchestrator.Tick(1100.0, env);

            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(1400.0, env);
            Assert.Null(Live("b-later").HeldLaunches);
            env.InWorld = true;
            RouteOrchestrator.Tick(1401.0, env);

            Assert.Equal(new[] { 1350.0 },
                Rows(RouteEventType.RouteCargoDelivered, "b-later").Select(e => e.RunUT).ToArray());
            Assert.Empty(Rows(RouteEventType.RouteHeld));
        }

        private static GhostPlaybackLogic.LoopUnit ListedUnit(double floorUT, double spanUT = double.NaN)
        {
            spanUT = double.IsNaN(spanUT) ? floorUT : spanUT;
            var schedule = new MissionRelaunchSchedule(floorUT, 700.0, null, null, floorUT: floorUT, lookaheadMultiples: 100);
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: spanUT, spanEndUT: spanUT + Cadence,
                cadenceSeconds: 700.0, phaseAnchorUT: schedule.FirstLaunchUT,
                overlapCadenceSeconds: 700.0, memberWindows: null, relaunchSchedule: schedule);
        }

        private static double[] ListedDocks(GhostPlaybackLogic.LoopUnit unit, double afterUT, double untilUT) =>
            Enumerable.Range(0, 20).Select(k => unit.Launches.LaunchUT(k) + 150.0)
                .Where(ut => ut > afterUT && ut <= untilUT).Select(ut => Math.Round(ut, 2)).ToArray();

        private double[] Delivered(string id) =>
            Rows(RouteEventType.RouteCargoDelivered, id).Select(e => Math.Round(e.RunUT, 2)).ToArray();

        // catches: a station in orbit gives its route the launch list back when it returns, and the cursors were
        // moved onto that list as of now: every waiting run but the newest was dropped. returnCycle 1: the list
        // begins after the return. jump: the station stands before the routes look for the first time.
        [Theory]
        [InlineData(3, false)]
        [InlineData(1, false)]
        [InlineData(3, true)]
        [InlineData(1, true)]
        public void StationThatGivesTheRouteItsLaunchListBack_OwesEveryLaunchSinceItsReturn(int returnCycle, bool jump)
        {
            var env = new ReturningStationEnv { ReturnUT = DockInstant(returnCycle) + 10.0 };
            GhostPlaybackLogic.LoopUnit listed = ListedUnit(1000.0);
            RouteStore.AddRoute(SingleStop(ksc: false));
            RouteOrchestrator.LoopUnitResolverForTesting = (route, ut) => env.InWorld ? listed : Unit();
            InstallFakeDelivery(null);
            RouteOrchestrator.SetClockRate(1000.0);
            double end = listed.Launches.LaunchUT(3) + 200.0;
            for (double ut = DockInstant(0) - 1.0; ut < (jump ? env.ReturnUT : end); ut += 250.0)
                RouteOrchestrator.Tick(ut, env);
            Assert.Empty(Rows(RouteEventType.RouteCargoDelivered));

            env.InWorld = true;
            RouteOrchestrator.Tick(end, env);
            RouteOrchestrator.Tick(end + 1.0, env);

            double[] docks = ListedDocks(listed, env.ReturnUT, end);
            Assert.Equal(returnCycle == 3 ? 3 : 4, docks.Length);
            Assert.Equal(docks, Delivered("route-warp"));
        }

        // catches: a warp that ends before the route's next plain run is due: nothing of it had waited, so the launch
        // flown since the return was taken for one before it. The same at normal speed, one step late.
        [Theory]
        [InlineData(1000.0)]
        [InlineData(1.0)]
        public void WarpThatEndsBeforeTheNextRunIsDue_OwesTheLaunchSinceTheReturn(double rate)
        {
            var env = new ReturningStationEnv { ReturnUT = 2060.0 };
            GhostPlaybackLogic.LoopUnit listed = ListedUnit(1300.0, spanUT: 1000.0);
            RouteStore.AddRoute(SingleStop(ksc: false));
            RouteOrchestrator.LoopUnitResolverForTesting = (route, ut) => env.InWorld ? listed : Unit();
            InstallFakeDelivery(null);
            RouteOrchestrator.SetClockRate(rate);
            double real = rate > 1.0 ? 2340.0 : 2061.0, step = rate > 1.0 ? 40.0 : 1.0;
            for (double ut = 1149.0; ut < real; ut += step)
                RouteOrchestrator.Tick(ut, env);

            env.InWorld = true;
            for (double ut = real; ut < 2345.0; ut += step)
                RouteOrchestrator.Tick(ut, env);

            Assert.Equal(2150.0, listed.Launches.LaunchUT(0) + 150.0, 3);
            Assert.Equal(new[] { 2150.0 }, Delivered("route-warp"));
        }

        // catches: a return that was blocked for long at normal speed and comes at last: the runs held meanwhile were
        // used up and are not owed again by the new launch list.
        [Fact]
        public void ReturnBlockedAtNormalSpeed_OwesNothingThatWasHeldMeanwhile()
        {
            var env = new ReturningStationEnv { ReturnUT = 1060.0 };
            GhostPlaybackLogic.LoopUnit listed = ListedUnit(1000.0);
            RouteStore.AddRoute(SingleStop(ksc: false));
            RouteOrchestrator.LoopUnitResolverForTesting = (route, ut) => env.InWorld ? listed : Unit();
            InstallFakeDelivery(null);
            double back = listed.Launches.LaunchUT(3) + 200.0;
            for (double ut = 1001.0; ut < back; ut += 1.0)
                RouteOrchestrator.Tick(ut, env);
            env.InWorld = true;
            for (double ut = back; ut < back + 700.0; ut += 1.0)
                RouteOrchestrator.Tick(ut, env);
            Assert.Equal(ListedDocks(listed, back, back + 700.0), Delivered("route-warp"));
        }

        // catches: the second route to the same station, whose next event is a launch: it waited for the first one
        // without noting the return, and its own runs were dropped with its old clock.
        [Fact]
        public void SecondRouteToTheReturningStation_OwesItsLaunchesToo()
        {
            var env = new ReturningStationEnv { ReturnUT = 2300.0 };
            GhostPlaybackLogic.LoopUnit listedA = ListedUnit(1000.0), listedB = ListedUnit(1160.0);
            RouteStore.AddRoute(SingleStop("a-first", ksc: false));
            RouteStore.AddRoute(SingleStop("b-second", ksc: false, anchor: 1160.0));
            RouteOrchestrator.LoopUnitResolverForTesting = (route, ut) => route.Id == "a-first"
                ? (env.InWorld ? listedA : Unit()) : (env.InWorld ? listedB : Unit(1160.0));
            InstallFakeDelivery(null);
            RouteOrchestrator.SetClockRate(1000.0);
            for (double ut = 1149.0; ut < 4160.0; ut += 250.0)
                RouteOrchestrator.Tick(ut, env);
            Assert.Empty(Rows(RouteEventType.RouteCargoDelivered));

            env.InWorld = true;
            RouteOrchestrator.Tick(4160.0, env);

            Assert.Equal(ListedDocks(listedA, env.ReturnUT, 4160.0), Delivered("a-first"));
            Assert.Equal(ListedDocks(listedB, env.ReturnUT, 4160.0), Delivered("b-second"));
            Assert.Equal(3, Delivered("b-second").Length);
        }

        // catches: a jump path that sets the clock without telling the routes (Warp to Real did), so its
        // runs drain under the ordinary budget, over frames in which the player already acts.
        [Fact]
        public void EveryTimeJump_TellsTheRoutes()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(dir, "TimeJumpManager.cs"))
                + SourceScanText.ReadCode(System.IO.Path.Combine(dir, "TimeJumpManager.Placement.cs"));
            string[] kinds = { "epoch-shift", "forward", "placement" };
            Assert.Equal(kinds.Length, code.Split(new[] { "ConverterJumpPolicy.Apply(" }, StringSplitOptions.None).Length - 1);
            foreach (string kind in kinds)
                Assert.Contains("RouteOrchestrator.NoteTimeJump(\"" + kind + "\"", code);
        }

        // ==================================================================
        // Resets: what is owed after them
        // ==================================================================

        // catches: Activate owing the time before the press, or a warp after it collapsing.
        // Activate at A (anchor = A), a tick at A + 1, one tick at A + 10 periods: ten runs.
        [Fact]
        public void Activate_ThenOneTickTenPeriodsLater_TenRuns()
        {
            const double A = 5000.0;
            var env = new CountingEnv();
            Route route = SingleStop(cursor: 30, status: RouteStatus.Paused, anchor: A);
            RouteStore.AddRoute(route);
            InstallUnit(Unit(anchor: A));
            InstallFakeDelivery(env);

            Assert.True(RouteOrchestrator.TryActivate(route, A));
            RouteOrchestrator.Tick(A + 1.0, env);
            Assert.Equal(0, route.CompletedCycles);
            RouteOrchestrator.Tick(A + 10 * Cadence + 1.0, env);

            Assert.Equal(10, route.CompletedCycles);
            Assert.Equal(9L, route.LastObservedLoopCycleIndex);
        }

        // catches: a kind-2 reset (cadence change, rewind reset: cursors -1 on the kept anchor)
        // read as a backlog from the anchor. The seed owes only the newest passed run.
        [Theory]
        [InlineData("cadence-change")]
        [InlineData("rewind-reset")]
        public void KindTwoReset_OwesNoBacklog(string reason)
        {
            var env = new CountingEnv();
            Route route = SingleStop(cursor: -1);
            RouteOrchestrator.MarkCursorSeedPending(route, reason);
            RouteStore.AddRoute(route);
            InstallUnit(Unit());
            InstallFakeDelivery(env);

            RouteOrchestrator.Tick(DockInstant(20) + 10.0, env);

            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(20L, route.LastObservedLoopCycleIndex);
            Assert.False(route.CursorSeedPending);
            Assert.Equal(DockInstant(20), Rows(RouteEventType.RouteCargoDelivered).Single().RunUT, 6);
        }

        // catches: a long stretch with no loop unit (N periods) read as a backlog when the unit
        // comes back: past the grace the route asks for a seed and owes the newest run only.
        [Fact]
        public void NoLoopUnitForManyPeriods_OwesNoBacklog()
        {
            var env = new CountingEnv();
            Route route = SingleStop(cursor: 2);
            RouteStore.AddRoute(route);
            InstallFakeDelivery(env);
            GhostPlaybackLogic.LoopUnit? unit = null;
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;

            RouteOrchestrator.Tick(2000.0, env);
            RouteOrchestrator.Tick(2000.0 + RouteOrchestrator.NoLoopUnitSeedGraceSeconds + 1.0, env);
            Assert.True(route.CursorSeedPending);

            unit = Unit();
            RouteOrchestrator.Tick(DockInstant(30) + 10.0, env);

            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(30L, route.LastObservedLoopCycleIndex);
        }

        // catches (open point "no unit after a load"): a frame with no unit right after a load
        // dropping the backlog the save carried. The unit is missing for two frames, then back:
        // every owed run is flown.
        [Fact]
        public void NoLoopUnitForAFrameAfterALoad_KeepsTheBacklog()
        {
            var env = new CountingEnv();
            Route route = SingleStop(cursor: 2);
            RouteOrchestrator.StampCursorClock(route, Unit()); // saved by this build: stamped
            RouteStore.AddRoute(route);
            InstallFakeDelivery(env);
            GhostPlaybackLogic.LoopUnit? unit = null;
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            double ut0 = DockInstant(12) + 10.0;

            RouteOrchestrator.Tick(ut0, env);
            RouteOrchestrator.Tick(ut0 + 0.02, env);
            Assert.False(route.CursorSeedPending);
            unit = Unit();
            RouteOrchestrator.Tick(ut0 + 0.04, env);

            Assert.Equal(10, route.CompletedCycles); // cycles 3..12
            Assert.Equal(12L, route.LastObservedLoopCycleIndex);
        }

        // catches (open point 5): a save written by the step 2a build carrying a long-standing
        // flag over cursors that are current. The seed never lowers a cursor and the run at the
        // next dock is owed as usual: nothing due is dropped.
        [Fact]
        public void FlagFromA2aSave_OverCurrentCursors_DropsNothing()
        {
            var env = new CountingEnv();
            Route stored = SingleStop(cursor: 7);
            stored.CursorSeedPending = true;
            Route route = CopyOf(stored);
            Assert.True(route.CursorSeedPending);
            RouteStore.AddRoute(route);
            InstallUnit(Unit());
            InstallFakeDelivery(env);

            RouteOrchestrator.Tick(DockInstant(7) + 100.0, env); // cycle 8's dock still ahead
            Assert.False(route.CursorSeedPending);
            Assert.Equal(7L, route.LastObservedLoopCycleIndex);
            Assert.Equal(0, route.CompletedCycles);

            RouteOrchestrator.Tick(DockInstant(8) + 1.0, env);
            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(8L, route.LastObservedLoopCycleIndex);
        }

        // The same flag over cursors one run behind (a 2a save cannot lag more: the 2a tick
        // still fired the newest run of every warp): the seed keeps the owed run.
        [Fact]
        public void FlagFromA2aSave_OverCursorsOneRunBehind_KeepsThatRun()
        {
            var env = new CountingEnv();
            Route route = SingleStop(cursor: 6);
            route.CursorSeedPending = true;
            RouteStore.AddRoute(route);
            InstallUnit(Unit());
            InstallFakeDelivery(env);

            RouteOrchestrator.Tick(DockInstant(7) + 10.0, env);

            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(7L, route.LastObservedLoopCycleIndex);
        }

        // ==================================================================
        // A run under way and the seed (open points 1 and 2)
        // ==================================================================

        // A multi-stop route whose cycle 4 was dispatched and fired at stop A, stop B still to
        // fire (cycle id cycle-0 since no cycle was counted yet in this fixture).
        private Route RunUnderWay(RouteStatus status)
        {
            Route route = TwoStop(cursorA: 4, cursorB: 3, observed: 3, status: status);
            RouteEventLog.Add(new RouteEvent
            {
                Type = RouteEventType.RouteDispatched, UT = 2300.0, RouteId = route.Id,
                RouteCycleId = "cycle-0", RouteStopIndex = 0, Sequence = 0,
            });
            return route;
        }

        // catches (open point 1): RevalidateSources restoring a running status with the seed
        // flag set over a run under way: the seed must not raise stop B past the debited
        // cycle. The tick flies cycle 4's stop B window first (no second dispatch), then
        // applies the seed, which owes the newest cycle only.
        [Fact]
        public void SourceRecovered_WithARunUnderWay_FinishesTheRunThenSeeds()
        {
            Route route = RunUnderWay(RouteStatus.Active);
            Assert.True(RouteOrchestrator.IsLoopCycleUnderWay(route));
            RouteOrchestrator.MarkCursorSeedPending(route, "source-recovered");
            RouteStore.AddRoute(route);
            RouteOrchestrator.StampCursorClock(route, Unit()); // saved by this build: stamped
            InstallUnit(Unit());
            InstallRowEmitter();
            var env = new CountingEnv();

            // Cycle 20: A's dock (1100 + 6000 = 7100) passed, B's (7200) not.
            RouteOrchestrator.Tick(7150.0, env);

            var delivered = Rows(RouteEventType.RouteCargoDelivered);
            Assert.Equal("cycle-0", delivered[0].RouteCycleId);
            Assert.Equal(1, delivered[0].RouteStopIndex);
            Assert.Equal(2400.0, delivered[0].RunUT, 3); // cycle 4's stop B
            Assert.Equal(1, route.CompletedCycles);
            Assert.False(route.CursorSeedPending);
            // Seeded to cycle 19, then cycle 20's stop A flown under a new dispatch.
            Assert.Equal(new[] { "cycle-0", "cycle-1" },
                Rows(RouteEventType.RouteDispatched).Select(e => e.RouteCycleId).ToArray());
            Assert.Equal(20L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(19L, route.Stops[1].LastFiredCycleIndex);
            Assert.Contains(logLines, l => l.Contains("Route cursor seed:") && l.Contains("seeded at"));
        }

        // catches (open point 2): Send once on a route paused mid-run dropping the run under
        // way. Send once arms a one-shot over the run under way; the tick finishes that run
        // (stop B of cycle 4), which honors the arm: the route pauses with no new dispatch.
        [Fact]
        public void SendOnce_PausedMidRun_FinishesThatRunAndPauses()
        {
            Route route = RunUnderWay(RouteStatus.Paused);
            RouteStore.AddRoute(route);
            RouteOrchestrator.StampCursorClock(route, Unit()); // saved by this build: stamped
            InstallUnit(Unit());
            InstallRowEmitter();
            var env = new CountingEnv();

            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 7150.0));
            Assert.True(route.CursorSeedPending);
            RouteOrchestrator.Tick(7150.0, env);

            var delivered = Rows(RouteEventType.RouteCargoDelivered);
            Assert.Single(delivered);
            Assert.Equal("cycle-0", delivered[0].RouteCycleId);
            Assert.Equal(1, delivered[0].RouteStopIndex);
            Assert.Single(Rows(RouteEventType.RouteDispatched));
            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Contains(logLines, l => l.Contains("left ghost-driving"));
        }

        // catches (open point 3): the multi-stop Engage owing stop B's previous window alone
        // while the seed owes the cycle whole. Step 2b: the seed wins, in the same tick as the
        // Engage (no dispatch is logged, so no run is under way): every stop is raised to the
        // newest first-window cycle minus one and the next window owed is that cycle's stop A.
        [Fact]
        public void BasisEngage_MultiStop_TheSeedWins_TheCycleIsOwedWhole()
        {
            Route route = TwoStop(cursorA: 5000, cursorB: 5000, observed: 5000);
            RouteOrchestrator.ApplyWindowBasisTransition(
                route, RouteWindowBasis.ReaimWindows, loopUT: 1150.0, cycleIndex: 4, currentUT: 2350.0);
            Assert.Equal(3L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(2L, route.Stops[1].LastFiredCycleIndex);
            Assert.False(RouteOrchestrator.IsLoopCycleUnderWay(route));

            Assert.True(RouteOrchestrator.SeedPendingCursors(route, Unit(), 2350.0));

            Assert.Equal(3L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(3L, route.Stops[1].LastFiredCycleIndex);
            Assert.True(RouteOrchestrator.NextOwedWindow(route, Unit(), 2350.0, out OwedWindow next));
            Assert.Equal(4L, next.Cycle);
            Assert.Equal(0, next.StopIndex);
        }

        // ==================================================================
        // Pure pieces
        // ==================================================================

        // catches: a run counted as under way without its dispatch (an Engage's split
        // cursors), or a finished cycle still read as under way.
        [Fact]
        public void IsLoopCycleUnderWay_NeedsSplitStopsAndTheCyclesDispatch()
        {
            Route split = TwoStop(cursorA: 4, cursorB: 3, observed: 3);
            Assert.False(RouteOrchestrator.IsLoopCycleUnderWay(split)); // no dispatch logged
            RouteEventLog.Add(new RouteEvent
            {
                Type = RouteEventType.RouteDispatched, UT = 2300.0, RouteId = split.Id,
                RouteCycleId = "cycle-0", RouteStopIndex = 0, Sequence = 0,
            });
            Assert.True(RouteOrchestrator.IsLoopCycleUnderWay(split));
            Assert.False(RouteOrchestrator.IsLoopCycleUnderWay(TwoStop(4, 4, 4)));
            Assert.False(RouteOrchestrator.IsLoopCycleUnderWay(SingleStop(cursor: 3)));
            Route counted = TwoStop(cursorA: 4, cursorB: 3, observed: 3);
            counted.CompletedCycles = 1; // cycle-0 is done: its dispatch is not this cycle's
            Assert.False(RouteOrchestrator.IsLoopCycleUnderWay(counted));
        }

        [Fact]
        public void IsMultiStopCycleComplete_IgnoresAStopOutsideTheSpan()
        {
            Route route = TwoStop(cursorA: 4, cursorB: 3, observed: 3);
            Assert.False(RouteOrchestrator.IsMultiStopCycleComplete(Unit(), route, 4));
            route.Stops[1].RecordedDockUT = 5000.0; // outside [1000, 1300]: never owes a window
            Assert.True(RouteOrchestrator.IsMultiStopCycleComplete(Unit(), route, 4));
        }

        [Fact]
        public void IsDegenerateLoopSpan_OnlyAZeroOrBrokenSpan()
        {
            Assert.False(RouteOrchestrator.IsDegenerateLoopSpan(Unit()));
            var zero = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1000.0, cadenceSeconds: 300.0, phaseAnchorUT: 1000.0);
            Assert.True(RouteOrchestrator.IsDegenerateLoopSpan(zero));
        }

        // catches: runUT lost or invented by the codec: a row with a run instant writes it and
        // reads it back; a row without one (an older save) reads NaN and its History time is
        // its write UT.
        [Fact]
        public void RunUT_RoundTrips_AndAnOldRowFallsBackToItsWriteUT()
        {
            var e = new RouteEvent
            {
                Type = RouteEventType.RouteDispatched, UT = 4000.0, RunUT = 1450.25,
                RouteId = "route-x", RouteCycleId = "cycle-1",
            };
            var parent = new ConfigNode("LOG");
            e.SerializeInto(parent);
            ConfigNode node = parent.GetNode("EVENT");
            Assert.Equal("1450.25", node.GetValue("runUT"));
            RouteEvent back = RouteEvent.DeserializeFrom(node, out _);
            Assert.Equal(1450.25, back.RunUT);
            Assert.Equal(1450.25, back.HistoryUT);

            node.RemoveValue("runUT");
            RouteEvent old = RouteEvent.DeserializeFrom(node, out _);
            Assert.True(double.IsNaN(old.RunUT));
            Assert.Equal(4000.0, old.HistoryUT);
        }

        // catches: the frozen test clock leaking into a live game. In-game tests call
        // RouteStore.ResetForTesting inside KSP; if it installed (or kept) a clock that never
        // advances, the tick's time budget would be off for the rest of the process.
        [Fact]
        public void ResetForTestingAndLoad_LeaveNoCatchUpClockOverride()
        {
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            Assert.NotNull(RouteOrchestrator.CatchUpElapsedMsForTesting);
            RouteStore.ResetForTesting();
            Assert.Null(RouteOrchestrator.CatchUpElapsedMsForTesting);

            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteStore.LoadRoutesFrom(SaveRoutes());
            Assert.Null(RouteOrchestrator.CatchUpElapsedMsForTesting);
            Assert.Contains(logLines, l => l.Contains("Route catch-up: session state reset (load)")
                && l.Contains("clockOverride=cleared"));
        }

        // catches: a time jump's raised budget (and the every-Update tick pacing it brings)
        // staying on after the last route is deleted, because a tick with no route returned
        // before the run queue could close it.
        [Fact]
        public void TickWithNoRoutes_ClosesAnOpenTimeJumpBacklog()
        {
            RouteOrchestrator.NoteTimeJump("forward", 1000.0, 90000.0);
            Assert.True(RouteOrchestrator.HasOpenCatchUpBacklog);
            Assert.Equal(0.0, RouteOrchestrator.CurrentTickIntervalSec);

            RouteOrchestrator.Tick(90000.0, new CountingEnv());

            Assert.False(RouteOrchestrator.HasOpenCatchUpBacklog);
            Assert.Equal(RouteOrchestrator.TickIntervalSec, RouteOrchestrator.CurrentTickIntervalSec);
            Assert.Contains(logLines, l => l.Contains("Route catch-up: no committed routes")
                && l.Contains("jumpDrain=1"));
        }

        // catches: the Route History showing a caught-up run at the tick's write UT (every run
        // of a warp at one time) instead of its own instant.
        [Fact]
        public void RouteHistory_ShowsEachRunAtItsInstant()
        {
            var rows = RouteHistoryBuilder.Build(new List<RouteEvent>
                {
                    new RouteEvent { Type = RouteEventType.RouteDispatched, UT = 4000.0, RunUT = 1450.0, RouteId = "route-h", RouteCycleId = "cycle-0" },
                    new RouteEvent { Type = RouteEventType.RouteDispatched, UT = 4000.0, RunUT = 1750.0, RouteId = "route-h", RouteCycleId = "cycle-1" },
                },
                "route-h", "KSC", null, _ => "Mun (orbit)", _ => "Depot", _ => null);
            Assert.Equal(new[] { 1450.0, 1750.0 }, rows.Select(r => r.UT).ToArray());
        }

        // catches: the countdown on a unit with an arrival hold using the uniform arithmetic
        // (the dock after a 200 s hold at 600 is reached at 900, not 700) - the run fires at
        // the drawn instant, so the countdown must too (plan-routes T1.2b).
        [Fact]
        public void Countdown_OnAnArrivalHoldUnit_CountsToTheDrawnInstant()
        {
            GhostPlaybackLogic.LoopUnit unit = RouteDockInstantTests.ArrivalHoldUnit();
            Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(unit, 100.0, 700.0, -1, out double s));
            Assert.Equal(800.0, s, 2);
            Assert.True(RouteLoopClock.TryGetDockInstant(unit, 700.0, 0, 100.0, 1900.0,
                out double instant, out _, out _));
            Assert.Equal(instant - 100.0, s, 2); // both bisect to 1 ms
            // Past that dock, with the cursor on it, the next cycle's.
            Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(unit, 950.0, 700.0, 0, out double s2));
            Assert.True(RouteLoopClock.TryGetDockInstant(unit, 700.0, 1, 950.0, 6000.0,
                out double instant1, out _, out _));
            Assert.Equal(instant1 - 950.0, s2, 2);
        }
    }
}
