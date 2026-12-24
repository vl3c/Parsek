using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights from one orbiting station down to the ground and up again to another one round the same body
    /// (docs/dev/route-and-loop-rules.md section 3): each launch leaves the first station when that passes over the
    /// recorded ground and waits in the low orbit after its climb for the second one, or on the ground for one that is
    /// tilted or stretched. On made-up flights, played through the product as a loop and as a route and measured by
    /// <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class GroundBetweenStationsTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public GroundBetweenStationsTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static Stop[] Shape(string shape)
        {
            Stop a = Stop.Station("A", "Mun", 20e3), low = Stop.Orbit("Mun", 60e3, 2.3), down = Stop.Ground("Mun", 0.0, 20.0, 3600.0),
                b = Stop.Station("B", "Mun", 200e3);
            switch (shape)
            {
                case "level": return new[] { a, low, down, low, b };
                case "stretched-a-hair": return new[] { Stop.Station("A", "Mun", 20e3, double.NaN, 0.002), low, down, low, Stop.Station("B", "Mun", 200e3, double.NaN, 0.004) };
                case "landing": return new[] { a, low, down, low, b, low, down };
                case "tilted-start": return new[] { Stop.Station("A", "Mun", 20e3, 10.0), low, down, low, b };
                case "tilted": return new[] { a, low, down, low, Stop.Station("B", "Mun", 200e3, 20.0) };
                case "stretched": return new[] { a, low, down, low, Stop.Station("B", "Mun", 200e3, double.NaN, 0.2) };
                case "tilted-way-up": return new[] { a, low, down, Stop.Orbit("Mun", 60e3, 2.3, 5.0), Stop.Station("B", "Mun", 200e3, 5.0) };
                case "three": return new[] { a, low, b, low, down, low, Stop.Station("C", "Mun", 300e3) };
                default: throw new ArgumentException(shape);
            }
        }

        private LoopFlight Fly(string shape, bool route)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape));
            f.PutInStore();
            f.AddStationsTo(world);
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            LoopFlight flight = LoopFlight.FromStore(world, "from station to station by the ground, " + shape);
            flight = route ? flight.AsRoute() : flight.Loop();
            Assert.Null(flight.Refusal);
            return flight;
        }

        private static LowOrbitLaunch LowOrbitOf(LoopFlight f) => f.Unit.RelaunchSchedule?.LadderGrid as LowOrbitLaunch;

        // catches: a launch that leaves Station A, lands or docks with Station B off its place, one that jumps on the
        // way, one that waits a lap of Station A or longer in orbit, and launches with laps of Station A between them.
        // A stretched orbit passes the recorded place a little higher or lower: the ship stands beside it by that much
        // at the undock (todo LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP). A loop's landing after B waits as any landing
        // after a station does, whole laps to within 2% of the orbit (LandingAfterLaps).
        [Theory]
        [InlineData("level", false, 5.0)]
        [InlineData("level", true, 5.0)]
        [InlineData("stretched-a-hair", false, 1000.0)]
        [InlineData("stretched-a-hair", true, 1000.0)]
        [InlineData("landing", false, 4200.0)]
        [InlineData("landing", true, 5.0)]
        public void ItLeavesALandsAndDocksWithB_InPlaceOnEveryLaunch(string shape, bool route, double jumpMeters)
        {
            LoopFlight f = Fly(shape, route);
            Assert.Contains(log, l => l.Contains("method=ground-between-stations"));
            LowOrbitLaunch low = LowOrbitOf(f);
            Assert.NotNull(low);
            AuditResult audit = RuleAudit.Run(f, 6);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Landing, LoopEventKind.Liftoff, LoopEventKind.Dock })
                Assert.True(audit.Worst(kind) < 1.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < jumpMeters, audit.Table());
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 12);
            Assert.True(at.Count == 12);
            double landingWait = shape == "landing" && !route ? world.Bodies.RotationPeriod("Mun") : 0.0;
            for (int i = 0; i < at.Count; i++)
            {
                Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(at[i].Cycle, out LadderLaunch l));
                Assert.InRange(l.Circling?.Seconds ?? 0.0, 0.0, low.PeriodSeconds);
                if (i > 0)
                    Assert.InRange(at[i].UT - at[i - 1].UT, 0.0, f.Unit.SpanEndUT - f.Unit.SpanStartUT + landingWait + 6.0 * low.PeriodSeconds);
            }
        }

        // catches: a station on a tilted or stretched orbit met off its place: the ship stands on the ground until it
        // passes as recorded, for less than the time until Station A comes by again.
        [Theory]
        [InlineData("tilted", false, true)]
        [InlineData("tilted", true, true)]
        [InlineData("stretched", false, true)]
        [InlineData("stretched", true, true)]
        [InlineData("tilted-way-up", false, false)]
        [InlineData("tilted-way-up", true, false)]
        public void ATiltedOrStretchedB_IsWaitedForOnTheGround(string shape, bool route, bool oncePerTurn)
        {
            LoopFlight f = Fly(shape, route);
            Assert.Contains(log, l => l.Contains("method=ground-between-stations"));
            var grid = Assert.IsType<GroundWaitLaunch>(f.Unit.RelaunchSchedule.LadderGrid);
            AuditResult audit = RuleAudit.Run(f, 4);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Landing, LoopEventKind.Liftoff, LoopEventKind.Dock })
                Assert.True(audit.Worst(kind) < 1.0, kind + "\n" + audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Undock) < 5.0 && audit.WorstJump < 5.0, audit.Table());
            Assert.Contains(audit.Launches, l => l.Waits.Any(w => w.Where == WaitWhere.Ground && w.Seconds > 60.0));
            Assert.All(audit.Launches.SelectMany(l => l.Waits).Where(w => w.Where == WaitWhere.Ground), w => Assert.InRange(w.Seconds, 0.0, grid.PeriodSeconds));
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 8);
            double mean = (at[7].UT - at[0].UT) / 7.0;
            Assert.True(mean < (oncePerTurn ? 1.1 : 0.8) * world.Bodies.RotationPeriod("Mun"), "a launch every " + mean + " s");
        }

        // catches: a third station left out.
        [Theory]
        [InlineData("three", false, "third one")]
        [InlineData("three", true, "does not come down between its two stations")]
        public void AThirdStation_KeepsTheTimingItHad(string shape, bool route, string reason)
        {
            LoopFlight f = Fly(shape, route);
            Assert.True(log.Any(l => l.Contains("is not timed from station to station by the ground: ") && l.Contains(reason)),
                string.Join("\n", log.Where(l => l.Contains("Launch plan:") || l.Contains("MissionLoopUnit"))));
            Assert.False(f.Unit.RelaunchSchedule?.LadderGrid is LowOrbitMeeting);
        }

        // catches: a save made while the ship waits that forgets how long, or announces another next launch.
        [Theory]
        [InlineData("level")]
        [InlineData("stretched-a-hair")]
        [InlineData("tilted")]
        public void ASaveWhileItWaits_KeepsTheWaitAndTheNextLaunch(string shape)
        {
            LoopFlight f = Fly(shape, true);
            MissionRelaunchSchedule before = f.Unit.RelaunchSchedule;
            Assert.True(before.TryGetLadderLaunch(1, out LadderLaunch first));
            Assert.True(before.TryGetLadderLaunch(2, out LadderLaunch second));
            Assert.True(first.Circling.Seconds > 0.0);
            double now = first.LaunchUT + first.Circling.AtUT - f.Unit.SpanStartUT + 0.5 * first.Circling.Seconds;
            Assert.True(RouteOrchestrator.RecordLadderBase(f.Route, before, now));
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(f.Route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);
            StationLaunchCommitment.ResetForLoad();
            Mission mission;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            try { mission = RouteBackingMission.BuildMission(loaded, now); }
            finally { RouteOrchestrator.LoopUnitBodyInfoForTesting = null; }
            MissionRelaunchSchedule after = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, f.Trees, f.Committed, 30.0, world.Bodies).UnitsByOwner.Values.Single().RelaunchSchedule;
            foreach (LadderLaunch l in new[] { first, second })
            {
                Assert.True(after.TryGetLadderLaunch(l.Cycle, out LadderLaunch again));
                Assert.Equal(l.LaunchUT, again.LaunchUT, 3);
                Assert.Equal(l.Circling?.Seconds ?? 0.0, again.Circling?.Seconds ?? 0.0, 3);
            }
        }

        // catches: a tilted station left where it is not: launches stand on its passes over the recorded ground alone.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATiltedStationA_IsLeftWhereItIs(bool route)
        {
            LoopFlight f = Fly("tilted-start", route);
            Assert.NotNull(LowOrbitOf(f));
            AuditResult audit = RuleAudit.Run(f, 3);
            Assert.True(audit.Worst(LoopEventKind.Undock) < 600.0 && audit.Worst(LoopEventKind.Landing) < 1.0
                && audit.Worst(LoopEventKind.Dock) < 1.0 && audit.WorstJump < 1000.0, audit.Table());
        }
    }
}
