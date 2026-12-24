using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A supply route from the launch pad to a Mun base (<see cref="MoonTurn"/>) through the real route tick:
    /// every run lands its cargo once, at the dock of the flight that is drawn, however the time passes.
    /// </summary>
    [Collection("Sequential")]
    public class MoonRouteTickTests : IDisposable
    {
        private const string RouteId = "11112222-3333-4444-5555-666677778888";
        private const double ActivatedUT = 60000.0;
        private const double TickSeconds = 97.0;
        private readonly MoonSystemBodies bodies = new MoonSystemBodies();
        private readonly List<string> lines = new List<string>();
        private double startUT, dockUT, endUT;

        public MoonRouteTickTests() => Reset();

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            OptimizerRepeatPassSweepTests.Reset();
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        private sealed class OpenEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static Route Only => RouteStore.CommittedRoutes.Single();

        // The route over mun-landing-recorded, its last stop where the ship lands, the others before it.
        private Route NewRoute(int stops)
        {
            Reset();
            Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(
                Path.Combine(FixtureCorpus.HarnessSavesRoot(), "mun-landing-recorded")) > 0);
            RecordingTree tree = RecordingStore.CommittedTrees[0];
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, env, owed) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double>(owed.Resources), OriginVesselPid = 0 };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, env, cycleId, stop, completes) => RouteEventLog.Add(
                new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            List<Recording> flown = RecordingStore.CommittedRecordings.Where(r => r.TreeId == tree.Id && !r.IsDebris).ToList();
            startUT = flown.Min(r => r.StartUT);
            endUT = flown.Max(r => r.EndUT);
            dockUT = endUT - 1.0;
            var route = new Route
            {
                Id = RouteId, Name = "Mun base", IsKscOrigin = true, Status = RouteStatus.Paused,
                BackingMissionTreeId = tree.Id, RecordedDockUT = dockUT, DispatchInterval = endUT - startUT,
                TransitDuration = endUT - startUT,
                CostManifest = new Dictionary<string, double> { ["Ore"] = 5.0 * stops },
                Stops = Enumerable.Range(0, stops).Select(i => new RouteStop
                {
                    Endpoint = new RouteEndpoint { IsSurface = true, BodyName = "Mun", VesselPersistentId = 77u + (uint)i },
                    RecordedDockUT = dockUT - 300.0 * (stops - 1 - i),
                    DeliveryManifest = new Dictionary<string, double> { ["Ore"] = 5.0 },
                }).ToList(),
            };
            RouteStore.AddRoute(Copy(route));
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            return Only;
        }

        private static Route Copy(Route route)
        {
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            return Route.DeserializeFrom(node);
        }

        private static void Reload(double ut)
        {
            Route saved = Copy(Only);
            List<RouteEvent> events = RouteEventLog.Events.ToList();
            RouteStore.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteEventLog.ResetForTesting();
            events.ForEach(e => RouteEventLog.Add(e));
            StationLaunchCommitment.ResetForLoad();
            RouteStore.AddRoute(saved);
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, ut);
        }

        private static void Tick(double ut) => RouteOrchestrator.Tick(ut, new OpenEnv());

        // Time from one UT to another, in the way named; at the end what one tick left owed.
        private static void Pass(string way, double fromUT, double toUT)
        {
            double step = way == "warp" ? 90001.0 : way == "one-jump" ? toUT - fromUT : TickSeconds;
            int n = 0;
            Tick(fromUT);
            for (double ut = fromUT + step; ut < toUT; ut += step)
            {
                Tick(ut);
                if (way == "reloads" && ++n % 71 == 0)
                    Reload(ut);
            }
            for (int i = 0; i < 60; i++)
                Tick(toUT);
        }

        private static List<string> Delivered() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered)
            .Select(e => e.HistoryUT.ToString("F0", CultureInfo.InvariantCulture) + "@" + e.RouteStopIndex).ToList();

        private static string At(double ut, int stop = 0) => ut.ToString("F0", CultureInfo.InvariantCulture) + "@" + stop;

        // The docks of a chain's flights in (from, to], as the flights are drawn.
        private List<string> Docks(MissionRelaunchSchedule schedule, double fromUT, double toUT)
        {
            var docks = new List<string>();
            for (double launchUT = schedule.NextLaunchAfter(fromUT - (endUT - startUT) - 1.0);
                launchUT <= toUT; launchUT = schedule.NextLaunchAfter(launchUT))
                foreach (RouteStop stop in Only.Stops)
                {
                    double ut = launchUT + stop.RecordedDockUT - startUT;
                    if (ut > fromUT && ut <= toUT)
                        docks.Add(At(ut, Only.Stops.IndexOf(stop)));
                }
            return docks;
        }

        private static GhostPlaybackLogic.LoopUnit Unit(double ut) => RouteOrchestrator.ResolveLoopUnit(Only, ut).Value;

        // catches: a run to the Mun base lost or paid twice by a long warp, a time jump or a load on the way.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void EveryRunLandsItsCargoOnce_HoweverTheTimePasses(int stops)
        {
            double untilUT = ActivatedUT + 12.0 * 25504.0;
            foreach (string way in new[] { "ticks", "reloads", "warp", "one-jump" })
            {
                Assert.True(RouteOrchestrator.TryActivate(NewRoute(stops), ActivatedUT));
                MissionRelaunchSchedule chain = Unit(ActivatedUT).RelaunchSchedule;
                Assert.IsType<MoonTurn>(chain.LadderGrid);
                List<string> expected = Docks(chain, ActivatedUT, untilUT);
                Assert.True(expected.Count >= 10 * stops);
                Pass(way, ActivatedUT, untilUT);
                Assert.Equal(way + " " + string.Join(" ", expected), way + " " + string.Join(" ", Delivered()));
            }
        }

        // catches: the ship on its way to the Mun base when the save is first loaded with today's timing
        // dropped, paid twice, or followed by a launch before it has landed; a time jump over the end of
        // that run losing the runs after it; a save on the way taking today's launches for the older clock's.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void ARunUnderWay_LandsOnTheClockItWasStartedOn_ThenEveryStepIsFlown(int stops)
        {
            var bad = new List<string>();
            int underWay = 0;
            foreach (double at in new[] { -40000.0, 100.0, 13934.0, 22900.0, 23300.0, 60000.0 })
            {
                string expected = null;
                foreach (string way in new[] { "ticks", "reloads", "warp", "one-jump" })
                {
                    Route route = NewRoute(stops);
                    route.LoopAnchorUT = 1.0;
                    route.TransitionTo(RouteStatus.Active, "test");
                    Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                        RouteBackingMission.BuildMission(route, ActivatedUT), RecordingStore.CommittedTrees,
                        RecordingStore.CommittedRecordings, 30.0, bodies, ParsekSettings.LandingBodyAlignmentMode, false,
                        out GhostPlaybackLogic.LoopUnit old));
                    Assert.Null(old.RelaunchSchedule?.LadderGrid);
                    double third = Enumerable.Range(0, 2).Aggregate(
                        GhostPlaybackLogic.NextLoopLaunchUT(old, ActivatedUT), (ut, _) => GhostPlaybackLogic.NextLoopLaunchUT(old, ut + 1.0));
                    double loadUT = third + at, untilUT = loadUT + 9.0 * 25504.0;
                    foreach (RouteStop stop in route.Stops)
                        stop.LastFiredCycleIndex = RouteLoopClock.DockCycleIndexAt(old, stop.RecordedDockUT, loadUT);
                    route.LastObservedLoopCycleIndex = route.Stops.Min(s => s.LastFiredCycleIndex);
                    if (route.Stops.Max(s => s.LastFiredCycleIndex) > route.LastObservedLoopCycleIndex)
                        RouteEventLog.Add(new RouteEvent
                            { Type = RouteEventType.RouteDispatched, UT = loadUT, RouteId = RouteId, RouteCycleId = "cycle-0", RouteStopIndex = 0 });
                    Reload(loadUT);
                    if (expected == null)
                    {
                        GhostPlaybackLogic.LoopUnit unit = Unit(loadUT);
                        Assert.IsType<MoonTurn>(unit.RelaunchSchedule.LadderGrid);
                        Assert.NotNull(unit.EarlierRun);
                        double handOverUT = unit.EarlierRun.UntilUT;
                        List<string> due = new List<string>();
                        if (handOverUT > loadUT)
                        {
                            underWay++;
                            foreach (RouteStop stop in Only.Stops)
                                if (third + stop.RecordedDockUT - startUT > loadUT)
                                    due.Add(At(third + stop.RecordedDockUT - startUT, Only.Stops.IndexOf(stop)));
                        }
                        Assert.True(unit.RelaunchSchedule.FirstLaunchUT >= handOverUT);
                        due.AddRange(Docks(unit.RelaunchSchedule, unit.RelaunchSchedule.FirstLaunchUT, untilUT));
                        Assert.True(due.Count >= 7 * stops, string.Join(" ", due));
                        expected = string.Join(" ", due);
                    }
                    Pass(way, loadUT, untilUT);
                    string got = string.Join(" ", Delivered());
                    if (got != expected)
                        bad.Add(way + " load=launch+" + at + "\n  got      " + got + "\n  expected " + expected);
                    if (Unit(untilUT).EarlierRun != null || !Only.CountsLaunchChain)
                        bad.Add(way + " load=launch+" + at + " is not settled on today's clock");
                }
            }
            Assert.InRange(underWay, 3, 5);
            Assert.True(bad.Count == 0, string.Join("\n", bad.Take(8)));
        }

        // catches: the ship on its way at the save dropped by a rewind or Re-Fly to that save, because the
        // player had changed how often the route flies since.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARewindOverAChangeOfTheInterval_KeepsTheRunInTheAir(bool goBack)
        {
            Assert.True(RouteOrchestrator.TryActivate(NewRoute(1), ActivatedUT));
            double launchUT = Unit(ActivatedUT).RelaunchSchedule.NextLaunchAfter(ActivatedUT);
            double savedUT = launchUT + 10000.0, landsUT = launchUT + dockUT - startUT;
            Pass("ticks", ActivatedUT, savedUT);
            Route saved = Copy(Only);
            Assert.True(RouteCadence.ApplyMultiplier(Only, 2, savedUT + 10.0));
            Pass("ticks", savedUT + 20.0, landsUT + 60000.0);
            Assert.Contains(At(landsUT), Delivered());

            StationLaunchCommitment.ResetForLoad();
            double backUT = goBack ? savedUT - 15.0 : savedUT;
            if (goBack)
            {
                RewindContext.SetRewindSaveRoutes(new[] { saved }, savedUT);
                RouteLoadReconcile.ReconcileAtGoBackRewind(backUT, RewindContext.RewindSaveRoutes, RewindContext.RewindSaveClockUT);
            }
            else
                ReconciliationBundle.Restore(ReconciliationBundle.Capture(), savedUT, new[] { saved }, savedUT);
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            Assert.Empty(Delivered());
            Assert.Equal(2, Only.CadenceMultiplier);
            Pass("ticks", backUT + 1.0, landsUT + 4.0 * 25504.0);
            Assert.Equal(At(landsUT), Delivered()[0]);
            Assert.Equal(Delivered().Distinct(), Delivered());
            MissionRelaunchSchedule chain = Unit(landsUT).RelaunchSchedule;
            Assert.InRange(chain.NextLaunchAfter(launchUT + 1.0) - launchUT, 2.0 * (endUT - startUT) - 1.0, 3.0 * 25504.0);
        }
    }
}
