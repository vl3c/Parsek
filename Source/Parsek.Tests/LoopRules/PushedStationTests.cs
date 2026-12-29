using System;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    // A station pushed by up to 5 m/s (docs/dev/route-and-loop-rules.md, "When a station counts as moved"), on whole computed flights.
    [Collection("Sequential")]
    public class PushedStationTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private LoopWorld world;

        public PushedStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // Every station the flight meets is pushed once its recordings are over.
        private LoopFlight Pushed(string name, bool route, double metersPerSecond, bool across)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            foreach (uint pid in world.StationPids.ToList())
            {
                if (world.StationOnSurface(pid))
                    continue;
                OrbitSegment o = world.StationOrbit(pid);
                double most = Math.Min(metersPerSecond, metersPerSecond / 5.0 * 0.05 * Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis));
                world.BurnStation(pid, f.NowUT, across ? 0.0 : most, 0.0, across ? most : 0.0);
            }
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            return f;
        }

        // The whole rule for the player: it goes on, docks with the real station and leaves from it, and nothing jumps.
        [Theory]
        [InlineData("kerbin-station-ground-station", false)]
        [InlineData("kerbin-three-stations", true)]
        [InlineData("mun-station-ground-station", false)]
        [InlineData("mun-station-ground-station", true)]
        [InlineData("kerbin-ground-ike-station", false)]
        [InlineData("kerbin-ground-ike-station", true)]
        [InlineData("kerbin-ground-duna-station-base", true)]
        [InlineData("kerbin-duna-station-and-back", false)]
        [InlineData("kerbin-ike-tilted-station-and-back", false)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", false)]
        public void APushOf5MetersPerSecond_StopsNothingAndIsFollowed(string name, bool route)
        {
            LoopFlight f = Pushed(name, route, 5.0, across: false);
            Assert.False(route && RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _), name);
            AuditResult a = RuleAudit.Run(f, 2);
            output.WriteLine(a.Table());
            Assert.Equal(2, a.Launches.Count);
            Assert.InRange(a.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(a.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APushSideways_IsFollowedToo(bool route)
        {
            LoopFlight f = Pushed("mun-station-ground-station", route, 5.0, across: true);
            AuditResult a = RuleAudit.Run(f, 2);
            Assert.Equal(2, a.Launches.Count);
            Assert.InRange(a.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
        }

        [Fact]
        public void APushOfTwiceThat_HoldsARoute()
        {
            LoopFlight f = Pushed("mun-station-ground-station", true, 10.0, across: false);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
        }

        // Launches between planets and to a moon time one dock of each stay. Over a long one the pushed station gains so much that no
        // coast joins the flown path from it, so a loop flies to the station as recorded, whole; a route's ship is drawn at the real one.
        [Theory]
        [InlineData("mun-minmus-stations-and-home")]
        [InlineData("mun-station-base-station-home")]
        public void ALoopWithALongStayAtAPushedStation_FliesToTheRecordedOne(string name)
        {
            LoopFlight f = Pushed(name, false, 5.0, across: false);
            Assert.NotEmpty(StationsAsFlown.ReadAsRecorded(f.Mission.Id) ?? new uint[0]);
            AuditResult a = RuleAudit.Run(f, 2);
            output.WriteLine(a.Table());
            Assert.Equal(2, a.Launches.Count);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
        }

        // The same loop with its stations left alone meets the real ones.
        [Fact]
        public void ALoopWithALongStayAtAStationLeftAlone_MeetsTheRealOne()
        {
            LoopFlight f = Pushed("mun-station-base-station-home", false, 0.0, across: false);
            Assert.Null(StationsAsFlown.ReadAsRecorded(f.Mission.Id));
            Assert.InRange(RuleAudit.Run(f, 2).Worst(LoopEventKind.Dock), 0.0, 5.0);
        }
    }
}
