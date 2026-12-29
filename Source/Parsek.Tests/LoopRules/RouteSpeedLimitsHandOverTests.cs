using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A supply route in a larger system that ran before the speed limits grew with the home planet (rules file, G9): the ship
    /// that is up at the update flies on as it left, and every launch after it has today's limits.
    /// </summary>
    [Collection("Sequential")]
    public class RouteSpeedLimitsHandOverTests : IDisposable
    {
        private readonly Env env = new Env();

        public RouteSpeedLimitsHandOverTests()
        {
            ParsekLog.ResetTestOverrides();
            Reset();
        }

        public void Dispose()
        {
            Reset();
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

        private static void Arm()
        {
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double> { { "LiquidFuel", 10.0 } }, OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                    { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
        }

        private sealed class Env : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // How often each stop was paid from one of these times to the next.
        private static List<int> PaidBetween(List<double> uts, int stop) => uts.Zip(uts.Skip(1), (from, to) => RouteEventLog.Events.Count(e =>
            e.Type == RouteEventType.RouteCargoDelivered && e.RouteStopIndex == stop && e.HistoryUT > from && e.HistoryUT <= to)).ToList();

        // The flight as a route of 1.0.6 with its second ship up, saved then and loaded by this build.
        private LoopFlight LoadedAtTheUpdate(LoopWorld w, string name, out List<double> old, out double loadUT, Action<LoopFlight, double> beforeTheUpdate)
        {
            LoopFlight l = ForgedFlights.Play(w, RescaledFlights.Make(w, name), true);
            Assert.True(l.Refusal == null, l.Refusal);
            Arm();
            l.Route.LoopRules107FromUT = double.NaN;
            LoopFlight.ForgetBuilds();
            l.Mission = RouteBackingMission.BuildMission(l.Route, l.NowUT);
            l.Build();
            Assert.True(l.Unit.Limits.AreStock);
            old = LaunchTable.First(l.Unit, 3).Select(x => x.UT).ToList();
            double lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            loadUT = old[1] + 0.3 * lasts;
            Fly(w, old[0] - 1.0, loadUT, lasts / 25.0);
            beforeTheUpdate(l, loadUT);
            l.Route.LoopRules107FromUT = RouteLoadReconcile.RulesOf107From(l.Route, loadUT);
            Assert.Equal(loadUT, l.Route.LoopRules107FromUT);
            return l.Reload(loadUT);
        }

        private void Fly(LoopWorld w, double from, double to, double step)
        {
            RouteOrchestrator.SetClockRate(1000.0);
            for (double ut = from; ut < to + step; ut += step)
            {
                w.ClockUT = w.BuildUT = Math.Min(ut, to);
                RouteOrchestrator.Tick(w.ClockUT, env);
            }
        }

        // catches: a ship that is up at the update and jumps to a path aimed by today's limits; a route that keeps the stock limits
        // for good; a launch of either that is paid twice or not at all.
        [Theory]
        [InlineData("2.5x:kerbin-station-ground-station")]
        [InlineData("2.5x:kerbin-ground-gilly-base")]
        [InlineData("2.5x:eve-station-gilly-base")]
        [InlineData("2.5x:minmus-station-mun-base")]
        [InlineData("2.5x:minmus-station-kerbin-station-and-back")]
        [InlineData("2.5x:laythe-base-vall-station")]
        [InlineData("2.5x:kerbin-tilted-orbit-mun-station")]
        [InlineData("2.5x:kerbin-ground-sun-station")]
        [InlineData("jnsq:kerbin-ground-station-polar")]
        [InlineData("jnsq:mun-station-ike-station")]
        [InlineData("jnsq:kerbin-past-ike-duna-base")]
        [InlineData("jnsq:kerbin-ike-tilted-station-and-back")]
        [InlineData("jnsq:kerbin-ground-station-tilted")]
        [InlineData("jnsq:kerbin-duna-orbit-ike-station")]
        [InlineData("jnsq:mun-station-kerbin-station-and-back")]
        [InlineData("jnsq:mun-station-two-kerbin-stations")]
        [InlineData("jnsq:laythe-base-vall-station")]
        [InlineData("jnsq:riga-station-huygen-station")]
        public void ARunningRoute_EndsItsRunAsItLeft_AndTakesTheGrownLimitsFromTheNextLaunch(string name)
        {
            using (LoopWorld w = RescaledFlights.World(RescaledFlights.SystemOf(name)))
            {
                List<double> uts = null;
                List<Dictionary<int, Vector3d>> was = null;
                LoopFlight l = LoadedAtTheUpdate(w, name, out List<double> old, out double loadUT, (before, atUT) =>
                {
                    double lasts = before.Unit.SpanEndUT - before.Unit.SpanStartUT, until = Math.Min(LaunchTable.First(before.Unit, 3)[2].UT, atUT + 0.6 * lasts);
                    uts = Enumerable.Range(1, 40).Select(i => atUT + i * (until - atUT) / 41.0).ToList();
                    var probe = new ReplayProbe(before);
                    was = uts.Select(ut => SpeedLimitsTests.GhostsAt(probe, ut)).ToList();
                });
                GhostPlaybackLogic.LoopUnit unit = l.Unit;
                double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, loadUT);
                Assert.False(unit.Limits.AreStock);
                Assert.False(unit.At(nextUT + 1.0).Limits.AreStock);
                Assert.Equal(old[1], GhostPlaybackLogic.LastLoopLaunchUT(unit.At(loadUT), loadUT), 1);

                List<double> launches = old.Take(2).ToList();
                while (launches.Count < 5)
                    launches.Add(GhostPlaybackLogic.NextLoopLaunchUT(unit, Math.Max(loadUT, launches[launches.Count - 1] + 1.0)));
                // The stations' orbits are told anew at the load: round the Sun that alone moves a ghost by a metre.
                Assert.InRange(SpeedLimitsTests.MostMoved(l, uts, was), 0.0, 5.0);
                // Saved and loaded again while that ship is still up.
                double againUT = uts[20], step = (launches[4] - loadUT) / 80.0;
                Fly(w, loadUT, againUT, step);
                l = l.Reload(againUT);
                Assert.Equal(launches[2], GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, againUT), 1);
                Assert.InRange(SpeedLimitsTests.MostMoved(l, uts.Skip(21).ToList(), was.Skip(21).ToList()), 0.0, 5.0);
                Fly(w, againUT, launches[4], step);
                for (int stop = 0; stop < l.Route.Stops.Count; stop++)
                    Assert.Equal(new[] { 1, 1, 1, 1 }, PaidBetween(launches, stop));
            }
        }

        private static double LaunchUT(GhostPlaybackLogic.FlightShips ships, long launch, out GhostPlaybackLogic.LoopUnit unit)
        {
            Assert.True(ships.TryGetShip(launch, out int ship, out long cycle), "no ship flies launch " + launch);
            unit = ships[ship];
            return unit.Launches.LaunchUT(cycle);
        }

        // The route of 1.0.6 flown until as many launches have left as it has ships, then on by today's rules. Which launch paid which stop, and when.
        private List<(long Launch, int Stop, double UT)> Paid(string name, out GhostPlaybackLogic.FlightShips before, out GhostPlaybackLogic.FlightShips after, out double updateUT, out double endUT)
        {
            Reset();
            using (LoopWorld w = RescaledFlights.World(RescaledFlights.SystemOf(name)))
            {
                LoopFlight l = ForgedFlights.Play(w, RescaledFlights.Make(w, name), true);
                Assert.True(l.Refusal == null, l.Refusal);
                Arm();
                Route route = l.Route;
                void Forget() { route.CachedLoopUnit = null; LoopFlight.ForgetBuilds(); }
                route.LoopRules107FromUT = double.NaN;
                Forget();
                before = after = RouteOrchestrator.ResolveLoopUnit(route, l.NowUT).Value.Ships;
                Assert.True(before.Count > 1 && before[0].Limits.AreStock);
                double first = LaunchUT(before, 0, out _), window = LaunchUT(before, 1, out _) - first, step = window / 12.0;
                updateUT = LaunchUT(before, before.Count, out _) + 0.1 * window;
                Fly(w, first - step, updateUT, step);
                route.LoopRules107FromUT = RouteLoadReconcile.RulesOf107From(route, updateUT);
                Forget();
                after = RouteOrchestrator.ResolveLoopUnit(route, updateUT).Value.Ships;
                Fly(w, updateUT, updateUT + (before.Count + 3) * window, step);
                endUT = updateUT + (before.Count + 3) * window;
                Assert.Equal(route.Stops.Count, RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteCargoDelivered).Select(e => e.RouteStopIndex).Distinct().Count());
                return RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteCargoDelivered)
                    .Select(e => (long.Parse(e.RouteCycleId.Substring("cycle-".Length)), e.RouteStopIndex, e.HistoryUT)).ToList();
            }
        }

        // catches: ships under way between planets that are aimed by today's limits at the update, or that keep the next launches
        // on stock's; a window without its ship; a dock paid twice or not at all.
        [Theory]
        [InlineData("2.5x:kerbin-ground-jool-station")]
        [InlineData("2.5x:kerbin-past-tylo-jool-station")]
        [InlineData("2.5x:minmus-base-one-lap-bop-station")]
        [InlineData("2.5x:pol-station-duna-station")]
        [InlineData("jnsq:kerbin-ground-station-jool-station")]
        [InlineData("jnsq:bop-station-three-laps-kerbin-station")]
        [InlineData("jnsq:kerbin-ground-laythe-tylo-stations")]
        [InlineData("jnsq:bop-station-duna-station")]
        public void SeveralShipsUnderWay_EndTheirRunsAsTheyLeft_AndEveryLaterOneHasTheGrownLimits(string name)
        {
            List<(long Launch, int Stop, double UT)> paid = Paid(name, out GhostPlaybackLogic.FlightShips before, out GhostPlaybackLogic.FlightShips after,
                out double updateUT, out double endUT);
            Assert.Equal(before.Count, after.Count);
            double window = LaunchUT(before, 1, out _) - LaunchUT(before, 0, out _);
            int underWay = 0;
            for (long launch = 0; launch < 4 * before.Count; launch++)
            {
                double was = LaunchUT(before, launch, out _), now = LaunchUT(after, launch, out GhostPlaybackLogic.LoopUnit flies);
                bool left = was <= updateUT;
                Assert.Equal(left, flies.Limits.AreStock);
                Assert.True(left ? was == now : Math.Abs(now - was) < 0.2 * window, "launch " + launch + ": " + now + " was " + was);
                // What the scenes draw: a ship that is home when the rules change flies nothing any more.
                double atUT = Math.Max(updateUT, now + 1.0);
                if (!GhostPlaybackLogic.TryGetRunUnderWay(flies, atUT, out double upUT, out _) || Math.Abs(upUT - now) > 1.0)
                    continue;
                underWay += left ? 1 : 0;
                GhostPlaybackLogic.LoopUnit drawn = after[(int)(launch % after.Count)].At(atUT);
                Assert.Equal(now, GhostPlaybackLogic.LastLoopLaunchUT(drawn, atUT), 1);
                Assert.Equal(left, drawn.Limits.AreStock);
            }
            Assert.True(underWay > 1, "only " + underWay + " ships were under way");
            // Every launch that was home at the end paid each stop once, in the order they left, while it flew.
            long home = 0;
            while (LaunchUT(after, home, out _) + before.Count * window <= endUT)
                home++;
            Assert.True(home >= before.Count + 2, "only " + home + " ships came home");
            foreach (var stop in paid.GroupBy(p => p.Stop))
            {
                List<long> launches = stop.Select(p => p.Launch).OrderBy(x => x).ToList();
                Assert.Equal(Enumerable.Range(0, launches.Count).Select(x => (long)x), launches);
                Assert.True(launches.Count >= home, "stop " + stop.Key + " was paid by " + launches.Count + " of " + home + " ships");
                Assert.All(stop, p => Assert.InRange(p.UT - LaunchUT(after, p.Launch, out _), 0.0, before.Count * window));
            }
        }
    }
}
