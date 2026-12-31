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
                double most = Math.Sign(metersPerSecond) * Most(pid, Math.Abs(metersPerSecond));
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
        [InlineData("kerbin-two-stations-base", 0.5)]
        [InlineData("kerbin-ground-two-stations-base", 0.85)]
        [InlineData("kerbin-ground-two-stations", 0.3)]
        [InlineData("kerbin-ground-two-stations", 0.5)]
        [InlineData("kerbin-ground-two-stations", 0.85)]
        [InlineData("kerbin-ground-two-stations-back", 0.3)]
        [InlineData("kerbin-ground-two-stations-back", 0.5)]
        [InlineData("kerbin-ground-two-stations-back", 0.85)]
        [InlineData("kerbin-two-stations-ground-station", 0.5)]
        [InlineData("kerbin-two-stations-ground-station", 0.85)]
        [InlineData("kerbin-ground-station-ground-station", 0.6)]
        public void AShipOnItsWay_FliesOnWhenItsStationsArePushed(string name, double part)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            Assert.True(f.Refusal == null, f.Refusal);
            LaunchTable.Launch second = LaunchTable.First(f.Unit, 2)[1];
            double takes = f.Unit.RelaunchSchedule.TryGetLaunchTiming(second.Cycle, out LaunchTimingEntry timing)
                ? timing.EffectiveSpanSeconds : f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            double now = world.ClockUT = second.UT + part * takes;
            Vector3d was = ShipAt(f, now);
            foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                world.BurnStation(pid, now, Most(pid, 5.0), 0.0, 0.0);
            Assert.InRange((ShipAt(f, now) - was).magnitude, 0.0, 5.0);
        }

        // catches: whether the way to the Mun is aimed read off the present orbit of the station there, in what says that a flight is
        // the same one: a push then took the launches that had left for those of another flight, and the ship jumped 250 km.
        [Theory]
        [InlineData(0.002)]
        [InlineData(0.05)]
        [InlineData(0.6)]
        public void APushOfTheMunStationAcross_MovesNoShipOnItsWayToAnotherPlanet(double part)
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-station-mun-station-duna-orbit", false);
            Assert.True(f.Refusal == null, f.Refusal);
            LaunchTable.Launch second = LaunchTable.First(f.Unit, 2)[1];
            Assert.True(f.Unit.RelaunchSchedule.TryGetLaunchTiming(second.Cycle, out LaunchTimingEntry timing));
            double now = world.ClockUT = second.UT + part * timing.EffectiveSpanSeconds;
            Vector3d was = ShipAt(f, now);
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Mun");
            world.BurnStation(pid, now, 0.0, 0.0, Most(pid, 5.0));
            Assert.InRange((ShipAt(f, now) - was).magnitude, 0.0, 5.0);
            Assert.Equal(second.UT, LaunchTable.First(f.Unit, 2)[1].UT, 0);
        }

        // A ship docked for some laps when its station is pushed stays on that station, leaves with it, and docks with the next
        // one, though neither station's orbit of today says that the ship met it when it docked.
        [Fact]
        public void AShipDockedWhenItsStationIsPushed_LeavesWithItAndDocksWithTheNextOne()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-two-stations", false);
            Assert.True(f.Refusal == null, f.Refusal);
            LoopStationApproachPlan first = f.Unit.StationApproach, next = first.Next;
            double UTOf(long launch, double recordedUT)
            {
                Assert.True(f.Unit.Launches.TryGetEventUT(launch, recordedUT, out double liveUT));
                return liveUT;
            }
            double DockedSeconds(long launch) => UTOf(launch, first.DockedHoldEndUT) - UTOf(launch, first.DockUT);
            long docked = LaunchTable.First(f.Unit, 12).Select(l => l.Cycle).OrderByDescending(DockedSeconds).First();
            double UT(double recordedUT) => UTOf(docked, recordedUT);
            double now = world.ClockUT = UT(first.DockedHoldEndUT) - 120.0;
            f.BuildAgain(now);
            foreach (uint pid in world.StationPids.ToList())
                world.BurnStation(pid, now, 5.0, 0.0, 0.0);
            f.BuildAgain(now);
            Assert.False(f.Unit.Launches.TryGetActiveStationLeftover(now, first.LaterDock, out _, out _), "docked for " + DockedSeconds(docked) + " s");
            Assert.Null(f.Unit.EarlierRun);
            void Beside(uint pid, double ut)
            {
                ProbeGhost ship = new ReplayProbe(f).Flight(ut).First(g => g.Placed && g.Cycle == docked);
                Assert.Equal(pid, ship.Beside);
                Assert.InRange((ship.Pos - world.StationPos(pid, ut)).magnitude, 0.0, 100.0);
            }
            Beside(first.StationPid, now);
            Beside(first.StationPid, now + 100.0);
            Beside(next.StationPid, UT(next.DockUT) + 30.0);
        }

        // catches: a ship docked at its last station that goes to a ghost of it on the recorded orbit, hundreds of km from the station
        // that was nudged before, when that one is moved out of reach. It goes on with a ghost from where it is.
        [Theory]
        [InlineData("kerbin-two-stations", 30.0)]
        [InlineData("kerbin-three-stations", 30.0)]
        [InlineData("kerbin-two-stations-ground", 100.0)]
        [InlineData("kerbin-ground-two-stations", 30.0)]
        [InlineData("kerbin-ground-two-stations-back", 30.0)]
        public void AShipDockedWhenItsLastStationIsMovedAway_StaysAboutWhereItIs(string name, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, false, 3.0, across: false);
            LoopStationApproachPlan last = f.Unit.StationApproach;
            while (last.Next != null)
                last = last.Next;
            long launch = LaunchTable.First(f.Unit, 4)[3].Cycle;
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockUT, out double docksUT));
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockedHoldEndUT, out double leavesUT));
            double now = world.ClockUT = docksUT + 0.6 * (leavesUT - docksUT);
            Vector3d was = ShipAt(f, now);
            foreach (uint pid in world.StationPids.ToList())
                world.BurnStation(pid, now, metersPerSecond, 0.0, 0.0);
            Assert.InRange((ShipAt(f, now) - was).magnitude, 0.0, 10e3);
        }

        // catches: a ship docked at a ghost of its last station that jumps, by up to 550 km, to the real one when that comes back to
        // its orbit at another place of its lap.
        [Theory]
        [InlineData("kerbin-two-stations")]
        [InlineData("kerbin-three-stations")]
        [InlineData("kerbin-two-stations-ground")]
        [InlineData("kerbin-ground-two-stations")]
        [InlineData("kerbin-ground-two-stations-back")]
        public void AShipDockedAtAGhostOfItsStation_StaysThere_WhenTheRealOneComesBack(string name)
        {
            LoopFlight f = Pushed(name, false, 0.0, across: false);
            LoopStationApproachPlan last = f.Unit.StationApproach;
            while (last.Next != null)
                last = last.Next;
            uint station = last.StationPid;
            OrbitSegment was = world.StationOrbit(station);
            world.PushStation(station, 1.3);
            f.BuildAgain(f.NowUT);
            long launch = LaunchTable.First(f.Unit, 4)[3].Cycle;
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockUT, out double docksUT));
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockedHoldEndUT, out double leavesUT));
            double now = world.ClockUT = docksUT + 0.6 * (leavesUT - docksUT);
            foreach (double degrees in new[] { 1.0, 10.0, 60.0 })
            {
                world.AddStation(station, null, "moved", was);
                world.PushStation(station, 1.3);
                LoopFlight.ForgetBuilds();
                Vector3d at = ShipAt(f, now);
                world.AddStation(station, null, "back", was);
                world.DriftStation(station, degrees);
                double steps = (ShipAt(f, now) - at).magnitude;
                output.WriteLine(degrees + ": " + steps);
                Assert.InRange(steps, 0.0, 10.0);
            }
        }

        private static Vector3d ShipAt(LoopFlight f, double now)
        {
            f.BuildAgain(now);
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(now));
            ProbeGhost ship = new ReplayProbe(f).Flight(now).First(g => g.Placed);
            f.SetUnit(built);
            return ship.Pos;
        }

        // The whole rule for the player: it goes on, docks with the real station and leaves from it, and nothing jumps.
        [Theory]
        [InlineData("kerbin-station-ground-station", false)]
        [InlineData("kerbin-two-stations-base", false)]
        [InlineData("kerbin-two-stations-base", true)]
        [InlineData("kerbin-ground-two-stations-base", true)]
        [InlineData("kerbin-ground-two-stations-back", false)]
        [InlineData("kerbin-ground-two-stations-back", true)]
        [InlineData("kerbin-two-stations-ground-station", false)]
        [InlineData("kerbin-two-stations-ground-station", true)]
        [InlineData("kerbin-ground-station-ground-station", false)]
        [InlineData("kerbin-ground-station-ground-station", true)]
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
            AssertFollowed(Pushed(name, route, 5.0, across: false), name, route);
        }

        private void AssertFollowed(LoopFlight f, string name, bool route)
        {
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

        // Farther than a push of 5 m/s, and still within what the ships' coasts reach. Each flight once ran with a jump of many km:
        // aimed before a wait in orbit, a start station the ship leaves without a coast, no launch at all, a second dock that the pushed
        // orbit of the first station was too stretched for, and a slide straight through the Mun.
        [Theory]
        [InlineData("kerbin-ground-two-stations", false, 10.0)]
        [InlineData("mun-station-mun-base", true, -10.0)]
        [InlineData("minmus-station-kerbin-station-and-back", true, -10.0)]
        [InlineData("kerbin-two-stations-mun-station", true, 10.0)]
        [InlineData("kerbin-two-duna-stations", true, 10.0)]
        [InlineData("kerbin-duna-station-ike-station", true, 10.0)]
        [InlineData("mun-station-base-station-home", true, -10.0)]
        public void APushOf10MetersPerSecond_IsFollowedByACoastOrASlide(string name, bool route, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, route, metersPerSecond, across: false);
            AssertFollowed(f, name, route);
        }

        // The second and third: within reach where the ship leaves the station, beyond it where the ship comes back to it. Such a route
        // went on with a launch in 140 years.
        [Theory]
        [InlineData("mun-station-ground-station", 40.0)]
        [InlineData("kerbin-station-minmus-base-and-back", 20.0)]
        [InlineData("mun-station-mun-base-and-back", 20.0)]
        public void APushFartherThanTheShipReaches_HoldsARoute(string name, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, true, metersPerSecond, across: false);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out StationLoopReading reading));
            output.WriteLine(reading.HowFarOff);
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
