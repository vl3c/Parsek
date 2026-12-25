using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A supply route from the ground up to a station and on to another planet holds while that station is away, and
    // loses no launch when it is back in time.
    [Collection("Sequential")]
    public class RouteStationAwayTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly Endpoints endpoints = new Endpoints();

        public RouteStationAwayTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.SetClockRate(1.0);
            RouteEventLog.ResetForTesting();
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private sealed class Endpoints : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private void Ticks(double from, double to, double step)
        {
            RouteOrchestrator.SetClockRate(1000.0);
            for (double ut = from; ut < to + step; ut += step)
            {
                world.ClockUT = Math.Min(ut, to);
                RouteOrchestrator.Tick(world.ClockUT, endpoints);
            }
        }

        // catches: a clock without the station while it is away, which docks there millions of seconds earlier, so the next
        // run counts as missed although the station is back before its lift-off.
        [Theory]
        [InlineData(0.45, true)]
        [InlineData(0.8, true)]
        [InlineData(0.8, false)]
        [InlineData(0.95, true)]
        public void AwayBetweenTwoLaunches_CostsNoRun(double share, bool moved)
        {
            LoopFlight f = ForgedFlights.Play(world, ForgedFlights.Make(world, "kerbin-ground-station-duna-station"), true);
            Assert.True(f.Refusal == null, f.Refusal);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double>(due.Resources), OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            RouteEventLog.ResetForTesting();
            GhostPlaybackLogic.LoopUnit u = f.Unit;
            Assert.NotNull(u.MoonLaunch?.Climb);
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Kerbin");
            OrbitSegment there = world.StationOrbit(pid), higher = there;
            higher.semiMajorAxis += 5000.0;
            double first = u.LaunchUTForCycle(0), away = first + share * (u.LaunchUTForCycle(1) - first), step = 0.02 * u.CadenceSeconds;
            Ticks(f.NowUT, away, step);
            if (moved)
                world.AddStation(pid, null, "moved", higher);
            else
                world.RemoveStation(pid);
            Ticks(away + 1.0, away + 21600.0, 3000.0);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            world.AddStation(pid, null, "back", there);
            Ticks(away + 21601.0, u.LaunchUTForCycle(2) - 1000.0, step);
            Assert.Equal((2, 0), ((int)f.Route.CompletedCycles, (int)f.Route.SkippedCycles));
        }
    }
}
