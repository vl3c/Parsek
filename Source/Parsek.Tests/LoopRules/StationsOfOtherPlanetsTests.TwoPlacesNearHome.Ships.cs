using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Tests.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // The two ships of a route whose two stations near home line up seldom: the ships of two windows may leave the first
    // station at one instant, and wait docked at the second for a window each. The launch check tells them apart.
    public partial class StationsOfOtherPlanetsTests
    {
        private const string Fuel = "LiquidFuel";
        private const double OneLoad = 100.0;

        // catches: neither ship sent where there is room or cargo for one, a second one drawn that brings nothing, and both sent
        // on "Send once".
        [Theory]
        [InlineData(9, 9, "steps", 2)]
        [InlineData(9, 9, "reload", 2)]
        [InlineData(9, 9, "jump", 2)]
        [InlineData(1, 9, "steps", 1)]
        [InlineData(1, 9, "reload", 1)]
        [InlineData(1, 9, "jump", 1)]
        [InlineData(9, 1, "steps", 1)]
        [InlineData(9, 1, "reload", 1)]
        [InlineData(9, 9, "once", 1)]
        public void TwoShipsThatLeaveTogether_AreCheckedOneAfterTheOther(int rooms, int loads, string how, int sent)
        {
            RouteFillUntilFullTests.Reset(); // a test before may have left its own deliveries
            LoopFlight f = Fly(true, TwoStops("planet, moon", "Ike", 0.0, 0.0));
            GhostPlaybackLogic.LoopUnit unit = f.Unit.OfFlight(f.EveryShip);
            LaunchTimings all = unit.Launches;
            int first = Enumerable.Range(0, 40).First(k => all.LaunchUT(k + 1) - all.LaunchUT(k) < 1.0);
            double leaves = all.LaunchUT(first), from = leaves - 1000.0, until = all.EndUT(first + 1) + 1000.0;
            Assert.InRange(all.LaunchUT(first + 1) - leaves, 0.009, 0.011);
            Assert.InRange(all.WindowUT(first + 1) - all.WindowUT(first), 0.9 * all.StepSeconds, 1.1 * all.StepSeconds);

            Route route = f.Route;
            uint origin = route.Origin.VesselPersistentId, end = route.Stops.Last().Endpoint.VesselPersistentId;
            RouteFillUntilFullTests.World tanks = TanksFor(route, origin, end, rooms, loads);
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            try
            {
                // The launches before are done.
                route.LastObservedLoopCycleIndex = first - 1;
                route.Stops.ForEach(s => s.LastFiredCycleIndex = first - 1);
                RouteOrchestrator.Tick(from, tanks);
                route.PauseAfterCurrentCycle = how == "once";
                var times = new List<double> { until };
                if (how != "jump")
                {
                    times.AddRange(Enumerable.Range(1, 499).Select(i => from + (until - from) * i / 500.0));
                    times.AddRange(Enumerable.Range(-6, 16).Select(i => leaves + i / 2.0));
                }
                foreach (double ut in times.OrderBy(t => t))
                {
                    RouteOrchestrator.Tick(ut, tanks);
                    if (ut > leaves + 0.1 && ut < all.EndUT(first) && how != "jump")
                    {
                        Assert.True(IsDrawn(first), "the first ship is not drawn at " + (ut - leaves).ToString("F0", IC));
                        Assert.Equal(sent == 2, IsDrawn(first + 1));
                    }
                    if (how == "reload")
                    {
                        var node = new ConfigNode("ROUTE");
                        RouteCodec.SerializeInto(route, node);
                        RouteStore.RemoveRoute(route.Id);
                        RouteStore.AddRoute(route = RouteCodec.DeserializeFrom(node));
                    }

                    bool IsDrawn(long launch)
                    {
                        var mission = new Mission("m", "t", "m");
                        RouteLaunchGate.HoldsBack(route, mission, ut);
                        return !mission.StayedHome(all.WindowUT(launch), MissionLoopUnitBuilder.HeldLaunchTolerance(unit));
                    }
                }
            }
            finally
            {
                RouteFillUntilFullTests.Reset();
                RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            }
            Assert.Equal(sent * OneLoad, tanks[end], 3);
            Assert.Equal((loads - sent) * OneLoad, tanks[origin], 3);
        }

        private RouteFillUntilFullTests.World TanksFor(Route route, uint origin, uint end, int rooms, int loads)
        {
            route.CostManifest = new Dictionary<string, double> { { Fuel, OneLoad } };
            foreach (RouteStop s in route.Stops)
            {
                s.DeliveryManifest = s.PickupManifest = null;
                s.InventoryDeliveryManifest = s.InventoryPickupManifest = null;
            }
            route.Stops.Last().DeliveryManifest = new Dictionary<string, double> { { Fuel, OneLoad } };
            var tanks = new RouteFillUntilFullTests.World();
            foreach (uint pid in world.StationPids)
                tanks.Place(pid, pid == origin ? OneLoad * loads : 0.0, OneLoad * (pid == end ? rooms : 1000));
            return tanks;
        }
    }
}
