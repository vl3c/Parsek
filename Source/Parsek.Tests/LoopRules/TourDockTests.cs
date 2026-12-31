using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights past other planets that dock with a station at the end or on the way: every launch finds the station where the
    /// flight had it, exactly, as it finds the ground of a landing.
    /// </summary>
    [Collection("Sequential")]
    public class TourDockTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public TourDockTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop[] Way(string name)
        {
            switch (name)
            {
                case "past Eve to a station as it came": return new[] { Pad(), Stop.FlyBy("Eve", 120e3), Stop.Station("D", "Duna", 60e3) };
                case "past Eve to a level station": return new[] { Pad(), Stop.FlyBy("Eve", 120e3), Stop.Station("D", "Duna", 100e3, 0.0) };
                case "past Eve to a stretched station": return new[] { Pad(), Stop.FlyBy("Eve", 120e3), Stop.Station("D", "Duna", 100e3, double.NaN, 0.02) };
                case "to a station and back": return new[] { Pad(), Stop.Station("D", "Duna", 60e3), Pad() };
                case "to a station, then on to Eve": return new[] { Pad(), Stop.Station("D", "Duna", 60e3), Stop.Orbit("Eve", 150e3) };
                case "from a station past Eve to a station": return new[] { Stop.Station("K", "Kerbin", 200e3), Stop.FlyBy("Eve", 120e3), Stop.Station("D", "Duna", 60e3) };
                case "from a station to a planet and back to it": return new[] { Stop.Station("K", "Kerbin", 200e3), Stop.Orbit("Duna", 100e3, 3), Stop.Again("K") };
                case "to a station, home as soon as it leaves": return new[] { Pad(), Stop.Station("D", "Duna", 100e3), Pad() };
                case "twice to a station, laps between": return new[] { Pad(), Stop.Station("D", "Duna", 100e3), Stop.Orbit("Duna", 300e3, 20), Stop.Again("D"), Pad() };
                case "twice to a station, laps between, then on to Eve": return new[] { Pad(), Stop.Station("D", "Duna", 100e3), Stop.Orbit("Duna", 300e3, 20), Stop.Again("D"), Stop.Orbit("Eve", 150e3) };
                case "to two stations": return new[] { Pad(), Stop.Station("D", "Duna", 100e3), Stop.Station("E", "Eve", 200e3) };
                case "to two stations of one planet": return new[] { Pad(), Stop.Station("D", "Duna", 100e3), Stop.Station("E", "Duna", 300e3) };
                case "to a station at home, then to one of another planet": return new[] { Pad(), Stop.Station("K", "Kerbin", 200e3), Stop.Station("D", "Duna", 100e3) };
                case "to a base and back": return new[] { Pad(), Stop.AtBase("B", "Duna"), Pad() };
                default: throw new ArgumentException(name);
            }
        }

        private LoopFlight Fly(string way, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Way(way));
            made.Name = "docks";
            if (way == "to a station, home as soon as it leaves")
                BurnsSoonAfterTheUndock(made);
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // A tenth of the lap a forged ship coasts after its undock: no whole lap of its own is left between the dock and the burn.
        private static void BurnsSoonAfterTheUndock(ForgedFlight made)
        {
            double undock = made.Itinerary.Single(e => e.Kind == ForgedEventKind.Undock).UT;
            foreach (Recording r in made.Committed)
                for (int i = 0; i < r.OrbitSegments.Count; i++)
                {
                    OrbitSegment s = r.OrbitSegments[i];
                    if (s.bodyName != "Duna" || s.startUT < undock || s.eccentricity >= 1.0)
                        continue;
                    s.endUT = s.startUT + 0.1 * (s.endUT - s.startUT);
                    r.OrbitSegments[i] = s;
                }
        }

        private AuditResult Audit(LoopFlight f, int launches)
        {
            AuditResult audit = RuleAudit.Run(f, launches);
            foreach (string said in log.Where(l => l.Contains("tour=") || l.Contains("not timed past") || l.Contains("launch worked out") || l.Contains("Launch plan")).Distinct().Take(12))
                output.WriteLine(said);
            output.WriteLine(audit.Table());
            return audit;
        }

        private double StationPeriod(OrbitSegment orbit)
            => 2.0 * Math.PI * Math.Sqrt(Math.Pow(orbit.semiMajorAxis, 3) / world.Bodies.GravParameter(orbit.bodyName));

        private static void DocksEveryTime(LoopFlight f, AuditResult audit)
        {
            Assert.True(f.Unit.DrawsEachLaunch, "is not aimed as a whole");
            Assert.NotEmpty(audit.Of(LoopEventKind.Dock));
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            if (audit.Of(LoopEventKind.Undock).Any())
                Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.InRange(audit.WorstJump, 0.0, Situations.JumpMeters);
        }

        // catches: a flight past Eve to a station round Duna timed by its first part alone, its dock hundreds of km off.
        [Theory]
        [InlineData("past Eve to a station as it came", false)]
        [InlineData("past Eve to a station as it came", true)]
        [InlineData("past Eve to a level station", false)]
        [InlineData("past Eve to a stretched station", false)]
        [InlineData("to a station and back", false)]
        [InlineData("to a station, then on to Eve", false)]
        [InlineData("to a base and back", false)]
        [InlineData("from a station past Eve to a station", false)]
        [InlineData("from a station past Eve to a station", true)]
        [InlineData("from a station to a planet and back to it", false)]
        [InlineData("twice to a station, laps between", false)]
        [InlineData("twice to a station, laps between, then on to Eve", false)]
        [InlineData("to a station, home as soon as it leaves", false)]
        public void ATourDocksAtEveryLaunch(string way, bool route)
        {
            LoopFlight f = Fly(way, route);
            DocksEveryTime(f, Audit(f, 2));
        }

        // catches: the first stretch after an undock drawn from the ship's own samples, off the real station it leaves by whatever
        // the aim misses it by.
        [Fact]
        public void BesideTheRealStation_TheShipIsDrawnAgainstIt()
        {
            LoopFlight f = Fly("to a station and back", false);
            Assert.True(f.Unit.DrawsEachLaunch);
            LaunchTable.Launch first = LaunchTable.First(f.Unit, 1).Single();
            int read = 0;
            foreach (int member in f.Unit.MemberIndices)
                foreach (TrackSection s in f.Committed[member].TrackSections.Where(t => !string.IsNullOrEmpty(t.anchorRecordingId)))
                {
                    double ut = 0.5 * (s.startUT + s.endUT);
                    Assert.False(GhostPlaybackLogic.DrawsFromOwnSamples(f.Unit, f.Committed[member], first.UT + ut - f.Unit.SpanStartUT, ut));
                    read++;
                }
            Assert.True(read > 0, "nothing is recorded beside the station's own row");
        }

        // The player pushed the station along its orbit while a ship is on its way to it.
        // catches: that ship put on another path in mid flight; and launches that miss the station from then on.
        [Theory]
        [InlineData("past Eve to a station as it came", false, 0.0, true)]
        [InlineData("past Eve to a station as it came", true, 0.0, false)]
        [InlineData("to a station, home as soon as it leaves", false, 1e-5, false)]
        [InlineData("to two stations", true, 1e-5, false)]
        public void AStationPushedAlong_LeavesTheRunUnderWay_AndTheNextOneMeetsIt(string way, bool route, double wider, bool finishes)
        {
            LoopFlight f = Fly(way, route);
            double launch = LaunchTable.First(f.Unit, 2)[1].UT, now = launch + 0.5 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            ILaunchPath path = f.Unit.PathOf(1);
            uint pid = world.StationPids.First();
            OrbitSegment orbit = world.StationOrbit(pid);
            double perSecond = 2.0 * Math.PI / StationPeriod(orbit);
            orbit.meanAnomalyAtEpoch = (orbit.meanAnomalyAtEpoch - 0.7 + perSecond * (now - orbit.epoch)) % (2.0 * Math.PI);
            orbit.epoch = now;
            orbit.semiMajorAxis *= 1.0 + wider;
            world.AddStation(pid, null, "later", orbit);
            world.ClockUT = now;

            LoopFlight after = new LoopFlight
            {
                World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission, Route = f.Route, NowUT = now,
            }.Build();

            // Its path was aimed at where the station was then, so a looped ship finishes that run with a ghost of it.
            GhostPlaybackLogic.LoopUnit flying = after.Unit.EarlierRun?.Unit ?? after.Unit;
            Assert.Equal(launch, LaunchTable.First(flying, 2)[1].UT, 3);
            Assert.Same(path, flying.PathOf(1));
            Assert.Equal(finishes, after.Unit.EarlierRun != null);
            AuditResult audit = Audit(after, 3);
            AuditRow[] docks = audit.Of(LoopEventKind.Dock).ToArray();
            Assert.InRange(docks[docks.Length - 1].MissMeters, 0.0, 5.0);
        }

        // A visit left the station where it was, on laps a quarter of a metre wider: nothing today, kilometres in some years.
        // catches: launches still timed to the orbit it had before.
        [Fact]
        public void AStationVisited_IsMetByLaunchesYearsLaterToo()
        {
            LoopFlight f = Fly("past Eve to a station as it came", true);
            double asFlown = FromTheStationOnItsOwnPath(f, Audit(f, 1).Of(LoopEventKind.Dock).First());
            double now = LaunchTable.First(f.Unit, 1)[0].UT - 1000.0;
            uint pid = world.StationPids.First();
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.meanAnomalyAtEpoch = (orbit.meanAnomalyAtEpoch + 2.0 * Math.PI / StationPeriod(orbit) * (now - orbit.epoch)) % (2.0 * Math.PI);
            orbit.epoch = now;
            orbit.semiMajorAxis *= 1.0 + 6e-7;
            world.AddStation(pid, null, "visited", orbit);
            world.ClockUT = now;
            LoopFlight after = new LoopFlight
            {
                World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission, Route = f.Route, NowUT = now,
            }.Build();
            AuditResult audit = Audit(after, 3);
            DocksEveryTime(after, audit);
            foreach (AuditRow dock in audit.Of(LoopEventKind.Dock))
                Assert.InRange(FromTheStationOnItsOwnPath(after, dock), asFlown - 50.0, asFlown + 50.0);
        }

        // The last stretch is drawn against the live station, so the audit's dock is met on any path: how far the launch's own
        // orbit is from the station at the end of the last orbit before the dock.
        private double FromTheStationOnItsOwnPath(LoopFlight f, AuditRow dock)
        {
            OrbitSegment Last(IEnumerable<OrbitSegment> orbits)
                => orbits.Where(s => s.bodyName == dock.Event.Body && s.startUT < dock.Event.UT).OrderBy(s => s.startUT).Last();
            Vector3d Place(OrbitSegment orbit, double ut)
            {
                world.AddStation(1u, null, "the ship", orbit);
                Vector3d at = world.StationPos(1u, ut) - world.BodyPos(orbit.bodyName, ut);
                world.RemoveStation(1u);
                return at;
            }
            Vector3d Station(double ut) => world.StationPos(dock.Event.StationPid, ut) - world.BodyPos(dock.Event.Body, ut);
            List<OrbitSegment> recorded = f.Committed[dock.Event.Member].OrbitSegments;
            OrbitSegment flown = Last(f.Unit.PathOf(dock.Launch).OrbitsOf(dock.Event.Member, recorded));
            double before = dock.Event.UT - Math.Min(flown.endUT, dock.Event.UT);
            double apart = (Place(flown, dock.Event.UT - before) - Station(dock.LiveUT - before)).magnitude;
            output.WriteLine("launch " + dock.Launch + " on its own path " + apart.ToString("F0") + " m from the station, " + before.ToString("F1") + " s before the dock");
            return apart;
        }

        // The station is gone from its orbit: a loop flies on with a ghost of it, a supply route holds.
        // catches: a kept unit that does not notice; a loop timed anew, or to where the station is now; a route sent to a
        // station that is not there.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationThatWasMoved_ALoopFliesOnWithAGhostOfIt_AndARouteHolds(bool route)
        {
            LoopFlight f = Fly("past Eve to a station as it came", route);
            string Signature() => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);
            string before = Signature();
            Assert.Equal(before, Signature());
            double[] there = LaunchTable.First(f.Unit, 2).Select(l => l.UT).ToArray();
            uint pid = world.StationPids.Single();
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.semiMajorAxis *= 1.5;
            world.AddStation(pid, null, "moved", orbit);
            Assert.NotEqual(before, Signature());

            LoopFlight after = new LoopFlight
            {
                World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission, Route = f.Route, NowUT = f.NowUT,
            }.Build();

            Assert.Equal(route, Parsek.Logistics.RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _));
            if (route)
                return;
            Assert.True(after.Unit.DrawsEachLaunch, "is not aimed as a whole");
            double[] now = LaunchTable.First(after.Unit, 2).Select(l => l.UT).ToArray();
            for (int i = 0; i < 2; i++)
                Assert.InRange(now[i], there[i] - 60.0, there[i] + 60.0);
            AuditResult audit = Audit(after, 2);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.InRange(audit.WorstJump, 0.0, Situations.JumpMeters);
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
        }

        // A supply route that goes on from its first station to another planet's: each of the two times its launches.
        // catches: a kept unit that does not notice the second one was pushed; a route sent while either is off its orbit.
        [Theory]
        [InlineData("to two stations", true)]
        [InlineData("to two stations of one planet", false)]
        [InlineData("to a station at home, then to one of another planet", false)]
        public void ARouteToTwoStations_NoticesAndHoldsForEither(string way, bool aimed)
        {
            LoopFlight f = Fly(way, true);
            if (aimed)
                DocksEveryTime(f, Audit(f, 1));
            string Signature() => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);
            LoopFlight Again() => new LoopFlight
            {
                World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission, Route = f.Route, NowUT = f.NowUT,
            }.Build();
            bool Holds() => Parsek.Logistics.RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _);
            Assert.False(Holds());
            uint[] pids = world.StationPids.ToArray();
            Assert.Equal(2, pids.Length);
            foreach (uint pid in pids)
            {
                string before = Signature();
                OrbitSegment was = world.StationOrbit(pid), orbit = was;
                orbit.meanAnomalyAtEpoch -= 0.7;
                world.AddStation(pid, null, "pushed", orbit);
                Assert.NotEqual(before, Signature());
                orbit = was;
                orbit.semiMajorAxis *= 1.5;
                world.AddStation(pid, null, "moved", orbit);
                Assert.NotEqual(before, Signature());
                Again();
                Assert.True(Holds(), pid + " moved");
                world.AddStation(pid, null, "back", was);
                Again();
                Assert.False(Holds(), pid + " back");
            }
        }
    }
}
