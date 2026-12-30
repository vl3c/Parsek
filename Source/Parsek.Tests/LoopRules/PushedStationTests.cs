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
                double most = Most(pid, metersPerSecond);
                world.BurnStation(pid, f.NowUT, across ? 0.0 : most, 0.0, across ? most : 0.0);
            }
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            return f;
        }

        private double Most(uint pid, double metersPerSecond)
        {
            OrbitSegment o = world.StationOrbit(pid);
            return Math.Min(metersPerSecond, metersPerSecond / 5.0 * 0.05 * Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis));
        }

        // catches: the ship of a loop that is somewhere else, or gone, the moment the player docks with its station and pushes it: its
        // launches, or how it is aimed at a moon, are others by the new orbit.
        [Theory]
        [InlineData("kerbin-ground-mun-station", 0.85)]
        [InlineData("kerbin-ground-station-mun-station", 0.5)]
        [InlineData("kerbin-ground-station-mun-station", 0.85)]
        [InlineData("kerbin-ground-synchronous-station", 0.5)]
        [InlineData("kerbin-two-stations", 0.5)]
        public void AShipOnItsWay_FliesOnWhenItsStationsArePushed(string name, double part)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            Assert.True(f.Refusal == null, f.Refusal);
            LaunchTable.Launch second = LaunchTable.First(f.Unit, 2)[1];
            double takes = f.Unit.RelaunchSchedule.TryGetLaunchTiming(second.Cycle, out LaunchTimingEntry timing)
                ? timing.EffectiveSpanSeconds : f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            double now = world.ClockUT = second.UT + part * takes;
            Vector3d ShipNow()
            {
                f.BuildAgain(now);
                GhostPlaybackLogic.LoopUnit built = f.Unit;
                f.SetUnit(built.At(now));
                ProbeGhost ship = new ReplayProbe(f).Flight(now).First(g => g.Placed);
                f.SetUnit(built);
                return ship.Pos;
            }
            Vector3d was = ShipNow();
            foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                world.BurnStation(pid, now, Most(pid, 5.0), 0.0, 0.0);
            Assert.InRange((ShipNow() - was).magnitude, 0.0, 5.0);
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
        [InlineData("kerbin-station-mun-station-low-orbit-same-station", true)]
        [InlineData("kerbin-station-duna-ground-kerbin-second-station", false)]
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
