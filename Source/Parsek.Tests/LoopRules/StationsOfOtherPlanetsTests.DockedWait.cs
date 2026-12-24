using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A flight that goes up from the ground to a real station, waits docked there and then leaves for another planet
    // (ClimbToStation): the launch goes when the station passes over its site, the undock when the window is there.
    public partial class StationsOfOtherPlanetsTests
    {
        private static Stop Pad(string body) => body == "Kerbin" ? Stop.Ground(body, -0.0972, -74.5577) : Stop.Ground(body, 0.0, 30.0);

        // Low and high, a hair tilted or stretched, from a slower ground, and against the turn of the ground.
        [Theory]
        [InlineData("Kerbin", 120e3, 0.0, 0.0, "Duna")]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, "Duna")]
        [InlineData("Kerbin", 800e3, 0.0, 0.0, "Duna")]
        [InlineData("Kerbin", 200e3, 1.0, 0.0, "Duna")]
        [InlineData("Kerbin", 200e3, 0.0, 0.01, "Duna")]
        [InlineData("Kerbin", 200e3, 0.0, 0.02, "Duna")]
        [InlineData("Kerbin", 200e3, 0.0, 0.04, "Duna")]
        [InlineData("Kerbin", 200e3, 3.0, 0.0, "Duna")]
        [InlineData("Kerbin", 200e3, 10.0, 0.0, "Duna")]
        [InlineData("Kerbin", 200e3, 30.0, 0.0, "Duna")]
        [InlineData("Kerbin", 200e3, 60.0, 0.0, "Duna")]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, "Jool")]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, "Moho")]
        [InlineData("Duna", 100e3, 0.0, 0.0, "Kerbin")]
        [InlineData("Eve", 150e3, 0.0, 0.0, "Kerbin")]
        [InlineData("Kerbin", 200e3, 180.0, 0.0, "Duna")]
        public void UpToAStation_AndOnToAnotherPlanet_WaitsDockedUntilItCanLeave(string from, double altitude, double tilt, double stretch, string to)
        {
            foreach (bool route in new[] { false, true })
            {
                RecordingStore.ResetForTesting();
                foreach (uint pid in world.StationPids.ToList())
                    world.RemoveStation(pid);
                LoopFlight.ResetStores();
                LoopFlight f = Fly(route, Pad(from), Station("K", from, altitude, tilt, stretch), Station("D", to, to == "Jool" ? 3000e3 : 100e3, 0.0, 0.0));
                AuditResult audit = Audit(f);
                Met(audit, route ? "route " : "loop ");
                // A route begins at the station it loads at where no launch site is on the planet.
                if (route && from != "Kerbin")
                    continue;
                Assert.True(f.Unit.MoonLaunch?.Climb != null, "is not timed to the station: " + log.LastOrDefault(l => l.Contains("start station")));
                double pass = f.Unit.MoonLaunch.Climb.LongestWaitSeconds + Situations.StopSeconds + 1.0;
                Assert.All(audit.Launches.SelectMany(l => l.Waits).Where(w => w.Where == WaitWhere.Docked && w.Body == from), w => Assert.InRange(w.Seconds, 0.0, pass));
            }
        }

        // What comes after the station: down to the ground, an orbit, or a pass through the air first.
        // catches: a flight past the station timed only when it ends at another one.
        [Theory]
        [InlineData("lands")]
        [InlineData("orbits")]
        [InlineData("brakes")]
        public void UpToAStation_WhateverComesAfterIt_MeetsItOnEveryLaunch(string then)
        {
            var stops = new List<Stop> { Pad("Kerbin"), Station("K", "Kerbin", 200e3, 0.0, 0.0) };
            if (then == "brakes")
                stops.Add(Stop.AirBrake("Duna", 15e3, 2000e3));
            if (then == "orbits")
                stops.Add(Stop.Orbit("Duna", 100e3));
            if (then != "orbits")
                stops.Add(Station("D", "Duna", 100e3, 0.0, 0.0));
            if (then == "lands")
                stops.Add(Stop.Ground("Duna"));
            LoopFlight f = Fly(false, stops.ToArray());
            AuditResult audit = Audit(f);
            Assert.NotNull(f.Unit.MoonLaunch?.Climb);
            Met(audit, "loop ");
        }

        // catches: a flight the way up of which cannot be timed left without a word, or worse off than before.
        [Theory]
        [InlineData("two before", "docks more than once")]
        [InlineData("comes back", "comes down again")]
        public void AFlightWhoseWayUpCannotBeTimed_SaysWhy_AndKeepsItsLook(string which, string why)
        {
            var stops = new List<Stop> { Pad("Kerbin"), Station("K", "Kerbin", 200e3, 0.0, 0.0) };
            if (which == "two before")
                stops.Add(Station("L", "Kerbin", 400e3, 0.0, 0.0));
            if (which == "comes back")
                stops.Add(Pad("Kerbin"));
            stops.Add(Station("D", "Duna", 100e3, 0.0, 0.0));
            LoopFlight f = Fly(false, stops.ToArray());
            Audit(f);
            Assert.Null(f.Unit.MoonLaunch?.Climb);
            Assert.Contains(log, l => l.Contains("keeps today's look") && l.Contains(why));
        }

        // catches: the next run's length told without the wait beside the station and the docked time left out.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheLengthOfTheNextRun_IsTheTimeFromItsLaunchToItsLastDock(bool fromTheGround)
        {
            LoopFlight f = fromTheGround
                ? Fly(true, Pad("Kerbin"), Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0))
                : Fly(true, Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            Assert.NotNull(f.Unit.MoonLaunch);
            AuditResult audit = Audit(f, 3);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => f.Unit;
            try
            {
                foreach (long launch in new[] { 1L, 2L })
                {
                    double launchUT = f.Unit.LaunchUTForCycle(launch);
                    double dockUT = audit.Rows.Where(r => r.Launch == launch && r.Event.Kind == LoopEventKind.Dock).Max(r => r.LiveUT);
                    Assert.InRange(launchUT + RouteOrchestrator.NextRunTransitSeconds(f.Route, launchUT - 100.0) - dockUT, -30.0, 30.0);
                }
            }
            finally { RouteOrchestrator.LoopUnitResolverForTesting = null; }
        }

        private static void Met(AuditResult audit, string way)
        {
            if (audit.Of(LoopEventKind.Liftoff).Any())
                Assert.InRange(audit.Worst(LoopEventKind.Liftoff), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, way + "jumps at an edge: " + audit.WorstEdgeFraction.ToString("F4", IC) + " spheres");
            // A hair tilted or stretched it stands beside the turned path, which the ship crosses to after the undock (todo
            // LOOP-LEAVES-A-STRETCHED-STATION-ACROSS).
            Assert.True(audit.WorstJump < 2.0 * StationLap.MaxMissShare * 800e3, way + "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
            Assert.All(audit.Rows, r => Assert.True(r.Reason == null, r.Event.Name + ": " + r.Reason));
        }

        // catches: a loop that waits for a station that is gone, stands still over the ground while it waits, or launches at
        // other times because of it.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UpToAStationThatWasMovedOrLost_ALoopGoesOnWithAGhostOfIt(bool moved)
        {
            LoopFlight f = Fly(false, Pad("Kerbin"), Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Kerbin");
            string there = Launches(f);
            Change(pid, moved);

            LoopFlight again = Again(f);

            Assert.Equal(there, Launches(again));
            Assert.True(again.Unit.MoonLaunch.Station.AsRecorded);
            AuditResult audit = Audit(again, 3);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
            Assert.InRange(audit.Rows.Where(r => r.Event.StationPid != 0u && r.Event.StationPid != pid).Max(r => r.MissMeters), 0.0, 5.0);
        }

        // catches: a unit kept as it was built although the station on the way up is no longer where it was then.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AChangeOfTheStationOnTheWayUp_IsSeen_AndARouteHoldsForIt(bool route)
        {
            LoopFlight f = Fly(route, Pad("Kerbin"), Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Kerbin");
            string before = Signature(f);
            Assert.Equal(before, Signature(f));
            OrbitSegment there = world.StationOrbit(pid), later = there;
            later.meanAnomalyAtEpoch -= 0.7;
            world.AddStation(pid, null, "later", later);
            Assert.NotEqual(before, Signature(f));
            world.AddStation(pid, null, "back", there);
            Assert.Equal(before, Signature(f));
            Change(pid, true);
            Assert.NotEqual(before, Signature(f));
            if (!route)
                return;
            Again(f);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out int stop, out _));
            Assert.Equal(0, stop);
            world.AddStation(pid, null, "back", there);
            Again(f);
            Assert.False(RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _));
        }
    }
}
