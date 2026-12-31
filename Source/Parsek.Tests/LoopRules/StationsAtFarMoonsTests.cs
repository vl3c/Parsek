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
    /// A flight round the Sun that docks with stations round several moons of its target
    /// (<c>MissionLoopUnitBuilder.StationsAtMoons</c>): every launch arrives when the moons and their stations are all in
    /// reach, and the part at each moon is turned to where its station then is.
    /// </summary>
    [Collection("Sequential")]
    public partial class StationsAtFarMoonsTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly LoopWorld world;

        public StationsAtFarMoonsTests()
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

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static Stop At(string name, string body, double height) => Stop.Station(name, body, height);

        private static readonly Dictionary<string, Stop[]> Flights = new Dictionary<string, Stop[]>
        {
            ["three"] = new[] { Pad, At("L", "Laythe", 70e3), At("V", "Vall", 20e3), At("T", "Tylo", 50e3) },
            ["three level ones"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 0.0), Stop.Station("V", "Vall", 20e3, 0.0), Stop.Station("T", "Tylo", 50e3, 0.0) },
            ["three, one tilted"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 0.0), Stop.Station("V", "Vall", 20e3, 0.0), Stop.Station("T", "Tylo", 50e3, 5.0) },
            ["three slow ones"] = new[] { Pad, Stop.Station("T", "Tylo", 60e3, 0.0), Stop.Station("B", "Bop", 30e3, 0.0), Stop.Station("P", "Pol", 20e3, 0.0) },
            ["four"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 0.0), Stop.Station("V", "Vall", 20e3, 0.0), Stop.Station("T", "Tylo", 50e3, 0.0), Stop.Station("B", "Bop", 30e3, 0.0) },
            ["two"] = new[] { Pad, At("L", "Laythe", 70e3), At("V", "Vall", 20e3) },
            ["orbit, then a station"] = new[] { Pad, Stop.Orbit("Laythe", 80e3, 2), At("V", "Vall", 20e3) },
            ["station, then an orbit"] = new[] { Pad, At("L", "Laythe", 70e3), Stop.Orbit("Vall", 50e3, 2) },
            ["from a station"] = new[] { At("K", "Kerbin", 200e3), At("L", "Laythe", 70e3), At("T", "Tylo", 50e3) },
            ["Jool first"] = new[] { Pad, Stop.Orbit("Jool", 200000e3), At("L", "Laythe", 70e3), At("V", "Vall", 20e3) },
            ["base, then a station"] = new[] { Pad, Stop.AtBase("Vall Base", "Vall"), At("T", "Tylo", 50e3) },
            ["station, then a base"] = new[] { Pad, At("L", "Laythe", 70e3), Stop.AtBase("Vall Base", "Vall") },
            ["there and back"] = new[] { Pad, At("L", "Laythe", 70e3), At("V", "Vall", 20e3), Stop.Again("L") },
            ["tilted"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 20.0), Stop.Station("V", "Vall", 20e3, 60.0) },
            ["stretched"] = new[] { Pad, Stop.Station("L", "Laythe", 200e3, 0.0, 0.05), At("V", "Vall", 20e3) },
            ["far ones"] = new[] { Pad, At("B", "Bop", 30e3), At("P", "Pol", 20e3) },
            ["steep"] = new[] { At("K", "Kerbin", 200e3), Stop.Station("L", "Laythe", 70e3, 80.0), Stop.Station("T", "Tylo", 40e3, 60.0) },
            ["steepest"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 90.0), Stop.Station("T", "Tylo", 40e3, 90.0) },
            ["three at 20 degrees"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 20.0), Stop.Station("V", "Vall", 20e3, 20.0), Stop.Station("T", "Tylo", 50e3, 20.0) },
            ["three at 60 degrees"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 60.0), Stop.Station("V", "Vall", 20e3, 60.0), Stop.Station("T", "Tylo", 50e3, 60.0) },
            ["three slow ones, tilted"] = new[] { Pad, Stop.Station("T", "Tylo", 60e3, 20.0), Stop.Station("B", "Bop", 30e3, 20.0), Stop.Station("P", "Pol", 20e3, 20.0) },
            ["two round one moon"] = new[] { Pad, Stop.Orbit("Vall", 50e3, 2), At("L", "Laythe", 70e3), At("M", "Laythe", 150e3) },
            ["base in the middle"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, 5.0), Stop.AtBase("Vall Base", "Vall"), Stop.Station("T", "Tylo", 50e3, 5.0) },
            ["three laps later"] = new[] { Pad, Stop.Station("L", "Laythe", 70e3, waitSeconds: 60000.0), Stop.Station("V", "Vall", 20e3, waitSeconds: 60000.0) },
        };

        private LoopFlight Played(bool route, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "stations at far moons";
            LoopFlight l = ForgedFlights.Play(world, f, route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private void Launches(LoopFlight f, double from, double to, double step)
        {
            RouteOrchestrator.SetClockRate(1000.0);
            for (double ut = from; ut < to + step; ut += step)
            {
                world.ClockUT = Math.Min(ut, to);
                RouteOrchestrator.Tick(world.ClockUT, new EveryEndOpen());
            }
        }

        private sealed class EveryEndOpen : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // The cargo the route hands over: at which stop, and when.
        private List<(int Stop, double UT)> HandOver()
        {
            var got = new List<(int Stop, double UT)>();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double>(due.Resources), OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
            {
                got.Add((stop, ut));
                RouteEventLog.Add(new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            };
            RouteEventLog.ResetForTesting();
            return got;
        }

        private uint Station(string body) => world.StationPids.Single(p => world.StationBody(p) == body);

        private static uint[] MetAt(LoopFlight l, long launch)
        {
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            return plan.MoonStations.Select(s => s.Pid).Where(pid => plan.MeetsMoonStation(pid, launch)).ToArray();
        }

        // catches: a station that is missed by as much as it has gone round since the recording, and a ship that jumps to a
        // station out of its way.
        [Theory]
        [InlineData("three", false, 8)]
        [InlineData("three", true, 8)]
        [InlineData("three level ones", true, 8)]
        [InlineData("three, one tilted", true, 8)]
        [InlineData("three at 60 degrees", true, 4, 4)]
        [InlineData("three at 20 degrees", false, 8)]
        [InlineData("three at 20 degrees", true, 8)]
        [InlineData("four", false, 8)]
        [InlineData("four", true, 8)]
        [InlineData("two", false, 8)]
        [InlineData("orbit, then a station", false, 8)]
        [InlineData("station, then an orbit", false, 8)]
        [InlineData("from a station", true, 8)]
        [InlineData("from a station", false, 8)]
        [InlineData("steepest", false, 5)]
        [InlineData("Jool first", false, 8)]
        [InlineData("base, then a station", false, 8)]
        [InlineData("station, then a base", true, 8)]
        [InlineData("there and back", false, 5)]
        [InlineData("tilted", false, 8)]
        [InlineData("stretched", false, 8)]
        [InlineData("far ones", false, 8)]
        [InlineData("three laps later", true, 8)]
        public void EveryLaunchDocksWithTheStationsInItsReach(string flight, bool route, int meetAll, int launches = 8)
        {
            LoopFlight l = Played(route, Flights[flight]);
            AuditResult audit = RuleAudit.Run(l, launches);
            Assert.Equal(launches, audit.Launches.Count);
            Assert.All(audit.Launches, a => Assert.Empty(a.Unplaced));
            Assert.All(audit.Launches, a => Assert.Empty(a.Missing));
            Assert.All(audit.Launches, a => Assert.True(a.WorstJumpMeters < 5.0, "launch " + a.Cycle + " jumps " + a.WorstJumpMeters.ToString("F0", IC) + " m"));
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            Assert.Equal(route, plan.SkipsMissedStations);
            int all = 0;
            foreach (AuditLaunch launch in audit.Launches)
            {
                uint[] met = MetAt(l, launch.Cycle);
                Assert.Contains(plan.MoonStations[0].Pid, met);
                Assert.Equal(met.Length == plan.MoonStations.Length, plan.MeetsAllMoonStations(launch.Cycle));
                all += met.Length == plan.MoonStations.Length ? 1 : 0;
                AuditRow[] docks = audit.Rows.Where(r => r.Launch == launch.Cycle && met.Contains(r.Event.StationPid)
                    && (r.Event.Kind == LoopEventKind.Dock || r.Event.Kind == LoopEventKind.Undock)).ToArray();
                Assert.True(docks.Length >= met.Length);
                Assert.All(docks, r => Assert.True(r.MissMeters < 5.0,
                    r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason));
                foreach (AuditRow edge in audit.Rows.Where(r => r.Launch == launch.Cycle && r.Event.Kind == LoopEventKind.Edge && world.ParentOf(r.Event.Body) == "Jool"))
                    Assert.True(edge.SphereFraction < 0.001, edge.Event.Name + " of launch " + launch.Cycle + " steps " + edge.SphereFraction.ToString("F4", IC) + " spheres");
            }
            Assert.True(all >= (route ? launches : meetAll), all + " launches meet all");
        }

        // catches: a ship that flies past the second or third station because it is not in place with the first (V, 2026-12-20: it
        // waits docked until it is), a loop and a route that differ, and ships of one flight that do.
        [Theory]
        [InlineData("three", false, 2)]
        [InlineData("three", true, 2)]
        [InlineData("from a station", false, 1)]
        [InlineData("from a station", true, 1)]
        [InlineData("far ones", false, 1)]
        [InlineData("far ones", true, 1)]
        public void StationsSeldomInPlaceTogether_AreMetByWaitingDocked(string flight, bool route, int stays)
        {
            LoopFlight l = Played(route, Flights[flight]);
            for (int ship = 0; ship < l.Ships; ship++)
            {
                ReaimMissionPlan plan = l.EveryShip[ship].ReaimPlan.Value;
                Assert.Equal(stays, ((MoonsArrivalAim)plan.MoonAim).DockedStays.Count);
                Assert.All(Enumerable.Range(0, 3), k => Assert.True(plan.MeetsAllMoonStations(k)));
            }
            Assert.All(Enumerable.Range(0, 12), k => Assert.False(l.Unit.Launches.LeavesOut(k)));
            Assert.InRange(l.Ships, 1, GhostPlayback.MaxOverlapMissionInstances);
        }

        // catches: a search for the shortest wait that spends itself on the first ways in, so that ships wait for years where days
        // would do and up to 20 are under way (20 and 14 at first), or gives up where a longer wait leads to all stations.
        [Theory]
        [InlineData("base in the middle", 4)]
        [InlineData("tilted", 4)]
        [InlineData("three slow ones, tilted", 6)]
        public void TheShortestWaitIsFound_SoFewShipsAreUnderWay(string flight, int ships)
        {
            LoopFlight l = Played(false, Flights[flight]);
            Assert.InRange(l.Ships, 2, ships);
            for (int ship = 0; ship < l.Ships; ship++)
                Assert.True(l.EveryShip[ship].ReaimPlan.Value.MeetsAllMoonStations(0), "ship " + ship);
        }

        // catches: cargo handed over years after its ship docked, because a route hands it over in the order of the launches and a
        // ship that left later was at the station first; and launches left out where none is overtaken.
        [Theory]
        [InlineData("steep", true)]
        [InlineData("three at 20 degrees", false)]
        public void ARouteSendsNoShipThatALaterOneOvertakes(string flight, bool overtakes)
        {
            LoopFlight l = Played(true, Flights[flight]);
            HandOver();
            Launches(l, l.NowUT, l.NowUT, 1.0);
            // Of all its ships together.
            GhostPlaybackLogic.LoopUnit u = l.Route.CachedLoopUnit.Value;
            const int windows = 12;
            double[] docks = l.Unit.ReaimPlan.Value.MoonAim is IMoonDocksInOrder o ? o.DockUTsAfterWaits.ToArray() : null;
            Assert.NotNull(docks);
            double[] DocksOf(long k)
            {
                Assert.True(u.Ships.TryGetShip(k, out int ship, out long own));
                return docks.Select(d => GhostPlaybackLogic.TryResolveLiveUTOfLaunch(u.Ships[ship], own, d, out double ut) ? ut : double.NaN).ToArray();
            }
            var sent = Enumerable.Range(0, windows).Where(k => !u.Launches.LeavesOut(k)).Select(k => DocksOf(k)).ToList();
            for (int i = 1; i < sent.Count; i++)
                for (int d = 0; d < docks.Length; d++)
                    Assert.True(sent[i][d] > sent[i - 1][d] - 60.0, "sent ship " + i + " is at stop " + d + " before the one that left before it");
            Assert.Equal(overtakes, sent.Count < windows);
            Assert.InRange(sent.Count, windows / 3, windows);
        }

        // catches: a ship that is paid for later than it docks, or for a run nobody sees, where some launches are left out because
        // a later one is there first.
        [Fact]
        public void WhereSomeAreOvertaken_CargoComesWhenItsShipDocks()
        {
            LoopFlight l = Played(true, Flights["steep"]);
            List<(int Stop, double UT)> got = HandOver();
            Launches(l, l.NowUT, l.NowUT, 1.0);
            GhostPlaybackLogic.LoopUnit u = l.Route.CachedLoopUnit.Value;
            long[] sent = Enumerable.Range(0, 6).Select(k => (long)k).Where(k => !u.Launches.LeavesOut(k)).ToArray();
            Assert.True(sent.Length < 6);
            double step = 0.05 * u.Launches.StepSeconds;
            Launches(l, l.NowUT, u.Launches.EndUT(sent.Last()) + step, step);
            for (int stop = 0; stop < l.Route.Stops.Count; stop++)
            {
                double[] docks = sent.Select(k => u.Ships.TryGetShip(k, out int ship, out long own)
                    && GhostPlaybackLogic.TryResolveLiveUTOfLaunch(u.Ships[ship], own, l.Route.Stops[stop].RecordedDockUT, out double ut) ? ut : double.NaN).ToArray();
                double[] paid = got.Where(g => g.Stop == stop).Select(g => g.UT).Take(docks.Length).ToArray();
                Assert.Equal(docks.Length, paid.Length);
                for (int i = 0; i < docks.Length; i++)
                    Assert.InRange(paid[i] - docks[i], -1.0, 1.01 * step);
            }
        }

        // catches: a ship under way at the update that is put elsewhere, made to wait or dropped when the flight gets more ships and
        // longer runs; a window without a ship after it, or with two; a route that counts its launches on with another number of
        // ships (it goes on as it did until it is started again).
        [Theory]
        [InlineData("three", false, 0.4)]
        [InlineData("three", true, 0.7)]
        [InlineData("from a station", false, 0.7)]
        [InlineData("from a station", true, 0.4)]
        public void ShipsUnderWayAtTheUpdate_FinishAsTheyLeft_AndTheNextOnesOfALoopWaitDocked(string flight, bool route, double into)
        {
            LoopFlight l = Played(route, Flights[flight]);
            double startUT = l.NowUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight UpdatedAt(double updateUT, double loadUT)
            {
                if (route)
                    l.Route.LoopRules107FromUT = updateUT;
                else
                    l.Mission.LoopRules107FromUT = double.IsNaN(updateUT) ? startUT + 30.0 * lasts : updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            IReadOnlyList<MoonsArrivalAim.Stay> Stays(LoopFlight of, int ship, double ut) => ((MoonsArrivalAim)of.EveryShip[ship].At(ut).ReaimPlan.Value.MoonAim).DockedStays;
            LoopFlight was = UpdatedAt(double.NaN, startUT);
            Assert.Null(Stays(was, 0, startUT));
            double[] launches = LaunchesOfEveryShip(was, startUT);
            double window = launches[2] - launches[1], loadUT = launches[2] + into * lasts;
            List<double> uts = Enumerable.Range(1, 40).Select(i => loadUT + i * lasts / 40.0).ToList();
            Dictionary<double, List<(double LeftUT, Vector3d Pos)>> before = ShipsAt(was, uts);
            Assert.True(before[uts[0]].Where(s => s.LeftUT <= loadUT).Select(s => s.LeftUT).Distinct().Count() > 1, "one ship");

            LoopFlight now = UpdatedAt(loadUT, loadUT);
            Assert.All(Enumerable.Range(0, now.Ships), ship => Assert.Equal(route, Stays(now, ship, loadUT + 9.0 * lasts) == null));
            Dictionary<double, List<(double LeftUT, Vector3d Pos)>> after = ShipsAt(now, uts);
            int seen = 0;
            foreach (double ut in uts)
                foreach ((double leftUT, Vector3d pos) in before[ut].Where(s => s.LeftUT <= loadUT))
                {
                    Assert.Contains(after[ut], s => Math.Abs(s.LeftUT - leftUT) < 1.0 && (s.Pos - pos).magnitude < 5.0);
                    seen++;
                }
            Assert.True(seen > 40, "seen " + seen);
            double[] later = LaunchesOfEveryShip(now, loadUT);
            Assert.All(later.Prepend(launches.Last(ut => ut <= loadUT)).Zip(later, (a, b) => b - a), step => Assert.InRange(step, 0.98 * window, 1.02 * window));
        }

        // The launches of all ships from `ut` on, for the time of three rounds.
        private static double[] LaunchesOfEveryShip(LoopFlight l, double ut)
        {
            var all = new List<double>();
            for (int ship = 0; ship < l.Ships; ship++)
            {
                GhostPlaybackLogic.LoopUnit unit = l.EveryShip[ship];
                double until = ut + 3.0 * unit.CadenceSeconds;
                for (double at = ut; (at = GhostPlaybackLogic.NextLoopLaunchUT(unit, at + 1.0)) < until;)
                    all.Add(at);
            }
            all.Sort();
            return all.ToArray();
        }

        // Where the ghosts of every ship of the flight are at each of these times, with when that ship left.
        private static Dictionary<double, List<(double LeftUT, Vector3d Pos)>> ShipsAt(LoopFlight l, List<double> uts)
        {
            var at = uts.ToDictionary(ut => ut, ut => new List<(double, Vector3d)>());
            for (int ship = 0; ship < l.Ships; ship++)
            {
                LoopFlight one = ship == 0 ? l : l.FurtherShip(ship);
                GhostPlaybackLogic.LoopUnit today = one.Unit;
                foreach (double ut in uts)
                {
                    one.SetUnit(today.At(ut));
                    if (GhostPlaybackLogic.TryGetRunUnderWay(one.Unit, ut, out double leftUT, out _))
                        at[ut].AddRange(new ReplayProbe(one).Flight(ut).Where(g => g.Placed).Select(g => (leftUT, g.Pos)));
                }
                one.SetUnit(today);
            }
            return at;
        }

        // catches: a wait where every window finds the stations in place already, which makes the flight longer for nothing.
        [Fact]
        public void StationsAlwaysInPlaceTogether_AskForNoWait()
            => Assert.Null(((MoonsArrivalAim)Played(false, Flights["three level ones"]).Unit.ReaimPlan.Value.MoonAim).DockedStays);

        // catches: cargo handed over by a ship that flies past its station, a run counted as missed that never left, and a row
        // that promises a ship no one sees leave.
        [Fact]
        public void ARouteSendsNoShipThatWouldMissAStation()
        {
            LoopFlight l = Played(true, Flights["there and back"]);
            List<(int Stop, double UT)> got = HandOver();
            Launches(l, l.NowUT, l.NowUT, 1.0);
            // Of the ships under way at once, all of them.
            GhostPlaybackLogic.LoopUnit u = l.Route.CachedLoopUnit.Value;
            const int windows = 9;
            double Leaves(long k) => u.Launches.LaunchUT(k);
            long[] leftOut = Enumerable.Range(0, windows).Select(k => (long)k).Where(u.Launches.LeavesOut).ToArray();
            Assert.InRange(leftOut.Length, 1, windows / 2);
            long skipped = leftOut.First(k => k > 0);
            Launches(l, l.NowUT, Leaves(skipped) - 1000.0, 0.01 * u.CadenceSeconds);
            Assert.True(RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(l.Route, world.ClockUT, out double seconds, out _, out _));
            long next = skipped;
            while (u.Launches.LeavesOut(next))
                next++;
            Assert.InRange(world.ClockUT + seconds, Leaves(next) - 1.0, Leaves(next) + 1.0);
            Assert.True(RouteOrchestrator.WaitsForItsStations(l.Route, world.ClockUT));
            // The last ship of these windows docks before the one of the next is at its first station.
            Launches(l, world.ClockUT, u.Launches.EndUT(windows - 1) + 0.2 * (Leaves(1) - Leaves(0)), 0.01 * u.CadenceSeconds);
            int sent = windows - leftOut.Length;
            Assert.Equal((sent, 0), ((int)l.Route.CompletedCycles, (int)l.Route.SkippedCycles));
            Assert.Equal(3 * sent, got.Count);
            // A launch is forgotten once its ship leaves again.
            Assert.InRange(l.Route.HeldLaunches?.Count ?? 0, 0, u.Ships.Count + 1);
        }

        // catches: a ship drawn and counted as under way that would miss a station, because it left before the route looked at its
        // launches for the first time.
        [Fact]
        public void ALaunchNobodyChecked_StillSendsNoShipThatWouldMissAStation()
        {
            LoopFlight l = Played(true, Flights["there and back"]);
            HandOver();
            Launches(l, l.NowUT, l.NowUT, 1.0);
            GhostPlaybackLogic.LoopUnit u = l.Route.CachedLoopUnit.Value;
            long skipped = Enumerable.Range(1, 8).Select(k => (long)k).First(u.Launches.LeavesOut);
            l.Route.ClearLaunchChecks();
            double at = u.Launches.LaunchUT(skipped) + 1000.0;
            Launches(l, at, at, 1.0);
            Assert.Contains(l.Route.HeldLaunches, h => h.NotSent && Math.Abs(h.LaunchUT - u.Launches.LaunchUT(skipped)) < 1.0);
            Assert.DoesNotContain(l.Route.HeldLaunches, h => Math.Abs(h.LaunchUT - u.Launches.LaunchUT(skipped - 1)) < 1.0);
        }

        // catches: one ship of a route timed to stations that are never in place together (or too seldom, or only found in
        // seconds) and the others not, so its cargo is handed over in passing; and such a route that is no longer timed to its
        // moons either.
        [Theory]
        [InlineData("two round one moon")]
        public void StationsNeverInPlaceTogether_LeaveTheRouteTimedToItsMoons(string flight)
        {
            LoopFlight l = Played(true, Flights[flight]);
            HandOver();
            Launches(l, l.NowUT, l.NowUT, 1.0);
            GhostPlaybackLogic.LoopUnit u = l.Route.CachedLoopUnit.Value;
            for (int ship = 0; ship < (u.Ships?.Count ?? 1); ship++)
            {
                ReaimMissionPlan plan = (u.Ships == null ? u : u.Ships[ship]).ReaimPlan.Value;
                Assert.NotNull(plan.MoonAim);
                Assert.Null(plan.MoonStations);
                Assert.False(plan.SkipsMissedStations);
            }
        }

        // catches: ships of one route that answer differently whether the stations are ever in place together, asked each by the
        // few windows of its own.
        [Fact]
        public void StationsSeldomInPlaceTogether_AreTheSameForEveryShip()
        {
            LoopFlight l = Played(true, Flights["steep"]);
            Assert.True(l.Ships > 1);
            for (int ship = 0; ship < l.Ships; ship++)
                Assert.True(l.EveryShip[ship].ReaimPlan.Value.SkipsMissedStations);
        }

        // catches: a ship drawn that would miss a station, at a window the route flies empty anyway.
        [Fact]
        public void EverySecondWindow_DrawsNoShipThatWouldMissAStation()
        {
            LoopFlight l = Played(true, Flights["there and back"]);
            HandOver();
            l.Route.CadenceMultiplier = 2;
            Launches(l, l.NowUT, l.NowUT, 1.0);
            GhostPlaybackLogic.LoopUnit u = l.Route.CachedLoopUnit.Value;
            foreach (long skipped in Enumerable.Range(1, 8).Select(k => (long)k).Where(u.Launches.LeavesOut).Take(2))
            {
                double at = u.Launches.LaunchUT(skipped) + 1000.0;
                Launches(l, world.ClockUT, at, 0.01 * u.CadenceSeconds);
                Assert.Contains(l.Route.HeldLaunches, h => h.NotSent && Math.Abs(h.LaunchUT - u.Launches.LaunchUT(skipped)) < 1.0);
            }
            // The launches left out are the ones between: the row counts them once.
            u.Launches.CountSent(2, out double typical, out double longest);
            Assert.InRange(typical, 1.9 * u.Launches.StepSeconds, 3.1 * u.Launches.StepSeconds);
            Assert.True(longest >= typical);
        }

        // catches: a time between two runs that counts the windows no ship leaves at.
        [Fact]
        public void TheTimeBetweenTwoRuns_CountsTheShipsThatLeave()
        {
            GhostPlaybackLogic.LoopUnit u = Played(true, Flights["there and back"]).Unit;
            Assert.True(u.Launches.TryGetGaps(out double usual, out double longest));
            Assert.InRange(usual, 1.05 * u.CadenceSeconds, 2.0 * u.CadenceSeconds);
            Assert.InRange(longest, 1.99 * u.CadenceSeconds, 6.01 * u.CadenceSeconds);
        }

        // catches: a loop that is timed to where a station was moved, or loses its launches to it (V: it goes on with a ghost of
        // the station), and a route that flies on without it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationMovedAway_LoopGoesOn_RouteHolds(bool route)
        {
            LoopFlight l = Played(route, Flights["two"]);
            HandOver();
            if (route)
            {
                // The route's own unit holds the launches of all its ships.
                Launches(l, l.NowUT, l.NowUT + 100.0, 50.0);
                l.SetUnit(l.Route.CachedLoopUnit.Value);
            }
            double[] launches = LaunchTable.First(l.Unit, 4).Select(a => a.UT).ToArray();
            uint pid = Station("Vall");
            OrbitSegment higher = world.StationOrbit(pid);
            higher.semiMajorAxis *= 1.2;
            world.AddStation(pid, null, "moved", higher);
            if (route)
            {
                Launches(l, l.NowUT + 100.0, l.NowUT + 200.0, 50.0);
                Assert.True(RouteStationOrbitGate.TryGetHold(l.Route, out _, out _, out _));
                l.SetUnit(l.Route.CachedLoopUnit.Value);
            }
            else
                l = l.Rebuild();
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Equal(launches, LaunchTable.First(l.Unit, 4).Select(a => a.UT).ToArray());
            StationMetNext[] stations = l.Unit.ReaimPlan.Value.MoonStations;
            Assert.Equal(2, stations.Length);
            // The held route keeps the clock it had.
            Assert.Equal(!route, stations.Single(s => s.Pid == pid).AsRecorded);
        }

        // catches: a choice of stations without the first one, or a set tried before a larger one.
        [Theory]
        [InlineData(0, "")]
        [InlineData(1, "0")]
        [InlineData(2, "01 0")]
        [InlineData(3, "012 01 02 0")]
        [InlineData(5, "01234 0123 012 013 023 01 02 03 0")]
        public void TheStationsToMeet_AllFirst_ThenFewer(int count, string sets)
            => Assert.Equal(sets, string.Join(" ", MoonsArrivalAim.FirstAndOthers(Enumerable.Range(0, count).ToList()).Select(s => string.Concat(s))));
    }
}
