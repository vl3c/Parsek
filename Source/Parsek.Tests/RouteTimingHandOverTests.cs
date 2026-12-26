using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A supply route that ran before today's launch timing (owner ruling 2026-12-23), through the real save
    /// reader, loop builder and route tick: the run under way at the first load is finished and paid out on
    /// the clock it was started with, then the route launches at today's windows. No cargo twice, none lost.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTimingHandOverTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string RouteId = "route-hand-over";
        private readonly List<string> lines = new List<string>();
        private readonly ITestOutputHelper output;
        private readonly LoopRules.LoopWorld stock = LoopRules.LoopWorld.Stock();
        private readonly Env env = new Env();

        public RouteTimingHandOverTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = stock.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double> { { "LiquidFuel", 10.0 } }, OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                    { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            RouteOrchestrator.DeliveryApplierForTesting = null;
        }

        public void Dispose()
        {
            Reset();
            stock.Dispose();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            OptimizerRepeatPassSweepTests.Reset();
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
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

        private static void LoadFixture(string fixture)
        {
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings);
        }

        // A route over the fixture's flight between planets, as 1.0.5 left it: no cursor clock.
        // Its stops dock at these parts of the way from leaving the launch planet to the end of the flight.
        private static Route EarlierRoute(string fixture, params double[] stopsAt)
        {
            LoadFixture(fixture);
            foreach (RecordingTree tree in RecordingStore.CommittedTrees)
            {
                var route = new Route
                {
                    Id = RouteId, Name = fixture, Status = RouteStatus.Active, IsKscOrigin = true,
                    Origin = new RouteEndpoint { BodyName = "Kerbin", IsSurface = true },
                    BackingMissionTreeId = tree.Id, LoopAnchorUT = 1.0, CadenceMultiplier = 1,
                    DispatchInterval = 1000.0, TransitDuration = 1000.0,
                    CostManifest = new Dictionary<string, double> { { "LiquidFuel", 10.0 } },
                    SourceRefs = new List<RouteSourceRef> { new RouteSourceRef { RecordingId = tree.Recordings.Keys.First(), TreeId = tree.Id } },
                };
                GhostPlaybackLogic.LoopUnit? built = RouteOrchestrator.ResolveLoopUnit(route, 1.0);
                if (!built.HasValue || !built.Value.FliesAimedOrbits)
                    continue;
                GhostPlaybackLogic.LoopUnit u = built.Value;
                route.DispatchInterval = route.TransitDuration = u.SpanEndUT - u.SpanStartUT;
                double from = double.IsNaN(u.RecordedSoiExitUT) ? 0.5 * (u.SpanStartUT + u.SpanEndUT) : u.RecordedSoiExitUT;
                double[] docks = stopsAt.Select(at => from + at * (u.SpanEndUT - from)).ToArray();
                route.Stops = docks.Select((ut, i) => new RouteStop
                {
                    RecordedDockUT = docks.Length > 1 ? ut : -1.0,
                    Endpoint = new RouteEndpoint { VesselPersistentId = 42u + (uint)i, IsSurface = true, BodyName = "Duna" },
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 5.0 } },
                }).ToList();
                route.RecordedDockUT = docks[docks.Length - 1];
                route.ReaimWindowBasisEngaged = RouteLoopClock.DeriveWindowBasis(Earlier(route)) == RouteWindowBasis.ReaimWindows;
                return route;
            }
            throw new InvalidOperationException(fixture);
        }

        private static GhostPlaybackLogic.LoopUnit Earlier(Route route)
        {
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                RouteBackingMission.BuildMission(route, 1.0), RecordingStore.CommittedTrees, RecordingStore.CommittedRecordings,
                30.0, RouteOrchestrator.LoopUnitBodyInfoForTesting, ParsekSettings.LandingBodyAlignmentMode, false,
                out GhostPlaybackLogic.LoopUnit unit));
            return unit;
        }

        private static double[] DocksOf(Route route)
            => route.Stops.Count == 1 ? new[] { route.RecordedDockUT } : route.Stops.Select(s => s.RecordedDockUT).ToArray();

        // Every dock of a clock in (from, to], in time order.
        private static List<double> DockInstants(Route route, GhostPlaybackLogic.LoopUnit unit, double fromUT, double toUT)
        {
            var all = new List<double>();
            foreach (double dock in DocksOf(route))
                for (long c = Math.Max(0L, RouteLoopClock.DockCycleIndexAt(unit, dock, fromUT) + 1);
                    RouteLoopClock.DockCycleIndexAt(unit, dock, toUT) >= c; c++)
                {
                    if (!RouteLoopClock.HasShip(unit, c))
                        continue;
                    double lo = fromUT, hi = toUT;
                    while (hi - lo > 1e-4)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (RouteLoopClock.DockCycleIndexAt(unit, dock, mid) >= c) hi = mid; else lo = mid;
                    }
                    all.Add(hi);
                }
            all.Sort();
            return all;
        }

        // The route as 1.0.5 wrote it at a UT: every dock passed by then is counted, a run between two of its
        // docks has its dispatch in the log. Read back the way a load reads it.
        private static Route SaveAt105AndLoad(Route route, GhostPlaybackLogic.LoopUnit old, double ut)
        {
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            route.CompletedCycles = 0;
            if (route.Stops.Count == 1)
                route.LastObservedLoopCycleIndex = RouteLoopClock.DockCycleIndexAt(old, route.RecordedDockUT, ut);
            else
            {
                foreach (RouteStop s in route.Stops)
                    s.LastFiredCycleIndex = RouteLoopClock.DockCycleIndexAt(old, s.RecordedDockUT, ut);
                route.LastObservedLoopCycleIndex = route.Stops.Min(s => s.LastFiredCycleIndex);
                if (route.Stops.Max(s => s.LastFiredCycleIndex) > route.LastObservedLoopCycleIndex)
                    RouteEventLog.Add(new RouteEvent { Type = RouteEventType.RouteDispatched, UT = ut, RouteId = route.Id,
                        RouteCycleId = "cycle-0", RouteStopIndex = 0 });
            }
            route.ClearBackingClock();
            RouteStore.AddRoute(route);
            return Reload(ut);
        }

        private static Route Reload(double ut)
        {
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            RouteStore.LoadRoutesFrom(node);
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, ut);
            return RouteStore.CommittedRoutes.Single();
        }

        private static List<double> Delivered() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered).Select(e => e.HistoryUT).ToList();

        private static string Show(IEnumerable<double> uts) => string.Join(" ", uts.Select(u => u.ToString("F0", IC)));

        public static IEnumerable<object[]> Routes() => new[]
        {
            new object[] { "interbody-route-recorded", new[] { 0.9 } },
            new object[] { "duna-park-recorded", new[] { 0.5 } },
            new object[] { "duna-direct-recorded", new[] { 0.8 } },
            new object[] { "duna-one-recorded", new[] { 0.3, 0.95 } },
            new object[] { "duna-ike-recorded", new[] { 0.2, 0.5, 0.9 } },
            new object[] { "eve-orbit-recorded", new[] { 0.4 } },
            new object[] { "moho-orbit-recorded", new[] { 0.2, 0.7 } },
            new object[] { "jool-laythe-recorded", new[] { 0.3, 0.9 } },
            new object[] { "minmus-duna-recorded", new[] { 0.6 } },
            new object[] { "minmus-kpark-duna-recorded", new[] { 0.3, 0.8 } },
            new object[] { "mun-duna-recorded", new[] { 0.3, 0.8 } },
        };

        public static IEnumerable<object[]> RoutesAndLoads() =>
            Routes().SelectMany(r => new[] { 0, 1 }.Select(half => new[] { r[0], r[1], half }));

        // catches: a route that drops the cargo of the ship on its way, pays it twice, launches before that ship
        // has arrived, or keeps launching at the older windows, whenever the save is first loaded, however
        // coarse the ticks after it, and whether or not it is saved and loaded again on the way. Three loads a
        // case (a search of launches each), to stay within the 10 s a test may take.
        [Theory]
        [MemberData(nameof(RoutesAndLoads))]
        public void EveryDockIsPaidOnce_TheRunUnderWayOnTheOlderClock_ThenTheTrueWindows(
            string fixture, double[] stopsAt, int half)
        {
            var bad = new List<string>();
            int underWay = 0, several = 0;
            Route seed = EarlierRoute(fixture, stopsAt);
            GhostPlaybackLogic.LoopUnit old = Earlier(seed);
            double first = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT), cadence = old.CadenceSeconds;
            double run = old.SpanEndUT - old.SpanStartUT;
            var loads = new[] { -0.3 * cadence, 100.0, 0.4 * run, 0.93 * run, cadence + 0.6 * run, 0.9 * cadence };
            foreach (double at in loads.Where((_, i) => i % 2 == half))
            {
                double loadUT = first + at, endUT = loadUT + 2.6 * cadence;
                if (loadUT <= old.SpanEndUT)
                    continue;
                string expected = null;
                foreach (string way in new[] { "ticks", "one-jump", "reloads" })
                {
                    Route route = SaveAt105AndLoad(seed, old, loadUT);
                    double untilUT = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value.EarlierRun?.UntilUT ?? loadUT;
                    double step = way == "one-jump" ? endUT - loadUT : 0.013 * cadence;
                    RouteOrchestrator.SetClockRate(1000.0);
                    RouteOrchestrator.Tick(loadUT, env);
                    int n = 0;
                    for (double ut = loadUT + step; ut < endUT + step; ut += step)
                    {
                        RouteOrchestrator.Tick(Math.Min(ut, endUT), env);
                        if (way == "reloads" && ++n % 7 == 0)
                            route = Reload(Math.Min(ut, endUT));
                    }
                    // What the time budget of one tick left owed.
                    for (int i = 0; i < 20; i++)
                        RouteOrchestrator.Tick(endUT, env);
                    RouteOrchestrator.SetClockRate(1.0);
                    if (expected == null)
                    {
                        // Today's clock with the ships of every window, which count from the load or the hand-over.
                        GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, endUT).Value;
                        if (untilUT > loadUT)
                            underWay++;
                        if (unit.Ships != null)
                            several++;
                        List<double> due = DockInstants(route, old, loadUT, untilUT);
                        due.AddRange(DockInstants(route, unit, untilUT, endUT));
                        expected = Show(due);
                        Assert.True(due.Count >= stopsAt.Length, expected);
                    }
                    string got = Show(Delivered());
                    if (got != expected)
                        bad.Add(way + " load=launch+" + at.ToString("F0", IC) + "\n  got      " + got + "\n  expected " + expected);
                    if (!double.IsNaN(route.TrueWindowsFromUT) && way != "reloads" || !(route.HasBackingClock || route.CountsTodaysLaunches))
                        bad.Add(way + " load=launch+" + at.ToString("F0", IC) + " is not settled on today's clock");
                }
            }
            output.WriteLine(fixture + " under way at the load: " + underWay.ToString(IC) + ", with several ships: " + several.ToString(IC));
            // Half 1 holds a load with a ship on its way for every route; half 0 not for each.
            Assert.True(underWay > 0 || half == 0);
            Assert.True(bad.Count == 0, string.Join("\n", bad.Take(12)));
        }

        public static IEnumerable<object[]> TodaysRoutes() => new[]
        {
            "duna-direct-recorded", "eve-orbit-recorded", "moho-orbit-recorded", "dres-orbit-recorded",
            "eeloo-orbit-recorded", "jool-orbit-recorded", "jool-laythe-recorded",
        }.Select(f => new object[] { f });

        private Route Started(string fixture, double at, out double startUT)
        {
            Route route = EarlierRoute(fixture, at);
            RouteStore.AddRoute(route);
            startUT = Earlier(route).SpanEndUT + 1000.0;
            RouteOrchestrator.RestartLoopObservation(route, startUT);
            RouteOrchestrator.Tick(startUT + 1.0, env);
            return route;
        }

        // catches: a route that only ever ran on today's clock taken for a 1.0.5 one at every load, where both
        // count the same even step: the ship jumped by weeks or went back to the pad, and a run was paid twice.
        [Theory]
        [MemberData(nameof(TodaysRoutes))]
        public void ARouteOfToday_KeepsItsClock_OverLoadsInTheMiddleOfARun(string fixture)
        {
            Route route = Started(fixture, 0.5, out double startUT);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, startUT + 1.0).Value;
            Assert.True(unit.FliesOwnPaths); // aimed for each launch: a window's own path, or past a moon
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, startUT), run = unit.SpanEndUT - unit.SpanStartUT;
            double untilUT = launchUT + Math.Max(2.3 * unit.CadenceSeconds, run + 1.3 * unit.CadenceSeconds); // past the last load
            List<double> docks = DockInstants(route, unit, startUT, untilUT);
            foreach (double part in new[] { 0.02, 0.4, 0.95 })
            {
                double loadUT = launchUT + part * run;
                RouteOrchestrator.Tick(loadUT, env);
                TickAll(loadUT);
                route = Reload(loadUT);
                GhostPlaybackLogic.LoopUnit after = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
                Assert.Null(after.EarlierRun);
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, loadUT, out double was, out long wasCycle));
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(after, loadUT, out double now, out long nowCycle));
                Assert.Equal(wasCycle, nowCycle);
                Assert.Equal(was, now, 1);
            }
            for (double t = launchUT + run; t < untilUT; t += 0.05 * unit.CadenceSeconds)
                RouteOrchestrator.Tick(t, env);
            TickAll(untilUT);
            Assert.Equal(Show(docks), Show(Delivered()));
        }

        // catches: "arrives X later" of the Logistics window without what the window's own path takes longer
        // or shorter: 41 days on the way to Duna.
        [Theory]
        [MemberData(nameof(TodaysRoutes))]
        public void TheStatedArrival_IsTheRunsOwn(string fixture)
        {
            Route route = Started(fixture, 1.0, out double startUT);
            route.RunLengthSeconds = double.NaN;
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, startUT + 1.0).Value;
            double cut = GhostPlaybackLogic.TotalCutLength(unit.LoiterCuts);
            // Launches found by a search are known once somebody asked for them.
            for (double at = startUT, k = 0; k < 5; k++)
                at = unit.Launches.NextLaunchUT(at);
            for (long k = 0; k < 4; k++)
            {
                double launchUT = unit.Launches.LaunchUT(k);
                Assert.Equal(unit.Launches.EndUT(k) - launchUT + cut,
                    RouteOrchestrator.NextRunTransitSeconds(route, launchUT - 1000.0), 0);
            }
        }

        // The single-stop delivery with the pause an armed Send once ends in, which the row emitter leaves out.
        private static void PauseWhenArmed()
            => RouteOrchestrator.DeliveryApplierForTesting = (r, ut, e) =>
            {
                RouteEventLog.Add(new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id,
                    RouteCycleId = "cycle-" + (r.CompletedCycles + r.SkippedCycles).ToString(IC), RouteStopIndex = 0 });
                r.CompletedCycles += 1;
                r.TransitionTo(r.PauseAfterCurrentCycle ? RouteStatus.Paused : RouteStatus.Active, "test");
                r.PauseAfterCurrentCycle = false;
            };

        private void TickAll(double ut)
        {
            for (int i = 0; i < 6; i++)
                RouteOrchestrator.Tick(ut, env);
        }

        // The Duna route a player's own save holds (status Active, Send once armed). The released 1.0.5 ran it on
        // this clock; its spacing and first window are written out here from that build.
        private Route SavedDunaRoute()
        {
            LoadFixture("interbody-route-recorded");
            ConfigNode save = ConfigNode.Load(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "interbody-route-recorded", "persistent.sfs"));
            Assert.True(stock.AddStationsFromSave(save) > 0); // the route holds without its station
            RouteStore.LoadRoutesFrom((save.GetNode("GAME") ?? save).GetNodes("SCENARIO").Single(n => n.GetValue("name") == "ParsekScenario"));
            return RouteStore.CommittedRoutes.Single(r => r.Id == "71a983a16dc04d78bc2a2b90f1d184b0");
        }

        [Fact]
        public void ARouteSavedBy105_FinishesItsArmedRun_OnTheReleasedClock_ThenPauses()
        {
            Route route = SavedDunaRoute();
            GhostPlaybackLogic.LoopUnit old = Earlier(route);
            Assert.Equal(19653075.766896, old.CadenceSeconds, 3);
            Assert.Equal(83478760.405263737, old.PhaseAnchorUT, 3);
            Assert.True(route.PauseAfterCurrentCycle);
            PauseWhenArmed();

            double loadUT = old.PhaseAnchorUT + 3000000.0;
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, loadUT);
            double dockUT = DockInstants(route, old, loadUT, loadUT + old.CadenceSeconds)[0];
            RouteOrchestrator.Tick(loadUT, env);
            Assert.True(double.IsNaN(route.BackingCadenceSeconds));
            RouteOrchestrator.Tick(dockUT - 1.0, env);
            Assert.Empty(Delivered());
            RouteOrchestrator.Tick(dockUT + 1.0, env);
            Assert.Equal(Show(new[] { dockUT }), Show(Delivered()));
            Assert.Equal(RouteStatus.Paused, route.Status);
            RouteOrchestrator.Tick(dockUT + 5.0 * old.CadenceSeconds, env);
            Assert.Single(Delivered());
        }

        // The route on its way, 1.0.5 save loaded at 40 % of the first run, and the UTs around it.
        private Route OnItsWay(out GhostPlaybackLogic.LoopUnit old, out double loadUT, params double[] stopsAt)
        {
            Route seed = EarlierRoute("duna-direct-recorded", stopsAt);
            old = Earlier(seed);
            loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT) + 0.4 * (old.SpanEndUT - old.SpanStartUT);
            return SaveAt105AndLoad(seed, old, loadUT);
        }

        private static double FirstLaunchToday(Route route, double fromUT)
        {
            Route fresh = Route.DeserializeFrom(Saved(route));
            RouteOrchestrator.RestartLoopObservation(fresh, fromUT);
            return GhostPlaybackLogic.NextLoopLaunchUT(RouteOrchestrator.ResolveLoopUnit(fresh, fromUT).Value, fromUT);
        }

        private static ConfigNode Saved(Route route)
        {
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            return node;
        }

        // catches: the Logistics window counting down to a launch of the older clock that will not fly, or to
        // today's launch while a trip announced on the older one is still ahead.
        [Fact]
        public void TheCountdown_NamesTheLaunchThatFliesNext()
        {
            Route route = OnItsWay(out GhostPlaybackLogic.LoopUnit old, out double loadUT, 0.8);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            foreach (double ut in new[] { loadUT, unit.EarlierRun.UntilUT - 10.0, unit.EarlierRun.UntilUT + 10.0 })
            {
                Assert.True(RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(route, ut, out double seconds, out RouteWindowBasis basis, out string target));
                Assert.Equal(RouteWindowBasis.ReaimWindows, basis);
                Assert.Equal("Duna", target);
                Assert.Equal(GhostPlaybackLogic.NextLoopLaunchUT(unit, ut), ut + seconds, 0);
                RouteOrchestrator.Tick(ut, env);
            }
            Assert.Equal(unit.EarlierRun.LaunchesFromUT, route.LoopAnchorUT, 3);
            Assert.Contains(lines, l => l.Contains("Route timing hand-over: route") && l.Contains("earlier clock done at"));
        }

        // catches: a paused route activated during what the older clock calls a run flying that run, or waiting
        // for the older window; a route sent once from Paused doing the same.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APausedRoute_StartsOnTodaysClock(bool sendOnce)
        {
            PauseWhenArmed();
            Route route = OnItsWay(out _, out double loadUT, 0.8);
            route.TransitionTo(RouteStatus.Paused, "test");
            route = Reload(loadUT);
            Assert.Equal(loadUT, route.TrueWindowsFromUT);
            RouteOrchestrator.Tick(loadUT, env);
            double pressUT = loadUT + 50000.0;
            Assert.True(sendOnce ? RouteOrchestrator.TrySendOneCycleNow(route, pressUT) : RouteOrchestrator.TryActivate(route, pressUT));
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, pressUT).Value;
            Assert.Null(unit.EarlierRun);
            Assert.Equal(FirstLaunchToday(route, pressUT), GhostPlaybackLogic.NextLoopLaunchUT(unit, pressUT), 0);
            RouteOrchestrator.Tick(pressUT, env);
            TickAll(pressUT + 2.5 * unit.CadenceSeconds);
            Assert.Equal(sendOnce ? 1 : DockInstants(route, unit, pressUT, pressUT + 2.5 * unit.CadenceSeconds).Count, Delivered().Count);
            Assert.True(Delivered()[0] > GhostPlaybackLogic.NextLoopLaunchUT(unit, pressUT));
        }

        // catches: a route paused with one of its two docks still to come losing that cargo at Send once, now or
        // long after the older clock's run would have ended.
        [Theory]
        [InlineData(1000.0)]
        [InlineData(40000000.0)]
        public void SendOnce_OnARoutePausedBetweenItsTwoDocks_PaysTheSecond_AndPausesAgain(double laterSeconds)
        {
            Route route = EarlierRoute("duna-direct-recorded", 0.2, 0.9);
            GhostPlaybackLogic.LoopUnit old = Earlier(route);
            List<double> docks = DockInstants(route, old, old.SpanEndUT, old.PhaseAnchorUT + old.CadenceSeconds);
            double loadUT = docks[0] + 100.0;
            route.Status = RouteStatus.Paused;
            route = SaveAt105AndLoad(route, old, loadUT);
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, loadUT + laterSeconds));
            RouteOrchestrator.Tick(loadUT + laterSeconds, env);
            RouteOrchestrator.Tick(Math.Max(docks[1], loadUT + laterSeconds) + 10.0, env);
            Assert.Equal(Show(new[] { docks[1] }), Show(Delivered()));
            Assert.Equal(1, RouteEventLog.Events.Count(e => e.Type == RouteEventType.RouteDispatched));
            Assert.Equal(RouteStatus.Paused, route.Status);
        }

        // catches: a rewind, Re-Fly, revert or F9 back to a save from before the change running today's clock over
        // the run that save has under way, and so paying its cargo twice or never.
        [Fact]
        public void GoingBackToASaveFromBeforeTheChange_FinishesThatSavesRunAgain()
        {
            Route route = OnItsWay(out GhostPlaybackLogic.LoopUnit old, out double loadUT, 0.8);
            Route saved = Route.DeserializeFrom(Saved(route));
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            double laterUT = unit.EarlierRun.UntilUT + 1.4 * unit.CadenceSeconds;
            RouteOrchestrator.Tick(loadUT, env);
            TickAll(laterUT);
            string first = Show(Delivered());
            Assert.Equal(2, Delivered().Count);
            Assert.True(double.IsNaN(route.TrueWindowsFromUT) && route.HasBackingClock);

            RouteEventLog.ResetForTesting();
            Assert.Equal(1, RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { route }, new[] { saved }, loadUT, loadUT, out _, out _));
            Assert.Equal(unit.EarlierRun.UntilUT, RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value.EarlierRun.UntilUT, 3);
            RouteOrchestrator.Tick(loadUT, env);
            TickAll(laterUT);
            Assert.Equal(first, Show(Delivered()));

            // And to one from after it: today's clock from the start, nothing handed over.
            saved = Route.DeserializeFrom(Saved(route));
            RouteLoadReconcile.RestoreLoopPositionFromSave(new[] { route }, new[] { saved }, laterUT, laterUT, out _, out _);
            Assert.Null(RouteOrchestrator.ResolveLoopUnit(route, laterUT).Value.EarlierRun);
        }

        // catches: a route of this build that still waits for its first launch read as a 1.0.5 one after a save
        // and a load, and flown at the older window.
        [Fact]
        public void ARouteWaitingForItsFirstLaunch_KeepsItsClockAcrossALoad()
        {
            Route route = EarlierRoute("duna-direct-recorded", 0.8);
            RouteStore.AddRoute(route);
            double ut = Earlier(route).SpanEndUT + 1000.0;
            RouteOrchestrator.RestartLoopObservation(route, ut);
            RouteOrchestrator.Tick(ut + 1.0, env);
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(RouteOrchestrator.ResolveLoopUnit(route, ut).Value, ut);
            Assert.True(launchUT > ut + 2000.0 && route.HasBackingClock);
            route = Reload(ut + 2000.0);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, ut + 2000.0).Value;
            Assert.Null(unit.EarlierRun);
            Assert.Equal(launchUT, GhostPlaybackLogic.NextLoopLaunchUT(unit, ut + 2000.0), 3);
        }

        // catches: "every 2nd window" pressed with a ship on its way dropping that ship's cargo or paying it again.
        [Fact]
        public void FewerTripsAskedForMidRun_TheRunUnderWayIsStillPaidOnce()
        {
            Route route = OnItsWay(out GhostPlaybackLogic.LoopUnit old, out double loadUT, 0.8);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            double untilUT = unit.EarlierRun.UntilUT, endUT = untilUT + 4.4 * unit.CadenceSeconds;
            List<double> old1 = DockInstants(route, old, loadUT, untilUT), next = DockInstants(route, unit, untilUT, endUT);
            RouteOrchestrator.Tick(loadUT, env);
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, loadUT + 10.0));
            for (double ut = loadUT + 20.0; ut < endUT; ut += 0.05 * unit.CadenceSeconds)
                RouteOrchestrator.Tick(ut, env);
            Assert.Equal(Show(old1.Concat(next.Where((_, i) => i % 2 == 0))), Show(Delivered()));
        }

        // catches: the same on a flight from a moon, whose older clock ran at the route's own interval: going back
        // to that save, with or without "every 2nd window" pressed since, dropped the ship under way.
        [Theory]
        [MemberData(nameof(Routes))]
        public void GoingBackToASaveFromBeforeTheChange_PaysEveryShape_AlsoWithFewerTripsSince(string fixture, double[] stopsAt)
        {
            var bad = new List<string>();
            Route seed = EarlierRoute(fixture, stopsAt);
            GhostPlaybackLogic.LoopUnit old = Earlier(seed);
            double first = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT), run = old.SpanEndUT - old.SpanStartUT;
            foreach (bool fewer in new[] { false, true })
                foreach (double at in new[] { 0.02 * run, 0.4 * run, 5.0 * old.CadenceSeconds + 0.75 * run })
                {
                    double loadUT = first + at;
                    Route route = SaveAt105AndLoad(seed, old, loadUT);
                    Route saved = Route.DeserializeFrom(Saved(route));
                    GhostPlaybackLogic.EarlierLoopRun earlier = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value.EarlierRun;
                    if (earlier == null)
                        continue;
                    List<double> due = DockInstants(route, old, loadUT, earlier.UntilUT);
                    double laterUT = earlier.UntilUT + 1.4 * old.CadenceSeconds;
                    RouteOrchestrator.Tick(loadUT, env);
                    TickAll(laterUT);
                    if (fewer)
                        Assert.True(RouteCadence.ApplyMultiplier(route, 2, laterUT));
                    RouteEventLog.RemoveWhere(e => e.UT > loadUT, "rewind");
                    RouteRewindClassifier.ResetCycleStateForRewind(route, loadUT);
                    RouteLoadReconcile.RestoreLoopPositionFromSave(new[] { route }, new[] { saved }, loadUT, loadUT, out _, out _);
                    for (int i = 0; i <= 20; i++)
                        RouteOrchestrator.Tick(loadUT + i / 20.0 * (earlier.UntilUT - loadUT), env);
                    TickAll(earlier.UntilUT + 1.0);
                    if (Show(Delivered()) != Show(due))
                        bad.Add($"fewer={fewer} at={at.ToString("R", IC)} got {Show(Delivered())} due {Show(due)}");
                }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // catches: "every 2nd window" pressed with a ship on its way from a moon doubling the interval of the clock
        // that ship was started on, so it vanished or landed at another date.
        [Theory]
        [MemberData(nameof(Routes))]
        public void FewerTripsAskedForMidRun_EveryShapeLandsWhenItWasDue(string fixture, double[] stopsAt)
        {
            var bad = new List<string>();
            Route seed = EarlierRoute(fixture, stopsAt);
            GhostPlaybackLogic.LoopUnit old = Earlier(seed);
            double first = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT);
            foreach (double at in new[] { 0.2, 1.2, 3.2 })
                foreach (bool reload in new[] { false, true })
                {
                    double loadUT = first + at * old.CadenceSeconds;
                    Route route = SaveAt105AndLoad(seed, old, loadUT);
                    GhostPlaybackLogic.EarlierLoopRun earlier = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value.EarlierRun;
                    if (earlier == null || !(earlier.UntilUT > loadUT + 100.0))
                        continue;
                    List<double> due = DockInstants(route, old, loadUT, earlier.UntilUT);
                    RouteOrchestrator.Tick(loadUT, env);
                    RouteCadence.ApplyMultiplier(route, 2, loadUT + 10.0);
                    if (reload)
                        route = Reload(loadUT + 20.0);
                    for (int i = 1; i <= 20; i++)
                        RouteOrchestrator.Tick(loadUT + 20.0 + i / 20.0 * (earlier.UntilUT - loadUT - 20.0), env);
                    TickAll(earlier.UntilUT + 1.0);
                    if (Show(Delivered()) != Show(due))
                        bad.Add($"reload={reload} at={at.ToString("R", IC)} got {Show(Delivered())} due {Show(due)}");
                    Assert.Equal(RouteCadence.DeriveDispatchInterval(2, route.RunSeconds), route.DispatchInterval, 3);
                }
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        // catches: "every 2nd window" never reaching the interval of a route that is switched off and on while a run
        // on the older timing is under way, in the reply to the press or in the save (lane IR-18,
        // todo ROUTE-INTERVAL-KEPT-AFTER-HAND-OVER).
        [Theory]
        [InlineData("duna-direct-recorded", true)]
        [InlineData("duna-direct-recorded", false)]
        [InlineData("interbody-route-recorded", true)]
        [InlineData("interbody-route-recorded", false)]
        public void FewerTripsAskedForAroundASwitchOffAndOn_TheIntervalIsTheNewOne(string fixture, bool whileOff)
        {
            Route seed = EarlierRoute(fixture, 0.8);
            GhostPlaybackLogic.LoopUnit old = Earlier(seed);
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT) + 0.4 * (old.SpanEndUT - old.SpanStartUT);
            Route route = SaveAt105AndLoad(seed, old, loadUT);
            RouteOrchestrator.Tick(loadUT, env);
            Assert.NotNull(RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value.EarlierRun);
            double wanted = 2.0 * route.RunSeconds;
            if (!whileOff)
                Assert.True(RouteCadence.ApplyMultiplier(route, 2, loadUT + 1.0));
            Assert.True(RouteOrchestrator.TryPause(route, loadUT + 2.0));
            if (whileOff)
            {
                Assert.True(RouteCadence.ApplyMultiplier(route, 2, loadUT + 3.0));
                Assert.Equal(wanted, route.DispatchInterval, 3);
            }
            Assert.True(RouteOrchestrator.TryActivate(route, loadUT + 4.0));
            Assert.Equal(wanted, route.DispatchInterval, 3);
            RouteOrchestrator.Tick(loadUT + 5.0, env);
            Assert.Equal(wanted, Reload(loadUT + 6.0).DispatchInterval, 3);
        }

        // catches: a route whose recording went missing during the older run and came back years later paying every
        // window in between; a route that stood still owes its newest dock alone.
        [Theory]
        [InlineData("duna-direct-recorded", 5.5)]
        [InlineData("interbody-route-recorded", 5.5)]
        [InlineData("duna-direct-recorded", 0.8)]
        public void ASourceLostDuringTheOlderRun_OwesOneDockWhenItComesBack(string fixture, double cadencesLater)
        {
            Route seed = EarlierRoute(fixture, 0.8);
            GhostPlaybackLogic.LoopUnit old = Earlier(seed);
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT) + 0.4 * (old.SpanEndUT - old.SpanStartUT);
            Route route = SaveAt105AndLoad(seed, old, loadUT);
            RouteOrchestrator.Tick(loadUT, env);
            route.TransitionTo(RouteStatus.MissingSourceRecording, "test");
            double backUT = loadUT + cadencesLater * old.CadenceSeconds;
            RouteOrchestrator.Tick(backUT - 1.0, env);
            Assert.Empty(Delivered());
            route.TransitionTo(RouteStatus.Active, "test");
            RouteOrchestrator.MarkCursorSeedPending(route, "source-recovered");
            TickAll(backUT);
            Assert.Single(Delivered());
            Assert.True(route.HasBackingClock && !route.CursorSeedPending);
        }

        // catches: a route from a moon paused in the older run and activated later dropping its first run when the
        // game jumps over it: the marker of the older clock was still on.
        [Theory]
        [MemberData(nameof(Routes))]
        public void PausedInTheOlderRunAndActivatedLater_PaysFromTheFirstNewLaunch(string fixture, double[] stopsAt)
        {
            Route seed = EarlierRoute(fixture, stopsAt);
            GhostPlaybackLogic.LoopUnit old = Earlier(seed);
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT) + 0.3 * (old.SpanEndUT - old.SpanStartUT);
            Route route = SaveAt105AndLoad(seed, old, loadUT);
            RouteOrchestrator.Tick(loadUT, env);
            RouteOrchestrator.TryPause(route, loadUT + 1.0);
            if (route.Status != RouteStatus.Paused)
                return;
            route = Reload(loadUT + 2.0);
            double activeUT = loadUT + 2.3 * old.CadenceSeconds;
            Assert.True(RouteOrchestrator.TryActivate(route, activeUT));
            RouteOrchestrator.Tick(activeUT, env);
            route = Reload(activeUT + 1.0);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, activeUT + 1.0).Value;
            Assert.Null(unit.EarlierRun);
            double endUT = activeUT + 2.5 * unit.CadenceSeconds;
            TickAll(endUT);
            Assert.Equal(Show(DockInstants(route, unit, activeUT, endUT)), Show(Delivered()));
        }
    }
}
