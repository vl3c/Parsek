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
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly LoopWorld world;
        private readonly Env env = new Env();

        public RouteRules107HandOverTests()
        {
            ParsekLog.ResetTestOverrides();
            Reset();
            world = LoopWorld.Stock();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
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
                ForgedFlight forged = ForgedFlights.Make(world, name);
                forged.PutInStore();
                f = LoopFlight.FromStore(world, forged.Name);
            }
            else
                f = LoopFlight.Fixture(world, name);
            var route = new Route
            {
                Id = "route-107", Name = name, Status = RouteStatus.Active, IsKscOrigin = true,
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
    }
}
