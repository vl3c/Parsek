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
                world.StandEmpty();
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

        // The clock waits docked before the launch planet is left, and the ships are aimed at two moons at the other end.
        // catches: the two waits of one launch counted twice, or one of the two aims left out.
        [Fact]
        public void UpToAStation_ThenToTwoMoonsOfAnotherPlanet_MeetsAllOnEveryLaunch()
        {
            LoopFlight f = Fly(false, Pad("Kerbin"), Station("K", "Kerbin", 200e3, 0.0, 0.0),
                Stop.Orbit("Tylo", 50e3, 2), Stop.Orbit("Laythe", 80e3, 2), Stop.Ground("Laythe"));
            AuditResult audit = Audit(f);
            Assert.NotNull(f.Unit.MoonLaunch?.Climb);
            Assert.IsType<MoonsArrivalAim>(f.Unit.ReaimPlan.Value.MoonAim);
            Met(audit, "loop ");
        }

        // catches: a flight the way up of which cannot be timed left without a word, or worse off than before.
        [Theory]
        [InlineData("two before", "docks more than once")]
        [InlineData("comes back", "comes down again")]
        [InlineData("twice", "docks more than once")]
        [InlineData("too rare", "passes too rarely")]
        public void AFlightWhoseWayUpCannotBeTimed_SaysWhy_AndKeepsItsLook(string which, string why)
        {
            // Just under the height at which a station stands still over the ground.
            var stops = new List<Stop> { Pad("Kerbin"), Station("K", "Kerbin", which == "too rare" ? 2860e3 : 200e3, 0.0, 0.0) };
            if (which == "twice")
            {
                stops.Add(Stop.Ground("Kerbin", 0.0, 30.0));
                stops.Add(Stop.Again("K"));
            }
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

        // catches: the wait for the second moon of the target left out: the shown arrival was up to 25 days early.
        [Fact]
        public void TheLengthOfTheNextRun_CountsTheWaitForASecondMoon()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-laythe-tylo-stations", true);
            AuditResult audit = Audit(f, 4);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => f.Unit;
            try
            {
                foreach (long launch in audit.Rows.Select(r => r.Launch).Distinct().Skip(1))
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
            // A hair tilted or stretched it stands beside the turned path, which the ship is back on after its first coast.
            Assert.True(audit.WorstJump < Situations.JumpMeters, way + "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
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

        // catches: the stay a launch leaves out counted against the wait that takes its place, which refuses a flight
        // with room to spare.
        [Fact]
        public void AStationThatPassesRarely_IsWaitedFor_WhereTheStayLeftOutMakesRoom()
        {
            LoopFlight f = Fly(false, Pad("Kerbin"), Station("K", "Kerbin", 200e3, 30.0, 0.0), Stop.Station("D", "Duna", 100e3, 0.0, 0.0, 8e6));
            ClimbToStation climb = f.Unit.MoonLaunch?.Climb;
            Assert.NotNull(climb);
            double flown = GhostPlaybackLogic.CompressSpanUT(f.Unit.SpanEndUT, f.Unit.LoiterCuts) - f.Unit.SpanStartUT;
            Assert.True(f.Unit.SpanEndUT - f.Unit.SpanStartUT + climb.LongestWaitSeconds > f.Unit.CadenceSeconds);
            for (long k = 0; k < 8; k++)
                Assert.True(f.Unit.LaunchUTForCycle(k) + flown + f.Unit.MoonLaunch.WindowAt(k).WaitSeconds < f.Unit.LaunchUTForCycle(k + 1));
            Met(Audit(f), "loop ");
        }

        // catches: orbits before the undock turned about the station's orbit while the samples between them ride the ground,
        // and a docked ship that stands over one spot of the ground, or jumps, because its stay was recorded in samples.
        [Theory]
        [InlineData(30.0, false, 0)]
        [InlineData(170.0, false, 0)]
        [InlineData(30.0, true, 0)]
        [InlineData(170.0, true, 1)]
        [InlineData(0.0, true, 1)]
        [InlineData(0.0, true, 2)]
        public void OnTheWayUp_AndDocked_TheShipGoesOnWithoutAStep(double tilt, bool lost, int sampled)
        {
            LoopFlight f;
            ForgeWriter.SampledStays = sampled;
            try
            {
                f = Fly(false, Pad("Kerbin"), Stop.Station("K", "Kerbin", 200e3, tilt, 0.0, 900.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            }
            finally { ForgeWriter.SampledStays = 0; }
            if (lost)
                Change(world.StationPids.Single(p => world.StationBody(p) == "Kerbin"), false);
            f = Again(f);
            ClimbToStation climb = f.Unit.MoonLaunch?.Climb;
            Assert.NotNull(climb);
            Assert.Equal(sampled, climb.StayRecordings?.Count ?? 0);
            for (long k = 0; k < 3; k++)
            {
                double launch = f.Unit.LaunchUTForCycle(k), dock = launch + climb.DockUT - f.Unit.SpanStartUT;
                double undock = dock + climb.UndockUT - climb.DockUT - climb.StayCutSeconds + f.Unit.MoonLaunch.WindowAt(k).WaitSeconds;
                var probe = new ReplayProbe(f);
                (Vector3d At, ProbeGhost Ghost) Ship(double live)
                {
                    ProbeGhost g = probe.Flight(live).Where(x => x.Placed).OrderBy(x => f.Committed[x.Member].StartUT).Last();
                    return (g.Pos - world.BodyPos("Kerbin", live), g);
                }
                // Across every place one recorded stretch hands over to the next on the way up; docked, also some of the wait.
                var seconds = f.Unit.MemberIndices.SelectMany(i => f.Committed[i].TrackSections).Select(t => launch + t.endUT - f.Unit.SpanStartUT - 0.5)
                    .Where(ut => ut < dock - 2.0).Distinct().ToList();
                Assert.True(seconds.Count > 3);
                if (lost)
                    seconds.AddRange(Enumerable.Range(1, 12).Select(n => dock + n)
                        .Concat(Enumerable.Range(1, 12).Select(n => undock - 1.5 - n)).Concat(Enumerable.Range(1, 8).Select(n => dock + n * (undock - dock) / 9.0)));
                foreach (double live in seconds)
                {
                    (Vector3d from, ProbeGhost ship) = Ship(live);
                    double step = (Ship(live + 1.0).At - from).magnitude;
                    Assert.True(step < 2600.0 && (live < dock || step > 1500.0),
                        "launch " + k + " steps " + step.ToString("F0", IC) + " m at " + ship.ReplayUT.ToString("F1", IC));
                    // The line of the samples is not drawn meanwhile: an icon would ride it.
                    Assert.Equal(sampled > 0 && live > dock && ship.ReplayUT >= climb.StayOrbit.Value.startUT && ship.ReplayUT < climb.UndockUT,
                        GhostPlaybackLogic.FliesOffItsSamples(ship.Member, f.Committed[ship.Member], live, ship.ReplayUT, f.Units));
                    if (live > dock && probe.Map(ship.Member, live, out ProbeGhost map) && map.Placed)
                        Assert.InRange((map.Pos - ship.Pos).magnitude, 0.0, 100.0);
                }
            }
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
