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
                case "to a base and back": return new[] { Pad(), Stop.AtBase("B", "Duna"), Pad() };
                default: throw new ArgumentException(name);
            }
        }

        private LoopFlight Fly(string way, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Way(way));
            made.Name = "docks";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private AuditResult Audit(LoopFlight f, int launches)
        {
            AuditResult audit = RuleAudit.Run(f, launches);
            foreach (string said in log.Where(l => l.Contains("tour=") || l.Contains("not timed past") || l.Contains("launch worked out") || l.Contains("Launch plan")).Distinct().Take(12))
                output.WriteLine(said);
            output.WriteLine(audit.Table());
            return audit;
        }

        private static void DocksEveryTime(LoopFlight f, AuditResult audit)
        {
            Assert.True(f.Unit.DrawsEachLaunch, "is not aimed as a whole");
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
        public void ATourDocksAtEveryLaunch(string way, bool route)
        {
            LoopFlight f = Fly(way, route);
            DocksEveryTime(f, Audit(f, 2));
        }

        // The player pushed the station along its orbit while a ship is on its way to it.
        // catches: that ship put on another path in mid flight; and launches that miss the station from then on.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationPushedAlong_LeavesTheRunUnderWay_AndTheNextOneMeetsIt(bool route)
        {
            LoopFlight f = Fly("past Eve to a station as it came", route);
            double launch = LaunchTable.First(f.Unit, 2)[1].UT, now = launch + 0.5 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            ILaunchPath path = f.Unit.PathOf(1);
            uint pid = world.StationPids.Single();
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.meanAnomalyAtEpoch -= 0.7;
            world.AddStation(pid, null, "later", orbit);
            world.ClockUT = now;

            LoopFlight after = new LoopFlight
            {
                World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission, Route = f.Route, NowUT = now,
            }.Build();

            Assert.Equal(launch, LaunchTable.First(after.Unit, 2)[1].UT, 3);
            Assert.Same(path, after.Unit.PathOf(1));
            AuditResult audit = Audit(after, 3);
            AuditRow[] docks = audit.Of(LoopEventKind.Dock).ToArray();
            Assert.InRange(docks[docks.Length - 1].MissMeters, 0.0, 5.0);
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
    }
}
