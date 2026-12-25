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
    public class StationsAtFarMoonsTests : IDisposable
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
            ["two round one moon"] = new[] { Pad, Stop.Orbit("Vall", 50e3, 2), At("L", "Laythe", 70e3), At("M", "Laythe", 150e3) },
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
        [InlineData("three", false, 1)]
        [InlineData("three level ones", true, 8)]
        [InlineData("three, one tilted", true, 7)]
        [InlineData("two", false, 7)]
        [InlineData("orbit, then a station", false, 8)]
        [InlineData("station, then an orbit", false, 8)]
        [InlineData("from a station", true, 8)]
        [InlineData("Jool first", false, 8)]
        [InlineData("base, then a station", false, 8)]
        [InlineData("station, then a base", true, 8)]
        [InlineData("there and back", false, 5)]
        [InlineData("tilted", false, 6)]
        [InlineData("stretched", false, 8)]
        [InlineData("far ones", false, 4)]
        [InlineData("three laps later", true, 8)]
        public void EveryLaunchDocksWithTheStationsInItsReach(string flight, bool route, int meetAll)
        {
            LoopFlight l = Played(route, Flights[flight]);
            const int launches = 8;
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

        // catches: a route timed to three stations in steep orbits, which seldom are in place together, so hardly a ship would leave.
        [Fact]
        public void ARouteWithThreeSteepStations_IsTimedToTheMoonsAlone()
        {
            LoopFlight l = Played(true, Flights["three"]);
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            Assert.NotNull(plan.MoonAim);
            Assert.Null(plan.MoonStations);
            Assert.False(plan.SkipsMissedStations);
            Assert.All(LaunchTable.First(l.Unit, 6), a => Assert.False(l.Unit.Launches.LeavesOut(a.Cycle)));
        }

        // catches: cargo handed over by a ship that flies past its station, a run counted as missed that never left, and a row
        // that promises a ship no one sees leave.
        [Fact]
        public void ARouteSendsNoShipThatWouldMissAStation()
        {
            LoopFlight l = Played(true, Flights["from a station"]);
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
            Assert.Equal(2 * sent, got.Count);
            // A launch is forgotten once its ship leaves again.
            Assert.InRange(l.Route.HeldLaunches?.Count ?? 0, 0, u.Ships.Count + 1);
        }

        // catches: a ship drawn and counted as under way that would miss a station, because it left before the route looked at its
        // launches for the first time.
        [Fact]
        public void ALaunchNobodyChecked_StillSendsNoShipThatWouldMissAStation()
        {
            LoopFlight l = Played(true, Flights["from a station"]);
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
        [InlineData("steepest")]
        [InlineData("two round one moon")]
        [InlineData("three slow ones")]
        [InlineData("four")]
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
            LoopFlight l = Played(true, Flights["from a station"]);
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
            GhostPlaybackLogic.LoopUnit u = Played(true, Flights["from a station"]).Unit;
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
