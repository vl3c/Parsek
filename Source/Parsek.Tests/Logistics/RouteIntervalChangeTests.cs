using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// "Every N loops" changed on a running supply route, through the real loop builder and route tick (todo
    /// ROUTE-INTERVAL-CHANGE-PAYS-A-RUN-AGAIN): a dock that was delivered is not owed again, the run under way
    /// docks when it would have, and the new interval counts from the last launch.
    /// </summary>
    [Collection("Sequential")]
    public class RouteIntervalChangeTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> lines = new List<string>();
        private readonly StockReaimBodies stock = new StockReaimBodies();
        private readonly Env env = new Env();
        private ReplayLaneModel flights;
        private LoopWorld world;

        public RouteIntervalChangeTests()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double> { { "LiquidFuel", 10.0 } }, OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                    { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
        }

        public void Dispose()
        {
            Reset();
            flights?.Dispose();
            world?.Dispose();
            stock.Dispose();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            OptimizerRepeatPassSweepTests.Reset();
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            Ledger.ResetForTesting();
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        private sealed class Env : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // The ground relay with two docks: a flat clock, runs of 116.02 s with docks 44.38 s and 116.02 s after a launch.
        private const string Relay = "relay";
        // The supply route to a station of the Mun a player's save holds: a launch list.
        private const string Mun = "mun";
        // The same flown straight up from the Space Center: its third launch is the best of a longer search, so a list
        // that starts there takes another one first.
        private const string Best = "kerbin-ground-mun-station";

        private Route Store(string kind, int cadence)
        {
            Route route;
            if (kind == Relay)
            {
                RouteOrchestrator.LoopUnitBodyInfoForTesting = new RouteStaySwitchTests.Bodies();
                RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1)
                    .Single(t => t.Id == RoverRelayCOracleTests.TreeId);
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddCommittedInternal(rec);
                RecordingStore.CommittedTrees.Add(tree);
                route = RouteBuilder.BuildRoute(RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet), tree,
                    RouteTrimTests.Inputs(162.74), Game.Modes.SANDBOX, idFactory: () => "relay-c",
                    initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
                RouteStore.AddRoute(route);
            }
            else if (kind == Best)
            {
                world = LoopWorld.Stock();
                route = ForgedFlights.Play(world, kind, true).Route;
                route.Status = RouteStatus.Paused;
                RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            }
            else
            {
                flights = new ReplayLaneModel("interbody-route-recorded", "3daf0cff159d413794c626137cd81002");
                RouteOrchestrator.LoopUnitBodyInfoForTesting = flights.World.Bodies;
                RouteStore.LoadRoutesFrom(FixtureCorpus.ScenarioNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "interbody-route-recorded")));
                route = RouteStore.CommittedRoutes.Single(r => r.Id == "8f644e71b1164df3bb735330127d2ee7");
                RouteStore.RemoveRoute(RouteStore.CommittedRoutes.Single(r => r != route).Id);
                route.Status = RouteStatus.Paused;
            }
            route.CadenceMultiplier = cadence;
            double from = Unit(route, 1.0).SpanEndUT + 1000.0;
            RouteOrchestrator.Tick(from, new Env());
            Assert.True(RouteOrchestrator.TryActivate(route, from));
            route.DispatchInterval = RouteCadence.DeriveDispatchInterval(cadence, route.RunSeconds);
            return route;
        }

        private static LoopUnit Unit(Route route, double ut) => RouteOrchestrator.ResolveLoopUnit(route, ut).Value;

        // Ticks the route to its launch number `launch`, counted from 0, and returns when that left.
        private double ToALaunch(Route route, int launch, double step)
        {
            double at = route.LoopAnchorUT + 1.0;
            RouteOrchestrator.Tick(at, env);
            for (;;)
            {
                LoopUnit unit = Unit(route, at);
                if (unit.Launches.TryGetActive(at, out long active) && active >= launch)
                    return unit.Launches.LaunchUT(active);
                double next = unit.Launches.NextLaunchUT(at) + 1e-3;
                Ticks(at, next, step);
                at = next;
            }
        }

        // Over days between two windows a tick is a warp frame.
        private void Ticks(double from, double to, double step)
        {
            step = Math.Max(step, (to - from) / 60.0);
            for (double ut = from; ut < to; ut += step)
                RouteOrchestrator.Tick(ut, env);
            RouteOrchestrator.Tick(to, env);
        }

        private static Route Reload()
        {
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            RouteStore.LoadRoutesFrom(node);
            return RouteStore.CommittedRoutes.Single();
        }

        private static double[] Docks(Route route)
            => route.Stops.Count == 1 ? new[] { route.RecordedDockUT } : route.Stops.Select(s => s.RecordedDockUT).ToArray();

        // How long after its launch each dock of launch `k` comes.
        private static double[] DocksAfterLaunch(Route route, LoopUnit unit, long k)
        {
            double launch = unit.Launches.LaunchUT(k);
            return Docks(route).Select(dock =>
            {
                double lo = launch, hi = unit.Launches.EndUT(k);
                while (hi - lo > 1e-3)
                {
                    double mid = 0.5 * (lo + hi);
                    if (RouteLoopClock.DockCycleIndexAt(unit, dock, mid) >= k) hi = mid; else lo = mid;
                }
                return hi - launch;
            }).ToArray();
        }

        private static string Show(IEnumerable<double> uts) => string.Join(" ", uts.Select(u => u.ToString("F0", IC)));

        private static List<double> Delivered() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered || (e.Type == RouteEventType.RouteDispatched && e.RouteStopIndex == 0))
            .Select(e => e.HistoryUT).ToList();

        // catches: a press that delivers a flown run again; that loses the run in the air, or a later dock of it; that
        // moves its ship; that counts launches nobody flew; or a next launch that forgets the last one.
        [Theory]
        [InlineData(Relay, 1, new[] { 2 })]
        [InlineData(Relay, 1, new[] { 3, 2, 1 })]
        [InlineData(Relay, 2, new[] { 1 })]
        [InlineData(Relay, 7, new[] { 2 })]
        [InlineData(Relay, 7, new[] { 8 })]
        [InlineData(Relay, 7, new[] { 8, 9, 2 })]
        [InlineData(Relay, 5, new[] { 40, 5 })]
        [InlineData(Mun, 1, new[] { 2 })]
        [InlineData(Mun, 1, new[] { 2, 1 })]
        [InlineData(Mun, 5, new[] { 1 })]
        [InlineData(Mun, 5, new[] { 6 })]
        [InlineData(Best, 1, new[] { 2 })]
        [InlineData(Best, 1, new[] { 3, 1 })]
        [InlineData(Best, 1, new[] { 3, 2 })]
        public void APress_PaysNothingAgain_AndFinishesTheRunUnderWay(string kind, int fromN, int[] presses)
        {
            var bad = new List<string>();
            int air = 0, parked = 0;
            Store(kind, fromN);
            var stored = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(stored);
            foreach (double part in new[] { 0.02, 0.5, 0.99, 1.2, 1.9, 4.5 })
                foreach (bool reload in new[] { false, true })
                {
                    RouteStore.ResetForTesting();
                    RouteEventLog.ResetForTesting();
                    RouteStore.LoadRoutesFrom(stored);
                    Route route = RouteStore.CommittedRoutes.Single();
                    double run = route.RunSeconds, step = run / 97.0;
                    double launch = ToALaunch(route, kind == Best ? 2 : 1, step), now = launch + part * run;
                    LoopUnit old = Unit(route, launch + 1e-3);
                    if (now >= old.Launches.NextLaunchUT(launch + 1.0) - step)
                        continue;
                    Ticks(launch + 2e-3, now, step);
                    old = Unit(route, now);
                    Assert.True(old.Launches.TryGetActive(now, out long k));
                    Assert.Equal(launch, old.Launches.LaunchUT(k), 3);
                    double[] docks = DocksAfterLaunch(route, old, k);
                    var expected = Delivered();
                    Assert.Equal((int)k * docks.Length + docks.Count(d => launch + d <= now), expected.Count);
                    expected.AddRange(docks.Where(d => launch + d > now).Select(d => launch + d));
                    bool flying = now < old.Launches.EndUT(k);
                    if (flying) air++; else parked++;
                    GhostPlaybackLogic.TryComputeUnitLoopUT(old, now, out double shown, out _, out _);

                    double pressUT = now;
                    foreach (int n in presses)
                    {
                        Assert.True(RouteCadence.ApplyMultiplier(route, n, pressUT += 1e-3));
                        if (reload)
                            route = Reload();
                    }
                    string where = $"part={part.ToString("R", IC)} reload={reload}: ";
                    LoopUnit unit = Unit(route, pressUT);
                    Assert.Equal(presses.Last() * run, route.DispatchInterval, 6);
                    if (flying && (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, pressUT, out double drawn, out _, out _)
                            || Math.Abs(drawn - shown) > 1.0))
                        bad.Add(where + "the ship moved");
                    double earliest = Math.Max(pressUT, launch + presses.Last() * run);
                    double over = Math.Max(old.Launches.EndUT(k), pressUT) + 1.0;
                    Ticks(pressUT, over - 0.5, step);
                    RouteOrchestrator.Tick(over, env);
                    unit = Unit(route, over);
                    Assert.True(double.IsNaN(route.FlownIntervalSeconds), "the clock still runs the old interval");
                    double next = unit.Launches.TryGetActive(over, out long last) && unit.Launches.LaunchUT(last) > launch + 1.0
                        ? unit.Launches.LaunchUT(last) : unit.Launches.NextLaunchUT(over);
                    // A launch list goes at the first window from there on; a flat clock at that second.
                    if (next < earliest - 0.01 || (kind == Relay && next > earliest + 0.01))
                        bad.Add(where + $"next launch {next.ToString("F2", IC)}, earliest {earliest.ToString("F2", IC)}");
                    Assert.True(unit.Launches.TryGetActive(next + 0.01, out long nextIndex));
                    expected.AddRange(DocksAfterLaunch(route, unit, nextIndex).Select(d => next + d));
                    double until = next + 1.001 * run;
                    if (presses.Last() == 1 && kind == Relay)
                        expected.Add(next + run + docks[0]);
                    Ticks(over, Math.Max(until, expected.Last() + 1.0), step);
                    if (Show(Delivered()) != Show(expected))
                        bad.Add(where + "\n  got      " + Show(Delivered()) + "\n  expected " + Show(expected));
                }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
            Assert.Equal(kind == Best, lines.Any(l => l.Contains(" is finished on interval ")));
            Assert.True(air >= 4 && (parked > 0) == (fromN > 1 || kind != Relay), $"air={air} parked={parked}");
        }

        // catches: a rewind or an F9 to a save from before a press that pays the last run of that save again, or loses
        // the ship on its way there.
        [Theory]
        [InlineData(Relay, 1, 2)]
        [InlineData(Relay, 7, 2)]
        [InlineData(Relay, 2, 7)]
        [InlineData(Mun, 1, 2)]
        [InlineData(Mun, 5, 1)]
        [InlineData(Best, 1, 3)]
        public void GoingBackOverAPress_PaysNothingAgain_AndFinishesTheRunUnderWay(string kind, int fromN, int toN)
        {
            var bad = new List<string>();
            Store(kind, fromN);
            var stored = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(stored);
            foreach (double part in new[] { 0.02, 0.5, 0.99, 1.5 })
            {
                RouteStore.ResetForTesting();
                RouteEventLog.ResetForTesting();
                RouteStore.LoadRoutesFrom(stored);
                Route route = RouteStore.CommittedRoutes.Single();
                double run = route.RunSeconds, step = run / 97.0, launch = ToALaunch(route, kind == Best ? 2 : 1, step);
                double savedUT = launch + part * run;
                LoopUnit old = Unit(route, launch + 1e-3);
                Assert.True(old.Launches.TryGetActive(launch + 1e-3, out long k));
                if (savedUT >= old.Launches.NextLaunchUT(launch + 1.0) - step)
                    continue;
                var due = DocksAfterLaunch(route, old, k).Select(d => launch + d).Where(ut => ut > savedUT).ToList();
                Ticks(launch + 2e-3, savedUT, step);
                var node = new ConfigNode("ROUTE");
                route.SerializeInto(node);
                Route saved = Route.DeserializeFrom(node);
                Ticks(savedUT, savedUT + 0.3 * run, step);
                Assert.True(RouteCadence.ApplyMultiplier(route, toN, savedUT + 0.3 * run));
                Ticks(savedUT + 0.3 * run, savedUT + 3.0 * run, step);

                RouteEventLog.RetireFutureRouteActionsAtRewind(savedUT, out _);
                RouteRewindClassifier.ResetCycleStateForRewind(route, savedUT);
                RouteLoadReconcile.RestoreLoopPositionFromSave(new[] { route }, new[] { saved }, savedUT, savedUT, out int changed, out _);
                Assert.Equal(0, changed);
                Assert.Equal(toN, route.CadenceMultiplier);
                double over = Math.Max(old.Launches.EndUT(k), savedUT) + 0.5;
                Ticks(savedUT + 1e-3, over - 0.3, step);
                RouteOrchestrator.Tick(over, env);
                string got = Show(Delivered().Where(ut => ut > savedUT));
                if (got != Show(due))
                    bad.Add($"part={part.ToString("R", IC)} got {got} due {Show(due)}");
                Assert.True(double.IsNaN(route.FlownIntervalSeconds));
                Assert.Equal(toN * run, route.DispatchInterval, 6);
                LoopUnit unit = Unit(route, over);
                double next = unit.Launches.TryGetActive(over, out long last) && unit.Launches.LaunchUT(last) > launch + 1.0
                    ? unit.Launches.LaunchUT(last) : unit.Launches.NextLaunchUT(over);
                if (next < Math.Max(savedUT, launch + toN * run) - 0.01)
                    bad.Add($"part={part.ToString("R", IC)} next launch {next.ToString("F2", IC)}");
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // catches: a press before the route's first launch that moves it, or that delivers a run nobody flew.
        [Theory]
        [InlineData(Relay)]
        [InlineData(Mun)]
        public void APressBeforeTheFirstLaunch_LeavesItWhereItWas(string kind)
        {
            Route route = Store(kind, 1);
            double anchor = kind == Relay ? route.LoopAnchorUT + 500.0 : route.LoopAnchorUT;
            RouteOrchestrator.RestartLoopObservation(route, anchor);
            double now = route.LoopAnchorUT - (kind == Relay ? 100.0 : -1.0);
            double first = Unit(route, now).Launches.NextLaunchUT(now);
            Assert.True(first > now);
            RouteOrchestrator.Tick(now, env);
            Assert.True(RouteCadence.ApplyMultiplier(route, 3, now));
            Assert.Equal(first, Unit(route, now).Launches.NextLaunchUT(now), 3);
            Ticks(now, first, route.RunSeconds / 20.0);
            Assert.Empty(Delivered());
        }
    }
}
