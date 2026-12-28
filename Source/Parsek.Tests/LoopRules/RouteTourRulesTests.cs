using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The rules for trips past other planets that came with 1.0.7 (a big burn far from any planet stays, a moon on a stretched
    /// orbit is met) on a supply route: the same as a loop's, for a running route from its next launch on
    /// (<see cref="Route.Rules107FromUT"/>; owner 2026-12-23 21:04, "at once, from the next launch"). Its deliveries are counted
    /// by launches, so none that has left may change its number or its time.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTourRulesTests : IDisposable
    {
        // Later than the launches the tests ask of 1.0.6; what 1.0.6 flew is searched for up to this date.
        private const double LaterUT = 1.4e8;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public RouteTourRulesTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static Stop[] Way(string name) => name == "burn"
            ? new[] { Pad, Stop.FlyBy("Eve", 120e3), Stop.BurnOnTheWay("Sun", 1100.0, 0.5), Stop.Station("M", "Moho", 80e3) }
            : new[] { Pad, Stop.FlyBy("Ike", 20e3), Stop.Station("D", "Dres", 80e3) };

        private LoopFlight Route(string name)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Way(name));
            made.Name = name;
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = ForgedFlights.Play(world, made, true);
            Assert.Null(l.Refusal);
            return l;
        }

        private static List<double> First(LoopFlight l, int count) => LaunchTable.First(l.Unit, count).Select(x => x.UT).ToList();

        // catches: a route created today that leaves the burn out, or that passes Ike beside where it is.
        [Theory]
        [InlineData("burn", "farBurn=")]
        [InlineData("ike", "moonOnlyPassed=aimed")]
        public void ARouteCreatedToday_FollowsTheRules(string name, string said)
        {
            LoopFlight l = Route(name);
            Assert.Contains(log, x => x.Contains(" tour=") && x.Contains(said));
            Assert.DoesNotContain(log, x => x.Contains("asOf106Until="));
            AuditResult audit = RuleAudit.Run(l, 2);
            Assert.True(audit.WorstEdgeFraction < 0.001 && audit.WorstJump < 200.0 && audit.Worst(LoopEventKind.Dock) < 5.0, audit.Table());
        }

        // LoopFlight.Reload without its cursors, for which it looks four launches ahead: seconds of search that nothing here reads.
        private LoopFlight Loaded(LoopFlight l, double ut)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(l.Route, node);
            Route saved = RouteCodec.DeserializeFrom(node);
            RouteLoadReconcile.CountTodaysTimingFrom(new[] { saved }, ut);
            RouteStore.ResetForTesting();
            RouteStore.AddRoute(saved);
            LoopFlight.ForgetBuilds();
            LoopFlight.ForgetSearches();
            return new LoopFlight
            {
                World = world, Name = l.Name, Tree = l.Tree, Trees = l.Trees, Committed = l.Committed, NowUT = ut,
                Route = saved, Mission = RouteBackingMission.BuildMission(saved, ut),
            }.Build();
        }

        // A route of 1.0.6 whose first ship is under way as the save loads.
        private LoopFlight RouteThatRan(out double leftUT, out double loadUT)
        {
            LoopFlight l = Route("burn");
            // The save of 1.0.6 says nothing of the date.
            l.Route.Rules107FromUT = double.NaN;
            l.Mission.RouteRules107FromUT = LaterUT;
            leftUT = First(l.Build(), 1)[0];
            loadUT = leftUT + 0.4 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            Assert.True(loadUT < LaterUT);
            l.Route.RunsTodaysTiming = true;
            return Loaded(l, loadUT);
        }

        // catches: a running route of 1.0.6 whose ship under way changes its times, or whose launches are counted anew, so that a
        // delivery is made twice or lost.
        [Fact]
        public void ARunningRouteOf106_FinishesItsRun_AndCountsOn()
        {
            LoopFlight l = RouteThatRan(out double leftUT, out double loadUT);
            Assert.Equal(loadUT, l.Route.Rules107FromUT);
            List<LaunchTable.Launch> now = LaunchTable.First(l.Unit, 2);
            Assert.Equal(new long[] { 0, 1 }, now.Select(x => x.Cycle));
            Assert.Equal(leftUT, now[0].UT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, loadUT, out double flyingUT, out double endUT));
            Assert.Equal(leftUT, flyingUT, 3);
            Assert.True(now[1].UT >= endUT);
        }

        // catches: a route that keeps the old rules for good; one created today that has some of the old launches.
        [Fact]
        public void TheRulesChangeTheFirstLaunch_OnARouteThatDidNotRun()
        {
            LoopFlight l = Route("burn");
            double today = First(l, 1)[0];
            l.Mission.RouteRules107FromUT = LaterUT;
            Assert.True(Math.Abs(First(l.Build(), 1)[0] - today) > 86400.0);
            l.Mission.RouteRules107FromUT = l.Mission.LoopAnchorUT;
            Assert.Equal(today, First(l.Build(), 1)[0]);
        }

        // catches: a save of today read as one of 1.0.6, and the other way round; a date from a time that a rewind took back.
        [Fact]
        public void TheDate_IsSaved_AndGivenToAnOlderSaveAlone()
        {
            Route Loaded(double date, double clockUT)
            {
                var node = new ConfigNode("ROUTE");
                RouteCodec.SerializeInto(new Route { Id = "r", BackingMissionTreeId = "t", Rules107FromUT = date, LoopAnchorUT = 100.0, Stops = new List<RouteStop> { new RouteStop() } }, node);
                Assert.Equal(!double.IsNaN(date), node.HasValue("rules107FromUT"));
                Route read = RouteCodec.DeserializeFrom(node);
                RouteLoadReconcile.CountTodaysTimingFrom(new[] { read }, clockUT);
                return read;
            }
            Assert.Equal(0.0, new Route().Rules107FromUT);
            // Never switched on: it has no launch, and switching it on puts it on today's rules.
            var idle = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(new Route { Id = "r", BackingMissionTreeId = "t" }, idle);
            Assert.False(idle.HasValue("rules107FromUT"));
            Assert.Equal(0.0, Loaded(0.0, 500.0).Rules107FromUT);
            Assert.Equal(300.0, Loaded(300.0, 500.0).Rules107FromUT);
            Assert.Equal(500.0, Loaded(double.NaN, 500.0).Rules107FromUT);
            Assert.Equal(500.0, Loaded(900.0, 500.0).Rules107FromUT);
        }
    }
}
