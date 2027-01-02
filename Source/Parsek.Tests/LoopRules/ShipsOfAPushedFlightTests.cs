using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A flight that waits docked for a moon before it leaves for another planet has a ship in every transfer window, and how many
    // are under way at once hangs on the longest of its waits. A station pushed by up to 5 m/s changes that number: a ship under
    // way ends its run as it left all the same (docs/dev/route-and-loop-rules.md, "The limit").
    [Collection("Sequential")]
    public class ShipsOfAPushedFlightTests : IDisposable
    {
        private const string DunaIkeKerbin = "duna-station-ike-station-kerbin-station", IkeDunaKerbin = "I:Ike:60 D:Duna:100 K:Kerbin:150", DunaIkeEve = "D:Duna:100 I:Ike:59.5 E:Eve:100";
        private const string TwoKerbinDuna = "kerbin-two-stations-on-one-orbit-duna-station";
        private readonly LoopWorld world;
        private readonly Endpoints endpoints = new Endpoints();

        public ShipsOfAPushedFlightTests()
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

        private LoopFlight Fly(string name, bool route)
        {
            LoopFlight f;
            if (name.Contains(" "))
            {
                ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, name.Split(' ').Select(StationsInARowTests.StopAt).ToArray());
                made.Name = name;
                f = ForgedFlights.Play(world, made, route);
            }
            else
                f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private static LoopFlight Ship(LoopFlight f, int ship) => ship == 0 ? f : f.FurtherShip(ship);

        private static List<Vector3d> Drawn(LoopFlight f, double now)
            => Enumerable.Range(0, f.Ships).SelectMany(ship => PushedStationTests.ShipsDrawn(Ship(f, ship), now).Values).ToList();

        private uint StationOf(string body) => world.StationPids.Single(p => world.StationBody(p) == body);

        // The windows of the first launches of all ships after the one a push finds under way, counted from `firstDepartureUT`.
        private static List<long> WindowsFlown(LoopFlight f, double firstDepartureUT, double fromUT, int launches)
        {
            var windows = new List<long>();
            for (int ship = 0; ship < f.Ships; ship++)
            {
                GhostPlaybackLogic.LoopUnit u = Ship(f, ship).Unit;
                ReaimWindowPlanner.ReaimWindowSchedule plan = u.ReaimSchedule.Value;
                for (int k = 0; k < launches; k++)
                    if (u.Launches.LaunchUT(k) >= (u.EarlierRun?.UntilUT ?? fromUT))
                        windows.Add((long)Math.Round((plan.FirstDepartureUT + k * u.CadenceSeconds + u.MoonLaunch.DepartureOffsetSeconds(k) - firstDepartureUT) / plan.SynodicPeriodSeconds));
            }
            return windows.OrderBy(w => w).ToList();
        }

        // catches: a push that leaves the flight with fewer ships, so that two of the three under way vanish; one that gives it more, after
        // which the launches are others'; and, for a loop, two ships sent into one window after any push while the next window gets none.
        [Theory]
        [InlineData(DunaIkeKerbin, true, "Duna", 30.0, 0.9, 3)]
        [InlineData(DunaIkeKerbin, false, "Duna", 30.0, 0.9, 3)]
        [InlineData(DunaIkeKerbin, true, "Ike", 3000.0, 0.9, 3)]
        [InlineData(DunaIkeKerbin, false, "Kerbin", 30.0, 0.9, 3)]
        [InlineData(DunaIkeEve, true, "Ike", 3000.0, 0.1, 3)]
        [InlineData(DunaIkeEve, false, "Ike", 3000.0, 0.1, 3)]
        public void AStationIsPushed_EveryShipUnderWayFliesOn(string name, bool route, string body, double meters, double part, int shipsAfter)
        {
            LoopFlight f = Fly(name, route);
            double firstDepartureUT = f.Unit.ReaimSchedule.Value.FirstDepartureUT, window = f.Unit.ReaimSchedule.Value.SynodicPeriodSeconds;
            double now = f.Unit.Launches.LaunchUT(0) + part * window;
            world.ClockUT = now;
            f.BuildAgain(now);
            List<Vector3d> was = Drawn(f, now);
            Assert.Equal(name == DunaIkeKerbin ? 2 : 1, was.Count);
            world.ShiftStation(StationOf(body), now, meters);
            PushedStationTests.Build(f, now);
            List<Vector3d> drawn = Drawn(f, now);
            Assert.Equal(was.Count, drawn.Count);
            foreach (Vector3d ship in was)
                Assert.InRange(drawn.Min(d => (d - ship).magnitude), 0.0, 5000.0);
            Assert.Equal(shipsAfter, f.Ships);
            List<long> windows = WindowsFlown(f, firstDepartureUT, now, 4).Take(8).ToList();
            Assert.Equal(Enumerable.Range(0, 8).Select(i => windows[0] + i), windows);
            Assert.InRange(windows[0], 0, was.Count); // none is left out after those under way
        }

        // catches: the cargo of a lost ship never handed over, or handed over twice, by the one that took its window too; and a ship that
        // has yet to leave found docked at the Moon's station after the push (body Ike, 1.3), its cargo handed over at a time long past.
        [Theory]
        [InlineData(DunaIkeEve, "Ike", -3.0, 0.3, false)]
        [InlineData(DunaIkeEve, "Ike", -3.0, 0.3, true)]
        [InlineData(DunaIkeEve, "Ike", -3.0, 1.3, false)]
        [InlineData(DunaIkeEve, "Ike", -3.0, 1.3, true)]
        [InlineData(DunaIkeKerbin, "Ike", 5.0, 0.3, true)]
        [InlineData(IkeDunaKerbin, "Duna", -0.03, 0.3, false)]
        [InlineData(IkeDunaKerbin, "Duna", -0.03, 0.3, true)]
        public void AStationIsPushed_EveryWindowIsDeliveredOnce(string name, string body, double metersPerSecond, double part, bool reloaded)
        {
            LoopFlight f = Fly(name, true);
            var got = new List<(int Stop, double UT)>();
            TakeDeliveries(got);
            GhostPlaybackLogic.LoopUnit first = f.Unit;
            double window = first.ReaimSchedule.Value.SynodicPeriodSeconds, launchUT = first.Launches.LaunchUT(0);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(first, launchUT + 1.0, out _, out double endUT));
            double pushed = launchUT + part * (endUT - launchUT), step = (endUT - launchUT) / 300.0;
            Ticks(f.NowUT, pushed, step);
            int before = got.Count;
            world.BurnStation(StationOf(body), pushed, metersPerSecond, 0.0, 0.0);
            Ticks(pushed + 1.0, pushed + 1.0 + step, step);
            if (reloaded)
                SaveAndLoad(pushed + 1.0 + step);
            Ticks(pushed + 2.0 + step, launchUT + 5.0 * window, step);
            Assert.All(got.Skip(before), g => Assert.True(g.UT >= pushed - step, "handed over at a time before the push"));
            Assert.Contains(got, g => g.Stop == 1 && Math.Abs(g.UT - endUT) < step); // the run that was under way
            for (int stop = 0; stop < 2; stop++)
            {
                double[] at = got.Where(g => g.Stop == stop).Select(g => g.UT).OrderBy(ut => ut).ToArray();
                Assert.InRange(at.Length, 4, 7);
                // Each window has its own departure to the last stop, and how long the ships wait before that differs.
                for (int i = 1; stop == 1 && i < at.Length; i++)
                    Assert.InRange((at[i] - at[i - 1]) / window, 0.7, 1.3);
            }
            Assert.Equal(0, (int)RouteStore.CommittedRoutes.Single().SkippedCycles);
        }

        // catches: a push in the last hour before a launch that puts the launch in the past: the route leaves it out, and its ship is
        // drawn all the same, without its cargo. It leaves as it was announced.
        [Theory]
        [InlineData(3.0)]
        [InlineData(-3.0)]
        public void AStationIsPushedJustBeforeALaunch_TheShipLeavesAsAnnounced(double metersPerSecond)
        {
            LoopFlight f = Fly(TwoKerbinDuna, true);
            var docks = new List<(int Stop, double UT)>();
            TakeDeliveries(docks);
            double step = 7200.0, endUT = f.Unit.Launches.NextLaunchUT(f.NowUT) + f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            Ticks(f.NowUT, endUT, step);
            double next = RouteOrchestrator.ResolveLoopUnit(f.Route, endUT).Value.Launches.NextLaunchUT(endUT), pushed = next - 2000.0;
            Ticks(endUT, pushed, step);
            int before = docks.Count;
            world.BurnStation(world.StationPids.First(p => world.StationBody(p) == "Kerbin"), pushed, metersPerSecond, 0.0, 0.0);
            Ticks(pushed + 1.0, next + 7000.0, 60.0);
            Assert.Equal(new[] { 0, 1 }, docks.Skip(before).Select(d => d.Stop));
            Assert.All(docks.Skip(before), d => Assert.InRange(d.UT, next, next + 7000.0));
        }

        // catches: the windows counted anew once the player sets "Every" after a push, which moves no launch: cargo of long ago handed over
        // a second time, and that of the two ships docked round Ike at once.
        [Theory]
        [InlineData(0.33, 2)]
        [InlineData(2.75, 1)]
        [InlineData(4.3, 1)]
        public void EveryIsSetAfterAPush_NoShipIsLostAndNothingIsHandedOver(double changed, int shipsUp)
        {
            LoopFlight f = Fly(DunaIkeKerbin, true);
            var got = new List<(int Stop, double UT)>();
            TakeDeliveries(got);
            double launchUT = f.Unit.Launches.LaunchUT(0);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, launchUT + 1.0, out _, out double endUT));
            double takes = endUT - launchUT, step = takes / 300.0, now = launchUT + 0.31 * takes;
            Ticks(f.NowUT, now, step);
            world.ShiftStation(StationOf("Duna"), now, 30.0);
            Ticks(now + 1.0, now = launchUT + changed * takes, step);
            int before = got.Count;
            Assert.Equal(shipsUp, ShipsUp(f.Route, now));
            RouteCadence.ApplyMultiplier(f.Route, 2, now);
            Ticks(now + 1.0, now + 2.0, step);
            Assert.Equal(shipsUp, ShipsUp(f.Route, now + 2.0));
            Assert.Equal(before, got.Count);
        }

        // catches: the same on a loop; and a loop whose ships leave at every second window without any but the recorded one.
        [Theory]
        [InlineData(0.5, false)]
        [InlineData(0.5, true)]
        [InlineData(2.0, false)]
        [InlineData(2.0, true)]
        [InlineData(4.0, false)]
        [InlineData(4.0, true)]
        public void TheIntervalOfALoopIsSetAfterAPush_ItsShipsAreThoseItHasWithoutThePush(double windows, bool pushed)
        {
            LoopFlight f = Fly(DunaIkeKerbin, false);
            double window = f.Unit.ReaimSchedule.Value.SynodicPeriodSeconds, now = f.Unit.Launches.LaunchUT(0) + 0.9 * window;
            world.ClockUT = now;
            f.BuildAgain(now);
            List<Vector3d> was = Drawn(f, now);
            if (pushed)
            {
                world.ShiftStation(StationOf("Duna"), now, 30.0);
                PushedStationTests.Build(f, now);
            }
            f.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            f.Mission.LoopIntervalSeconds = windows * window;
            PushedStationTests.Build(f, now);
            List<Vector3d> drawn = Drawn(f, now);
            Assert.Equal(windows + " " + pushed + " 2 drawn", windows + " " + pushed + " " + drawn.Count + " drawn");
            foreach (Vector3d ship in was)
                Assert.InRange(drawn.Min(d => (d - ship).magnitude), 0.0, 5000.0);
        }

        // catches: a launch announced before the route was switched off flown after it is on again, with no cargo.
        [Fact]
        public void ARouteIsSwitchedOffAndOnAfterAPush_NoShipLeavesAtALaunchOfBefore()
        {
            LoopFlight f = Fly(DunaIkeEve, true);
            TakeDeliveries(new List<(int Stop, double UT)>());
            double launchUT = f.Unit.Launches.LaunchUT(0);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, launchUT + 1.0, out _, out double endUT));
            double takes = endUT - launchUT, step = takes / 300.0, now = launchUT + 0.11 * takes;
            Ticks(f.NowUT, now, step);
            world.BurnStation(StationOf("Ike"), now, -3.0, 0.0, 0.0);
            Ticks(now + 1.0, now + step, step);
            RouteOrchestrator.TryPause(f.Route, world.ClockUT);
            Ticks(now + 2.0 * step, launchUT + 1.2 * takes, step);
            Assert.Equal(RouteStatus.Paused, f.Route.Status);
            Assert.True(RouteOrchestrator.TryActivate(f.Route, world.ClockUT));
            now = world.ClockUT;
            Ticks(now + 1.0, now + step, step);
            double firstUT = Enumerable.Range(0, f.Route.CachedLoopUnit.Value.Ships.Count).Min(i => f.Route.CachedLoopUnit.Value.Ships[i].Launches.LaunchUT(0));
            for (double ut = now + 2.0 * step; ut < Math.Min(firstUT, launchUT + 3.6 * takes); ut += step)
            {
                Ticks(ut, ut, step);
                Assert.Equal(0, ShipsUp(f.Route, world.ClockUT));
            }
        }

        private static int ShipsUp(Route route, double ut)
        {
            GhostPlaybackLogic.LoopUnit unit = route.CachedLoopUnit.Value;
            return unit.Ships == null ? (GhostPlaybackLogic.TryGetRunUnderWay(unit.At(ut), ut, out _, out _) ? 1 : 0)
                : Enumerable.Range(0, unit.Ships.Count).Count(i => GhostPlaybackLogic.TryGetRunUnderWay(unit.Ships[i].At(ut), ut, out _, out _));
        }

        private void TakeDeliveries(List<(int Stop, double UT)> got)
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double>(due.Resources), OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
            {
                got.Add((stop, ut));
                RouteEventLog.Add(new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            };
            RouteEventLog.ResetForTesting();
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

        private void SaveAndLoad(double ut)
        {
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            MissionLoopUnitBuilder.SaveRuns(node, ut);
            RouteStore.LoadRoutesFrom(node);
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            LoopFlight.ForgetBuilds();
            LoopFlight.ForgetSearches();
            MissionLoopUnitBuilder.LoadRuns(node);
            world.TellStationsAnewAt(ut);
        }
    }
}
