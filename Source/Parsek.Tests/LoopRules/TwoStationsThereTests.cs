using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight round the Sun that docks with two real stations round its target, one after the other
    /// (<see cref="Reaim.StationMetNext"/>): the arrival is timed to the first, and the ship stays docked there until the
    /// second one is where the way on leads.
    /// </summary>
    [Collection("Sequential")]
    public class TwoStationsThereTests : IDisposable
    {
        private const int Launches = 12;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public TwoStationsThereTests(ITestOutputHelper output)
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

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static readonly Dictionary<string, Stop[]> Flights = new Dictionary<string, Stop[]>
        {
            ["up"] = new[] { Pad, At("A", "Duna", 60e3), At("B", "Duna", 300e3) },
            ["down"] = new[] { Pad, At("A", "Duna", 300e3), At("B", "Duna", 60e3) },
            ["a little higher"] = new[] { Pad, At("A", "Duna", 100e3), At("B", "Duna", 130e3) },
            ["from a station"] = new[] { At("K", "Kerbin", 200e3), At("A", "Duna", 60e3), At("B", "Duna", 300e3) },
            ["after an orbit"] = new[] { Pad, Stop.Orbit("Duna", 80e3, 3), At("A", "Duna", 200e3), At("B", "Duna", 500e3) },
            ["round Jool"] = new[] { Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("A", "Jool", 1500e3, 0.0), Stop.Station("B", "Jool", 3000e3, 0.0) },
            ["a long stay"] = new[] { Pad, Stop.Station("A", "Duna", 200e3, waitSeconds: 30000.0), At("B", "Duna", 60e3) },
            ["and one more"] = new[] { Pad, At("A", "Duna", 60e3), At("B", "Duna", 200e3), At("C", "Duna", 400e3) },
        };

        private static Stop At(string name, string planet, double height) => Stop.Station(name, planet, height);

        private LoopFlight Played(bool route, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "two stations there";
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = ForgedFlights.Play(world, f, route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static OrbitWaitArrivalAim AimOf(LoopFlight l) => l.Unit.ReaimPlan?.MoonAim as OrbitWaitArrivalAim;

        private AuditResult Audit(LoopFlight l, int launches)
        {
            AuditResult audit = RuleAudit.Run(l, launches);
            foreach (string s in log.Where(s => s.Contains("goes on from") || s.Contains("docks with")).Distinct())
                output.WriteLine(s);
            output.WriteLine(audit.Table());
            return audit;
        }

        // catches: a second station that is missed by as much as it has gone round since the recording.
        [Theory]
        [InlineData("up", false)]
        [InlineData("up", true)]
        [InlineData("down", false)]
        [InlineData("a little higher", false)]
        [InlineData("from a station", false)]
        [InlineData("from a station", true)]
        [InlineData("after an orbit", false)]
        [InlineData("round Jool", false)]
        [InlineData("a long stay", true)]
        public void EveryLaunchDocksWithBoth(string flight, bool route)
        {
            LoopFlight l = Played(route, Flights[flight]);
            WaitsForBoth(l);
            AuditResult audit = Audit(l, Launches);
            Assert.Equal(Launches, audit.Launches.Count);
            Fits(audit);
            for (int i = 1; i < Launches; i++)
                Assert.True(l.Unit.Launches.EndUT(i - 1) < audit.Launches[i].LaunchUT, "launch " + i + " goes before the one before is over");
        }

        private static void WaitsForBoth(LoopFlight l, bool secondAsRecorded = false)
        {
            Assert.True(AimOf(l)?.IsDocked);
            Assert.Equal(secondAsRecorded, l.Unit.ReaimPlan.Value.NextStation?.AsRecorded);
        }

        // With `but`, every dock except those with that station.
        private static void Fits(AuditResult audit, uint but = 0u)
        {
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Dock, LoopEventKind.Undock })
                foreach (AuditRow r in audit.Of(kind).Where(r => but == 0u || r.Event.StationPid != but))
                    Assert.True(r.MissMeters < 5.0, r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason);
            Assert.InRange(audit.WorstJump, 0.0, 100.0);
            Assert.All(audit.Launches, a => Assert.Empty(a.Unplaced));
            Assert.All(audit.Launches, a => Assert.Empty(a.Missing));
            Assert.All(audit.Launches, a => Assert.DoesNotContain(a.Waits, w => w.Where == WaitWhere.Edge && !w.Leaving && w.Seconds > 1.0));
        }

        private uint Pid(double height) => world.StationPids.Single(p => world.StationBody(p) == "Duna"
            && Math.Abs(world.StationOrbit(p).semiMajorAxis - world["Duna"].Radius - height) < 1000.0);

        private uint First => Pid(60e3);
        private uint Second => Pid(300e3);

        // Two stations a few kilometres apart in height come by each other once in many laps, and a stretched one swings ahead
        // and back meanwhile.
        // catches: a search that never settles there, or ends at the wrong one of several meetings.
        [Theory]
        [InlineData(4e3, 0.0)]
        [InlineData(4e3, 0.01)]
        [InlineData(-4e3, 0.01)]
        [InlineData(12e3, 0.01)]
        public void TwoStationsNearlyTogether_AreMetTooAfterALongWait(double higher, double stretch)
        {
            LoopFlight l = Played(false, Pad, Stop.Station("A", "Duna", 200e3, 0.0), Stop.Station("B", "Duna", 200e3 + higher, 0.0, stretch));
            WaitsForBoth(l);
            AuditResult audit = Audit(l, 6);
            Fits(audit);
            Assert.True(audit.Launches.Max(a => l.Unit.ArrivalTurnSource.SecondWait.Seconds(a.Cycle)) > world.Bodies.RotationPeriod("Duna"));
        }

        // catches: a search that goes back and forth between no wait and a whole round of it, and has the ship leave from where
        // its station is not.
        [Theory]
        [InlineData(100e3, 200e3)]
        [InlineData(200e3, 230e3)]
        [InlineData(300e3, 100e3)]
        public void WhateverTheTurn_TheShipLeavesWhereItsStationIs(double first, double second)
        {
            LoopFlight l = Played(false, Pad, Stop.Station("A", "Duna", first, 0.0), Stop.Station("B", "Duna", second, 0.0, 0.02));
            WaitsForBoth(l);
            OrbitWaitArrivalAim aim = AimOf(l);
            double radius = world["Duna"].Radius + first, lap = 2.0 * Math.PI * Math.Sqrt(radius * radius * radius / world["Duna"].gravParameter);
            var any = new Random(7);
            for (int i = 0; i < 4000; i++)
            {
                double shift = any.NextDouble() * 1e8, psi = any.NextDouble() * 360.0 - 180.0;
                double wait = aim.WaitSeconds(shift, psi), further = aim.InWindow(shift).WayOnExtraDegrees(psi, out _);
                Assert.True(Math.Abs(Math.IEEERemainder(wait / lap * 360.0 - further, 360.0)) < 1e-3,
                    "after " + wait.ToString("F1", IC) + " s, turned by " + further.ToString("F2", IC) + " deg");
            }
        }

        // A stay in samples has no orbit of its own to go on round.
        [Fact]
        public void AStayRecordedInSamples_WaitsForTheSecondStationToo()
        {
            LoopFlight l;
            ForgeWriter.SampledStays = 1;
            try { l = Played(false, Flights["up"]); }
            finally { ForgeWriter.SampledStays = 0; }
            WaitsForBoth(l);
            Assert.True(AimOf(l).StayOrbit.HasValue);
            Fits(Audit(l, 6));
        }

        // A third station is not waited for.
        [Fact]
        public void WithAThirdStation_TheFirstTwoAreMet()
        {
            LoopFlight l = Played(false, Flights["and one more"]);
            WaitsForBoth(l);
            AuditResult audit = Audit(l, 6);
            uint third = Pid(400e3);
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            foreach (AuditRow r in audit.Of(LoopEventKind.Dock).Where(r => r.Event.StationPid != third))
                Assert.True(r.MissMeters < 5.0, r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC));
        }

        // catches: a loop that stops, or launches at other times, because one of the stations is not where it was; and one
        // whose way between a real station and the ghost of another has a jump.
        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void AStationThatWasMovedOrLost_ALoopGoesOnWithAGhostOfIt(bool second, bool moved)
        {
            LoopFlight l = Played(false, Flights["up"]);
            string there = LaunchesOf(l);
            uint pid = second ? Second : First;
            Change(pid, moved);
            LoopFlight again = Again(l);
            Assert.Equal(there, LaunchesOf(again));
            WaitsForBoth(again, second);
            Assert.Equal(!second, again.Unit.ReaimPlan.Value.ArrivalStationAsRecorded);
            Fits(Audit(again, 6), pid);
        }

        // catches: a supply route that flies to a second station that is not there, or never flies again when it is back.
        [Fact]
        public void ARoute_HoldsWhileTheSecondStationIsAway_AndGoesOnWhenItIsBack()
        {
            LoopFlight l = Played(true, Flights["up"]);
            string there = LaunchesOf(l), signature = Signature(l);
            uint pid = Second;
            OrbitSegment orbit = world.StationOrbit(pid);
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            Change(pid, true);
            Assert.NotEqual(signature, Signature(l));
            Again(l);
            Assert.True(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out int stop, out _));
            output.WriteLine("held for stop " + stop);
            world.RemoveStation(pid);
            world.AddStation(pid, null, "back", orbit);
            Assert.Equal(there, LaunchesOf(Again(l)));
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
        }

        // catches: the next run's length told without its wait at the first station.
        [Fact]
        public void TheLengthOfTheNextRun_HoldsItsWaitAtTheFirstStation()
        {
            LoopFlight l = Played(true, Flights["up"]);
            AuditResult audit = Audit(l, 4);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => l.Unit;
            try
            {
                for (long k = 1; k < 4; k++)
                {
                    double launchUT = audit.Launches[(int)k].LaunchUT;
                    double dockUT = audit.Rows.Where(r => r.Launch == k && r.Event.Kind == LoopEventKind.Dock).Max(r => r.LiveUT);
                    Assert.InRange(launchUT + RouteOrchestrator.NextRunTransitSeconds(l.Route, launchUT - 100.0) - dockUT, -30.0, 30.0);
                }
            }
            finally { RouteOrchestrator.LoopUnitResolverForTesting = null; }
        }

        // catches: a flight that waits for a station no wait leads to, one that says nothing about it, and one that then
        // misses the first station as well.
        [Theory]
        [InlineData("the second one tilted", "no turn about the pole follows the second station")]
        [InlineData("the first one tilted", "no turn about the pole follows the first station")]
        [InlineData("the first one stretched", "stretched or tilted")]
        [InlineData("both on one orbit", "nearly together")]
        [InlineData("back to the first one", "comes back to the first station")]
        [InlineData("and down", "comes down to the planet's ground")]
        public void WhereThatDoesNotFit_TheFirstStationIsMetAlone_AndTheLogSaysWhy(string which, string why)
        {
            LoopFlight l = Played(false,
                which == "the second one tilted" ? new[] { Pad, At("A", "Duna", 60e3), Stop.Station("B", "Duna", 300e3, 15.0) }
                : which == "the first one tilted" ? new[] { Pad, Stop.Station("A", "Duna", 60e3, 15.0), Stop.Station("B", "Duna", 300e3, 0.0) }
                : which == "the first one stretched" ? new[] { Pad, Stop.Orbit("Duna", 80e3), Stop.Station("A", "Duna", 300e3, 0.0, 0.022), At("B", "Duna", 600e3) }
                : which == "and down" ? new[] { Pad, At("A", "Duna", 60e3), At("B", "Duna", 300e3), Stop.Ground("Duna") }
                : which == "back to the first one" ? new[] { Pad, At("A", "Duna", 60e3), At("B", "Duna", 300e3), Stop.Again("A") }
                : new[] { Pad, At("A", "Duna", 200e3), At("B", "Duna", 200e3) });
            foreach (string s in log.Where(s => s.Contains("goes on from") || s.Contains("landing turn")).Distinct().Take(6))
                output.WriteLine(s);
            Assert.Null(l.Unit.ReaimPlan?.NextStation);
            Assert.Null(l.Unit.ArrivalTurnSource?.SecondWait);
            Assert.Contains(log, s => s.Contains("goes on from") && s.Contains(why));
            AuditResult audit = Audit(l, 6);
            uint first = l.Unit.ReaimPlan.Value.ArrivalStationPid;
            foreach (IGrouping<long, AuditRow> g in audit.Of(LoopEventKind.Dock).Where(r => r.Event.StationPid == first).GroupBy(r => (long)r.Launch))
                Assert.InRange(g.OrderBy(r => r.LiveUT).First().MissMeters, 0.0, 5.0);
        }

        // catches: a run launched by 1.0.5 that starts to wait at the station halfway.
        [Fact]
        public void ARunLaunchedByAnEarlierVersion_KeepsItsClock()
        {
            LoopFlight l = Played(false, Flights["up"]);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit earlier));
            Assert.Null(earlier.ArrivalTurnSource?.SecondWait);
            Assert.Null(earlier.ReaimPlan?.NextStation);
        }

        private static string LaunchesOf(LoopFlight f) => string.Join(" ", LaunchTable.First(f.Unit, 5).Select(l => l.UT.ToString("F1", IC)));

        private string Signature(LoopFlight f) => MissionLoopUnitBuilder.BuildSignature(
            new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);

        private void Change(uint pid, bool moved)
        {
            OrbitSegment orbit = world.StationOrbit(pid);
            world.RemoveStation(pid);
            orbit.semiMajorAxis *= 1.5;
            if (moved)
                world.AddStation(pid, null, "moved", orbit);
        }

        // The same flight, built again in the same session.
        private LoopFlight Again(LoopFlight f) => new LoopFlight
        {
            World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission,
            Route = f.Route, NowUT = f.NowUT,
        }.Build();
    }
}
