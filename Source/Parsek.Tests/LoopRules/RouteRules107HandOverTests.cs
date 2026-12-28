using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A supply route that ran on 1.0.6 when the loop rules of 1.0.7 came (owner ruling 2026-12-23: "A run already under way is
    /// finished as it was started"), through the real save reader, loop builder and route tick; todo
    /// ROUTE-SHIP-JUMPS-AT-THE-UPDATE-PAST-A-MOON.
    /// </summary>
    [Collection("Sequential")]
    public class RouteRules107HandOverTests : IDisposable
    {
        private const string Duna3 = "duna3-landing-stock", PastIke = "kerbin-past-ike-duna-landing";
        // Past Ike to a base on Duna and 1.6e7 s there: a run of 2.2e7 s, with a launch window every 1.96e7 s. So the next ship
        // leaves about 2.7e6 s before the one before it is done.
        private const string LongPastIke = "kerbin-past-ike-duna-base-long";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly LoopWorld world;
        private readonly Env env = new Env();

        public RouteRules107HandOverTests()
        {
            ParsekLog.ResetTestOverrides();
            Reset();
            world = LoopWorld.Stock();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            Arm();
        }

        private void Arm()
        {
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double> { { "LiquidFuel", 10.0 } }, OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                    { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
        }

        public void Dispose()
        {
            Reset();
            world.Dispose();
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.SetClockRate(1.0);
            LoopFlight.ResetProduct();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
        }

        private sealed class Env : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // A route over the flight, with its one dock shortly before the flight ends.
        private Route Over(string name)
        {
            LoopFlight f;
            if (name.Contains("-past-"))
            {
                ForgedFlight forged = name == LongPastIke
                    ? FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Ike", 20e3),
                        Stop.AtBase("Duna Base", "Duna", waitSeconds: 1.6e7))
                    : ForgedFlights.Make(world, name);
                forged.PutInStore();
                f = LoopFlight.FromStore(world, forged.Name);
            }
            else
                f = LoopFlight.Fixture(world, name);
            return Of(f);
        }

        private static Route Of(LoopFlight f)
        {
            var route = new Route
            {
                Id = "route-107", Name = f.Name, Status = RouteStatus.Active, IsKscOrigin = true,
                Origin = new RouteEndpoint { BodyName = "Kerbin", IsSurface = true },
                BackingMissionTreeId = f.Tree.Id, LoopAnchorUT = 1.0, CadenceMultiplier = 1, DispatchInterval = 1000.0, TransitDuration = 1000.0,
                CostManifest = new Dictionary<string, double> { { "LiquidFuel", 10.0 } },
                SourceRefs = new List<RouteSourceRef> { new RouteSourceRef { RecordingId = f.Tree.Recordings.Keys.First(), TreeId = f.Tree.Id } },
            };
            GhostPlaybackLogic.LoopUnit u = RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value;
            route.DispatchInterval = route.TransitDuration = u.SpanEndUT - u.SpanStartUT;
            route.RecordedDockUT = u.SpanEndUT - 50.0;
            route.Stops = new List<RouteStop>
            {
                new RouteStop
                {
                    RecordedDockUT = -1.0, Endpoint = new RouteEndpoint { VesselPersistentId = 42u, IsSurface = true, BodyName = "Duna" },
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 5.0 } },
                },
            };
            return route;
        }

        // The route's launches as 1.0.6 has them: the rules of 1.0.7 begin long after any time looked at.
        private GhostPlaybackLogic.LoopUnit Of106(Route route)
        {
            Mission mission = RouteBackingMission.BuildMission(route, 1.0);
            mission.LoopRules107FromUT = 1e10;
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, RecordingStore.CommittedTrees, RecordingStore.CommittedRecordings,
                30.0, world.Bodies, ParsekSettings.LandingBodyAlignmentMode, false, out GhostPlaybackLogic.LoopUnit unit));
            LoopFlight.ForgetBuilds();
            return unit.EarlierRun.Unit;
        }

        // Saved by 1.0.6 at that time, every dock passed by then counted, and loaded by this build.
        private static Route SaveAt106AndLoad(Route route, in GhostPlaybackLogic.LoopUnit old, double ut)
        {
            route.LastObservedLoopCycleIndex = RouteLoopClock.DockCycleIndexAt(old, route.RecordedDockUT, ut);
            route.RunsTodaysTiming = true;
            route.BackingCadenceSeconds = old.CadenceSeconds;
            route.BackingPhaseAnchorUT = old.PhaseAnchorUT;
            route.ReaimWindowBasisEngaged = RouteLoopClock.DeriveWindowBasis(old) == RouteWindowBasis.ReaimWindows;
            RouteStore.AddRoute(route);
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            RouteStore.LoadRoutesFrom(node);
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, ut);
            return RouteStore.CommittedRoutes.Single();
        }

        private static List<double> Delivered() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered).Select(e => e.HistoryUT).ToList();

        // catches: the ship under way moved to the new path at the update, paid twice or not at all, and a route that never
        // takes the new path.
        [Theory]
        [InlineData(Duna3)]
        [InlineData(PastIke)]
        public void TheRunUnderWay_EndsOnItsOwnPath_IsPaidOnce_ThenTheRouteTurns(string name)
        {
            Route route = Over(name);
            GhostPlaybackLogic.LoopUnit old = Of106(route);
            Assert.False(old.ReaimPlan.Value.LandingTurnEligible);
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out double endUT));
            double loadUT = launchUT + 0.6 * (endUT - launchUT);
            route = SaveAt106AndLoad(route, old, loadUT);

            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            Assert.False(unit.At(loadUT).ReaimPlan.Value.LandingTurnEligible, "the ship under way is on another path");
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(unit.At(loadUT), loadUT), 1);
            Assert.Equal(endUT, unit.EarlierRun.UntilUT, 1);
            Assert.True(unit.At(endUT + 1.0).ReaimPlan.Value.LandingTurnEligible);

            RouteOrchestrator.SetClockRate(1000.0);
            for (int i = 0; i <= 60; i++)
                RouteOrchestrator.Tick(loadUT + i / 60.0 * (endUT + 100.0 - loadUT), env);
            Assert.Equal(1, Delivered().Count);
            unit = RouteOrchestrator.ResolveLoopUnit(route, endUT + 100.0).Value;
            Assert.Null(unit.EarlierRun);
            Assert.True(unit.ReaimPlan.Value.LandingTurnEligible);
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, endUT);
            Assert.True(nextUT >= endUT, nextUT.ToString("F0", IC));
        }

        // Its ships can not end their runs on the old path yet (todo ROUTES-KEEP-RULES-OF-1-0-6), so the whole route keeps to it.
        // catches: the ships of such a route on the new path at the update; a dock of either lost or paid twice; such a route on
        // the old path for good, though it was started again.
        [Fact]
        public void ARouteWithTwoShipsUnderWay_FliesOnAsItDid_UntilItIsStartedAgain()
        {
            // The docks of four flights' time, by a route saved by 1.0.6 and loaded with two ships under way, or by one left alone.
            List<double> Docks(bool update)
            {
                Reset();
                Arm();
                Route route = Over(LongPastIke);
                RouteStore.AddRoute(route);
                RouteOrchestrator.SetClockRate(1000.0);
                double firstUT = GhostPlaybackLogic.NextLoopLaunchUT(RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value, 1.0), clock = firstUT - 1e6;
                void Fly(double toUT)
                {
                    for (; clock < toUT; clock += 5e5)
                        RouteOrchestrator.Tick(clock, env);
                }
                Fly(firstUT + 2e6);
                GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, clock).Value;
                Assert.Equal(2, unit.Ships.Count);
                double secondUT = unit.Ships.NextLaunchUT(clock);
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(unit.Ships[0], clock, out _, out double firstEndUT));
                Assert.True(secondUT + 2e6 < firstEndUT, string.Format(IC,
                    "the two ships are never under way together: {0:F0}..{1:F0}, next {2:F0}", firstUT, firstEndUT, secondUT));
                Fly(secondUT + 1e6);
                for (int ship = 0; ship < 2; ship++)
                    Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(unit.Ships[ship], clock, out _, out _), "ship " + ship + " is not under way");
                if (update)
                {
                    Assert.True(double.IsNaN(route.LoopRules107FromUT) && !double.IsNaN(route.ShipsFromUT), "no save of 1.0.6 with several ships");
                    route = Load(Saved(), clock);
                    Assert.True(double.IsNaN(route.LoopRules107FromUT));
                    unit = RouteOrchestrator.ResolveLoopUnit(route, clock).Value;
                    Assert.Null(unit.EarlierRun);
                    Assert.Equal(2, unit.Ships.Count);
                    for (int ship = 0; ship < 2; ship++)
                        Assert.False(unit.Ships[ship].ReaimPlan.Value.LandingTurnEligible, "ship " + ship + " is on another path");
                }
                Fly(firstUT + 4.0 * (firstEndUT - firstUT));
                List<double> docks = Delivered();
                if (update)
                {
                    RouteOrchestrator.RestartLoopObservation(route, clock);
                    Assert.Equal(clock, route.LoopRules107FromUT);
                    Assert.True(RouteOrchestrator.ResolveLoopUnit(route, clock).Value.ReaimPlan.Value.LandingTurnEligible);
                }
                return docks;
            }

            List<double> alone = Docks(false), updated = Docks(true);
            Assert.True(alone.Count >= 4, string.Join(" ", alone.Select(d => d.ToString("F0", IC))));
            Assert.Equal(alone.Select(d => d.ToString("F0", IC)), updated.Select(d => d.ToString("F0", IC)));
        }

        // Under way on the launch after the first, at that part of it, on 1.0.6.
        private Route UnderWay(string name, double part, out GhostPlaybackLogic.LoopUnit old, out double launchUT, out double endUT, out double loadUT)
        {
            Route route = Over(name);
            old = Of106(route);
            launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out endUT));
            loadUT = launchUT + part * (endUT - launchUT);
            return SaveAt106AndLoad(route, old, loadUT);
        }

        private static ConfigNode Saved()
        {
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            return node;
        }

        private static Route Load(ConfigNode node, double ut)
        {
            RouteStore.ResetForTesting();
            RouteStore.LoadRoutesFrom(node);
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, ut);
            LoopFlight.ForgetBuilds();
            return RouteStore.CommittedRoutes.Single();
        }

        // catches: a dock paid twice or lost when the time jumps over the end of the old run, or when the game is saved and
        // loaded on the way; a loaded route that takes a later date and finishes a run on the old path again.
        [Theory]
        [InlineData(Duna3, false)]
        [InlineData(Duna3, true)]
        [InlineData(PastIke, false)]
        [InlineData(PastIke, true)]
        public void EveryDockIsPaidOnce_OverAJumpOrReloads(string name, bool reloads)
        {
            Route route = UnderWay(name, 0.6, out _, out _, out double endUT, out double loadUT);
            Assert.Equal(loadUT, route.LoopRules107FromUT);
            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(loadUT, env);
            if (reloads)
            {
                double midUT = 0.5 * (loadUT + endUT);
                RouteOrchestrator.Tick(midUT, env);
                route = Load(Saved(), midUT);
                Assert.Equal(loadUT, route.LoopRules107FromUT);
                Assert.Equal(endUT, RouteOrchestrator.ResolveLoopUnit(route, midUT).Value.EarlierRun.UntilUT, 1);
                RouteOrchestrator.Tick(endUT + 100.0, env);
                Assert.Equal(1, Delivered().Count);
                route = Load(Saved(), endUT + 100.0);
                Assert.Null(RouteOrchestrator.ResolveLoopUnit(route, endUT + 100.0).Value.EarlierRun);
            }
            GhostPlaybackLogic.LoopUnit turned = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(turned, endUT);
            // The ship may wait at Duna's edge, so the run is longer than the recorded one.
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(turned, nextUT + 1.0, out _, out double landedUT));
            double docksUT = landedUT + 1.0;
            for (int i = 0; i < 20; i++)
                RouteOrchestrator.Tick(docksUT, env);
            Assert.Equal(2, Delivered().Count);
            Assert.Equal(route.LoopAnchorUT, route.LoopRules107FromUT);
        }

        // catches: a load that goes back to a save of 1.0.6 and leaves the date ahead of the clock, or behind on the kept route.
        [Fact]
        public void BackInASaveFromBeforeTheUpdate_TheRunIsFinishedAgain()
        {
            Route route = UnderWay(Duna3, 0.6, out _, out double launchUT, out double endUT, out double loadUT);
            Route saved = RouteCodecCopy(route);
            saved.LoopRules107FromUT = double.NaN;
            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(loadUT, env);
            RouteOrchestrator.Tick(endUT + 100.0, env);
            Assert.True(route.LoopRules107FromUT >= endUT);

            RouteRewindClassifier.ResetCycleStateForRewind(route, loadUT);
            RouteLoadReconcile.RestoreLoopPositionFromSave(new[] { route }, new[] { saved }, loadUT, loadUT, out _, out _);
            Assert.Equal(loadUT, route.LoopRules107FromUT);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            Assert.Equal(endUT, unit.EarlierRun.UntilUT, 1);
            Assert.False(unit.At(loadUT).ReaimPlan.Value.LandingTurnEligible);
        }

        private static Route RouteCodecCopy(Route route)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            return RouteCodec.DeserializeFrom(node);
        }

        // catches: a route made or started again on this build that first flies a run by the rules of 1.0.6.
        [Fact]
        public void ARouteStartedOnThisBuild_TurnsFromItsFirstLaunch_AlsoAfterALoad()
        {
            Route route = Over(Duna3);
            RouteStore.AddRoute(route);
            double startUT = 1e7;
            RouteOrchestrator.RestartLoopObservation(route, startUT);
            for (int i = 0; i < 2; i++)
            {
                GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, startUT + 1.0).Value;
                Assert.Null(unit.EarlierRun);
                Assert.True(unit.ReaimPlan.Value.LandingTurnEligible);
                Assert.Equal(startUT, route.LoopRules107FromUT);
                route = Load(Saved(), startUT + 5e7);
            }
        }

        // catches: the date of a save without one, ahead of the clock, or before the route's start.
        [Theory]
        [InlineData(100.0, double.NaN, 500.0, 500.0)]
        [InlineData(100.0, 300.0, 500.0, 300.0)]
        [InlineData(100.0, 100.0, 500.0, 100.0)]
        [InlineData(100.0, 900.0, 500.0, 500.0)]
        [InlineData(900.0, 900.0, 500.0, 900.0)]
        [InlineData(900.0, double.NaN, 500.0, 900.0)]
        [InlineData(400.0, 300.0, 500.0, 500.0)]
        public void TheDate_IsTheSaves_OrTheLoadedClock(double anchorUT, double savedUT, double clockUT, double expected)
            => Assert.Equal(expected, RouteLoadReconcile.RulesOf107From(
                new Route { LoopAnchorUT = anchorUT, LoopRules107FromUT = savedUT }, clockUT));

        // catches: a route of 1.0.6 with several ships that gets a date at the load; one of 1.0.7 with several that loses its own.
        [Theory]
        [InlineData(double.NaN, double.NaN)]
        [InlineData(100.0, 100.0)]
        [InlineData(300.0, 300.0)]
        public void WithSeveralShips_OnlyADateItHasIsKept(double savedUT, double expected)
            => Assert.Equal(expected, RouteLoadReconcile.RulesOf107From(
                new Route { LoopAnchorUT = 100.0, LoopRules107FromUT = savedUT, ShipsFromUT = 200.0 }, 500.0));

        // catches: a changed interval that puts the ship under way of a route without a date on another path.
        [Theory]
        [InlineData(double.NaN, double.NaN)]
        [InlineData(100.0, 300.0)]
        [InlineData(200.0, 300.0)]
        [InlineData(400.0, 400.0)]
        public void AMovedAnchor_TakesTheDateAlong_ExceptOneAheadOfIt_AndGivesNone(double fromUT, double expected)
        {
            var route = new Route { LoopAnchorUT = 100.0, LoopRules107FromUT = fromUT };
            route.MoveLoopAnchor(300.0);
            Assert.Equal(300.0, route.LoopAnchorUT);
            Assert.Equal(expected, route.LoopRules107FromUT);
        }

        // catches: a flight past several planets whose old launches meet Ike at the update, or whose new ones do not; launches
        // counted anew, so that a dock is paid twice or not at all.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlightPastIkeAndAnotherPlanet_KeepsTheLaunchesItHad_AndMeetsIkeAfterThem(bool lands)
        {
            Stop pad = Stop.Ground("Kerbin", -0.0972, -74.5577), ike = Stop.FlyBy("Ike", 20e3);
            ForgedFlight f = lands ? FlightForge.Forge(world, 1e5, false, pad, ike, Stop.Ground("Duna"), Stop.Ground("Kerbin"))
                : FlightForge.Forge(world, 1e5, false, pad, ike, Stop.Orbit("Dres", 50e3));
            f.Name = "past-ike";
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, f.Name);
            Route route = Of(l);
            LoopFlight Built(double ut)
            {
                LoopFlight.ForgetBuilds();
                l.NowUT = ut;
                l.Mission = RouteBackingMission.BuildMission(route, ut);
                l.Build();
                Assert.True(l.Refusal == null, l.Refusal);
                return l;
            }
            // As a route of 1.0.6. A date far ahead would have every launch before it searched for.
            route.LoopRules107FromUT = double.NaN;
            List<LaunchTable.Launch> old = LaunchTable.First(Built(1.0).Unit, 2);
            double loadUT = old[1].UT + 0.1 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            route.LastObservedLoopCycleIndex = RouteLoopClock.DockCycleIndexAt(l.Unit, route.RecordedDockUT, loadUT);
            route.RunsTodaysTiming = true;
            RouteStore.AddRoute(route);
            route = Load(Saved(), loadUT);
            Assert.Equal(loadUT, route.LoopRules107FromUT);

            AuditResult audit = RuleAudit.Run(Built(loadUT), 4);
            Assert.Equal(old.Select(x => x.UT), audit.Launches.Take(2).Select(x => x.LaunchUT));
            double Edge(AuditLaunch launch) => audit.Of(LoopEventKind.Edge).Where(r => r.Launch == launch.Cycle).Max(r => r.SphereFraction);
            Assert.True(Edge(audit.Launches[1]) > 0.01, audit.Table());
            Assert.True(audit.Launches.Skip(2).All(x => Edge(x) < 0.001), audit.Table());

            RouteOrchestrator.SetClockRate(1000.0);
            // A launch that waits for its next window at Duna takes longer than the recorded flight.
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, audit.Launches[2].LaunchUT + 1.0, out _, out double homeUT));
            for (int i = 0; i <= 40; i++)
                RouteOrchestrator.Tick(loadUT + i / 40.0 * (homeUT + 1.0 - loadUT), env);
            Assert.Equal(2, Delivered().Count);
            Assert.Equal(loadUT, route.LoopRules107FromUT);
        }
    }
}
