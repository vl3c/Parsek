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

        // What the route hands over, and when.
        private void HandOver(List<(int Stop, double UT)> into)
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double>(due.Resources), OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
            {
                into.Add((stop, ut));
                RouteEventLog.Add(new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            };
            RouteEventLog.ResetForTesting();
        }

        // catches: a clock without the docked wait while the station is away, which hands the next stop's cargo over at once.
        [Theory]
        [InlineData("a moon", 0, "moved", false)]
        [InlineData("a moon", 0, "gone", false)]
        [InlineData("a moon", 0, "moved", true)]
        [InlineData("a moon", 0, "gone", true)]
        [InlineData("a second station", 0, "moved", false)]
        [InlineData("a second station", 0, "gone", true)]
        [InlineData("a second station", 1, "moved", false)]
        [InlineData("a second station", 1, "gone", false)]
        [InlineData("a second station", 1, "moved", true)]
        [InlineData("a second station", 1, "gone", true)]
        [InlineData("a station round the moon", 0, "moved", true)]
        [InlineData("a station round the moon", 0, "gone", false)]
        [InlineData("a station round the moon", 1, "moved", false)]
        [InlineData("a station round the moon", 1, "gone", false)]
        [InlineData("a station round the moon", 1, "moved", true)]
        [InlineData("a station round the moon", 1, "gone", true)]
        public void AwayWhileTheShipWaitsDocked_TheRunKeepsItsTimes(string waitsFor, int which, string how, bool backSoon)
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577),
                Stop.Station("D", "Duna", waitsFor == "a second station" ? 200e3 : 60e3),
                waitsFor == "a moon" ? Stop.AtBase("Ike Base", "Ike")
                    : waitsFor == "a second station" ? Stop.Station("E", "Duna", 230e3) : Stop.Station("E", "Ike", 50e3)), true);
            Assert.True(f.Refusal == null, f.Refusal);
            var got = new List<(int Stop, double UT)>();
            HandOver(got);
            GhostPlaybackLogic.LoopUnit u = f.Unit;
            const int run = 1;
            double wait = u.ArrivalTurnSource.SecondWait.Seconds(run);
            Assert.InRange(wait, 600.0, 1e6);
            double Live(double recordedUT) => GhostPlaybackLogic.LiveUTAfterArrivalHold(
                u, run, GhostPlaybackLogic.CompressSpanUT(recordedUT, u.LoiterCuts) - u.SpanStartUT);
            double stands = Live(u.ArrivalTurnSource.SecondWait.StandUT), away = stands + 0.3 * wait;
            double lands = Live(f.Trip().Stops[1].DockUT) + wait;
            Assert.True(lands > stands + wait);
            Ticks(f.NowUT, away - 3000.0, 0.01 * u.CadenceSeconds);
            Ticks(away - 2900.0, away, 100.0);
            int before = got.Count;
            uint pid = which == 0 ? u.ReaimPlan.Value.ArrivalStationPid : u.ReaimPlan.Value.NextStation.Pid;
            OrbitSegment there = world.StationOrbit(pid), higher = there;
            higher.semiMajorAxis *= 1.5;
            world.RemoveStation(pid);
            if (how == "moved")
                world.AddStation(pid, null, how, higher);
            Ticks(away + 1.0, away + 301.0, 50.0);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            if (backSoon)
                world.AddStation(pid, null, "back", there);
            Ticks(away + 302.0, lands - 60.0, 50.0);
            Assert.Equal(before, got.Count);
            Assert.Equal(!backSoon, RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            Ticks(lands - 50.0, lands + 60.0, 5.0);
            Assert.Equal(before + 1, got.Count);
            Assert.InRange(got[before].UT, lands - 10.0, lands + 10.0);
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
            HandOver(new List<(int Stop, double UT)>());
            GhostPlaybackLogic.LoopUnit u = f.Unit;
            Assert.NotNull(u.MoonLaunch?.Climb);
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Kerbin");
            OrbitSegment there = world.StationOrbit(pid), higher = there;
            higher.semiMajorAxis += 200000.0; // farther than the ship can follow it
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

        // catches: the same on a flight with several stops before another planet: while one station was away its clock was another
        // launch method's, and the cargo for Duna was handed over at once, half a flight early.
        [Theory]
        [InlineData("kerbin-two-stations-duna-station", 0, false)]
        [InlineData("kerbin-two-stations-duna-station", 1, true)]
        [InlineData("kerbin-station-minmus-base-duna-station", 0, true)]
        [InlineData("kerbin-station-minmus-base-duna-station", 1, false)]
        public void AwayOnTheWayToAnotherPlanet_TheRunKeepsItsTimes(string name, int which, bool backSoon)
        {
            LoopFlight f = ForgedFlights.Play(world, name, true);
            Assert.True(f.Refusal == null, f.Refusal);
            var got = new List<(int Stop, double UT)>();
            HandOver(got);
            LaunchTable.Launch launch = LaunchTable.First(f.Unit, 1)[0];
            Assert.True(f.Unit.RelaunchSchedule.TryGetLaunchTiming(launch.Cycle, out LaunchTimingEntry timing));
            double takes = timing.EffectiveSpanSeconds, away = launch.UT + 0.5 * takes, step = takes / 400.0;
            uint pid = world.StationPids.Where(p => !world.StationOnSurface(p)).ElementAt(which);
            OrbitSegment there = world.StationOrbit(pid), higher = there;
            higher.semiMajorAxis *= 1.5;
            Ticks(f.NowUT, away, step);
            Assert.Equal(2, got.Count);
            world.AddStation(pid, null, "moved", higher);
            Ticks(away + 1.0, launch.UT + 0.7 * takes, step);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            if (backSoon)
                world.AddStation(pid, null, "back", there);
            Ticks(launch.UT + 0.7 * takes + 1.0, launch.UT + takes - 2.0 * step, step);
            Assert.Equal(2, got.Count);
            Ticks(launch.UT + takes - 2.0 * step, launch.UT + takes + 2.0 * step, step);
            Assert.Equal(3, got.Count);
            Assert.Equal(0, (int)f.Route.SkippedCycles);
        }

        // catches: a clock that is another launch method's while the first of two stations round one moon is away: the cargo for the second one
        // is then handed over at another time, or the run is left out.
        [Theory]
        [InlineData("kerbin-two-mun-stations", true)]
        [InlineData("kerbin-two-mun-stations", false)]
        [InlineData("kerbin-mun-station-ground-station", true)]
        public void AwayAfterItsDock_TheNextStationOfTheMoonGetsItsCargoInTime(string name, bool backSoon)
        {
            LoopFlight f = ForgedFlights.Play(world, name, true);
            Assert.True(f.Refusal == null, f.Refusal);
            var got = new List<(int Stop, double UT)>();
            HandOver(got);
            LaunchTable.Launch launch = LaunchTable.First(f.Unit, 1)[0];
            Assert.True(f.Unit.RelaunchSchedule.TryGetLaunchTiming(launch.Cycle, out LaunchTimingEntry timing));
            double takes = timing.EffectiveSpanSeconds, step = takes / 1000.0, at = f.NowUT;
            while (got.Count == 0 && at < launch.UT + takes)
                Ticks(at += step, at, step);
            Assert.Single(got);
            uint pid = world.StationPids.First(p => world.StationBody(p) == "Mun");
            OrbitSegment there = world.StationOrbit(pid), higher = there;
            higher.semiMajorAxis *= 1.5;
            world.AddStation(pid, null, "moved", higher);
            double back = at + 0.5 * (launch.UT + takes - at);
            Ticks(at + 1.0, back, step);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            if (backSoon)
                world.AddStation(pid, null, "back", there);
            Ticks(back + 1.0, launch.UT + takes - 2.0 * step, step);
            Assert.Single(got);
            Ticks(launch.UT + takes - 2.0 * step, launch.UT + takes + 2.0 * step, step);
            Assert.Equal(2, got.Count);
            Assert.Equal(0, (int)f.Route.SkippedCycles);
        }

        // catches: the cargo of a ship whose station was pushed while it is on its way handed over when the new launches dock, not when the
        // ship is seen to: 15 days too early at a second station of Dres, where the ship waits docked for it, or hours too late.
        [Theory]
        [InlineData("pad D:Dres:30 E:Dres:50:3", 2, -200.0, 5.0)]
        [InlineData("pad D:Dres:30 E:Dres:50:3", 2, -200.0, -2.0)]
        [InlineData("pad D:Duna:60 E:Duna:100:3", 1, 600.0, 5.0)]
        [InlineData("pad K:Kerbin:150:5 E:Eve:100", 2, -200.0, 0.1)]
        public void AStationPushedWhileTheShipIsOnItsWay_TheCargoIsHandedOverWhenItDocks(string stops, int docksOrUndocks, double after, double metersPerSecond)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops.Split(' ').Select(StationsInARowTests.StopAt).ToArray());
            made.Name = stops;
            LoopFlight f = ForgedFlights.Play(world, made, true);
            Assert.True(f.Refusal == null, f.Refusal);
            var got = new List<(int Stop, double UT)>();
            HandOver(got);
            AuditResult audit = RuleAudit.Run(f, 1);
            AuditLaunch run = audit.Launches[0];
            double[] Times(params LoopEventKind[] of) => audit.Rows.Where(r => r.Launch == run.Cycle && of.Contains(r.Event.Kind) && !double.IsNaN(r.LiveUT))
                .Select(r => r.LiveUT).OrderBy(ut => ut).ToArray();
            double pushed = Times(LoopEventKind.Dock, LoopEventKind.Undock)[docksOrUndocks] + after;
            double[] docks = Times(LoopEventKind.Dock);
            double step = (run.EndUT - run.LaunchUT) / 500.0;
            Ticks(f.NowUT, pushed, step);
            Assert.Equal(docks.Count(ut => ut <= pushed), got.Count);
            world.BurnStation(world.StationPids.Min(), pushed, metersPerSecond, 0.0, 0.0);
            Ticks(pushed + 1.0, docks.Last() - 120.0, step);
            Assert.Equal(docks.Length - 1, got.Count);
            Ticks(docks.Last() - 100.0, docks.Last() + 120.0, 5.0);
            Assert.Equal(docks.Length, got.Count);
            Assert.InRange(got.Last().UT, docks.Last() - 10.0, docks.Last() + 10.0);
            Ticks(docks.Last() + 121.0, run.EndUT + 20.0 * step, step);
            Assert.Equal(docks.Length, got.Count(g => g.UT < run.EndUT + 120.0));
            Assert.Equal(0, (int)f.Route.SkippedCycles);
        }
    }
}
