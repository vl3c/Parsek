using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights from the ground by a low, round orbit to a station that seldom passes over the launch site
    /// (docs/dev/route-and-loop-rules.md section 2): each launch goes round that orbit for as long as the
    /// station needs, a part of a lap included (owner ruling 2026-12-24). On made-up flights, played through
    /// the product as a loop and as a route and measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class LowOrbitLaunchTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public LowOrbitLaunchTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static Stop[] Shape(string shape)
        {
            Stop low = Stop.Orbit("Kerbin", 100e3, 1.3);
            switch (shape)
            {
                case "synchronous": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 2863.33e3) };
                case "relay": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 2700e3) };
                case "high": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 2000e3) };
                case "stretched": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 150e3, double.NaN, 0.21) };
                case "tilted": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 200e3, 30.0) };
                case "tilted-low-orbit": return new[] { Pad(), Stop.Orbit("Kerbin", 100e3, 1.3, 30.0), Stop.Station("A", "Kerbin", 200e3, 30.0) };
                case "synchronous-landing": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 2863.33e3), Stop.Orbit("Kerbin", 100e3, 2), Pad() };
                case "stretched-landing": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 150e3, double.NaN, 0.21), Stop.Orbit("Kerbin", 100e3, 2), Pad() };
                case "level": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 200e3) };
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
            LoopFlight flight = LoopFlight.FromStore(world, "by a low orbit, " + shape);
            flight = route ? flight.AsRoute() : flight.Loop();
            Assert.Null(flight.Refusal);
            return flight;
        }

        // The ship leaves its low orbit at another place than recorded, and the path after it is turned about the planet's
        // axis alone. The orbit from the space center is tilted 0.1 degrees, so at another place its plane is up to 2.4 km
        // off that path's at 700 km from the center (todo LOW-ORBIT-LEFT-WITH-A-SMALL-STEP).
        private const double ReleaseStepMeters = 2400.0;

        // catches: a station that seldom passes the launch site still served once a day or less; a launch, a dock or a
        // landing off its place for it.
        [Theory]
        [InlineData("synchronous", false, 2.5)]
        [InlineData("synchronous", true, 2.5)]
        [InlineData("relay", false, 2.5)]
        [InlineData("relay", true, 2.5)]
        [InlineData("high", false, 2.5)]
        [InlineData("high", true, 2.5)]
        [InlineData("stretched", false, 2.5)]
        [InlineData("stretched", true, 2.5)]
        [InlineData("tilted", false, 2.5)]
        [InlineData("tilted", true, 2.5)]
        [InlineData("stretched-landing", false, 6.0)]
        [InlineData("stretched-landing", true, 2.5)]
        [InlineData("synchronous-landing", false, 6.5)]
        [InlineData("synchronous-landing", true, 2.5)]
        public void ItWaitsInItsLowOrbit_AndMeetsTheStationInPlace(string shape, bool route, double meanHours)
        {
            LoopFlight f = Fly(shape, route);
            Assert.Contains(log, l => l.Contains("method=longer-low-orbit"));
            Assert.NotNull(f.Unit.RelaunchSchedule.LowOrbit);
            double[] gaps = Gaps(f);
            Assert.True(gaps.Average() <= meanHours * 3600.0, "a launch every " + (gaps.Average() / 3600.0) + " h");
            AuditResult audit = RuleAudit.Run(f, 4);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 1.0, audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Liftoff) < 1.0, audit.Table());
            Assert.True(!shape.EndsWith("landing") || route || audit.Worst(LoopEventKind.Landing) < 1.0, audit.Table());
            Assert.True(audit.WorstJump < ReleaseStepMeters, audit.Table());
            for (long k = 0; k < 4; k++)
                if (f.Unit.RelaunchSchedule.TryGetLadderLaunch(k, out LadderLaunch l))
                    Assert.InRange(l.LowOrbitSeconds, 0.0, LowOrbitLaunch.MaxLaps * f.Unit.RelaunchSchedule.LowOrbit.LapSeconds);
        }

        // catches: a longer orbit where a launch without it is as soon.
        [Theory]
        [InlineData("level", false)]
        [InlineData("level", true)]
        [InlineData("tilted-low-orbit", false)]
        [InlineData("tilted-low-orbit", true)]
        public void AStationMetAsSoonWithoutIt_KeepsItsLaunches(string shape, bool route)
        {
            LoopFlight f = Fly(shape, route);
            Assert.True(log.Any(l => l.Contains("longer-low-orbit: " + LaunchRefusals.NoSooner)),
                string.Join("\n", log.Where(l => l.Contains("Launch plan:") || l.Contains("MissionLoopUnit"))));
            Assert.Null(f.Unit.RelaunchSchedule.LowOrbit);
            Assert.True(Gaps(f).Average() < 6.1 * 3600.0);
        }

        private static double[] Gaps(LoopFlight f)
        {
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 12);
            Assert.True(at.Count > 4);
            return at.Zip(at.Skip(1), (a, b) => b.UT - a.UT).ToArray();
        }

        // catches: the map and the flight scene apart while the ship waits, or a ship that stands still there.
        [Theory]
        [InlineData("high")]
        [InlineData("stretched")]
        public void WhileItWaits_TheMapAndTheFlightSceneShowTheSameCirclingShip(string shape)
        {
            LoopFlight f = Fly(shape, false);
            MissionRelaunchSchedule s = f.Unit.RelaunchSchedule;
            Assert.True(s.TryGetLadderLaunch(1, out LadderLaunch l));
            Assert.True(l.LowOrbitSeconds > 100.0);
            var probe = new ReplayProbe(f);
            double hold = l.LaunchUT + s.LowOrbit.HoldUT - f.Unit.SpanStartUT;
            var seen = new List<Vector3d>();
            for (double t = 5.0; t < l.LowOrbitSeconds; t += l.LowOrbitSeconds / 7.0)
            {
                List<ProbeGhost> flight = probe.Flight(hold + t).Where(g => g.Placed && g.Beside == 0 && !f.Committed[g.Member].IsDebris).ToList();
                ProbeGhost ship = Assert.Single(flight);
                Assert.True(probe.Map(ship.Member, hold + t, out ProbeGhost onMap));
                Assert.True((onMap.Pos - ship.Pos).magnitude < 1.0, "map " + (onMap.Pos - ship.Pos).magnitude + " m off");
                seen.Add(ship.Pos);
                Assert.InRange(ship.ReplayUT - s.LowOrbit.HoldUT, -1.0, 1.0);
            }
            Assert.True(seen.Zip(seen.Skip(1), (a, b) => (a - b).magnitude).All(d => d > 1000.0));
        }

        // catches: a save made while the ship waits that forgets how long, or announces another next launch.
        [Theory]
        [InlineData("high")]
        [InlineData("stretched")]
        [InlineData("tilted")]
        public void ASaveWhileItWaits_KeepsTheWaitAndTheNextLaunch(string shape)
        {
            LoopFlight f = Fly(shape, true);
            MissionRelaunchSchedule before = f.Unit.RelaunchSchedule;
            Assert.True(before.TryGetLadderLaunch(1, out LadderLaunch first));
            Assert.True(before.TryGetLadderLaunch(2, out LadderLaunch second));
            Assert.True(first.LowOrbitSeconds > 0.0);
            double now = first.LaunchUT + before.LowOrbit.HoldUT - f.Unit.SpanStartUT + 0.5 * first.LowOrbitSeconds;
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
                Assert.Equal(l.LowOrbitSeconds, again.LowOrbitSeconds, 3);
            }
        }

        // ---- the launches themselves ----

        // One start in so many: the mean wait of a start at any moment is half of the gap weighted by itself.
        [Theory]
        [InlineData(100.0, 100.0, 0.0, 50.0)]       // in place on every turn
        [InlineData(100.0, 200.0, 0.0, 100.0)]      // on every second one
        [InlineData(100.0, 200.0, 50.0, double.PositiveInfinity)]   // never
        public void TheWaitWithoutIt_IsReadOffTheTurnsThatFit(double day, double lap, double ahead, double wait)
            => Assert.Equal(wait, StationOverhead.UnturnedMeanDelaySeconds(day, lap, 5.0, ahead), 6);

        [Fact]
        public void TheTurn_IsTheLaunchesOwnUntilItLeaves_ThenOneAngle()
        {
            MissionRelaunchSchedule s = Fly("high", false).Unit.RelaunchSchedule;
            LowOrbitLaunch low = s.LowOrbit;
            Assert.True(low.Anywhere);
            const double launch = 9000.0, wait = 1200.0;
            Assert.Equal(launch, low.TurnSecondsAt(launch, launch, wait, 0.0, false));
            Assert.Equal(launch, low.TurnSecondsAt(launch + wait - 1.0, launch, wait, 0.0, false));
            double after = low.TurnSecondsAt(launch + wait, launch, wait, 0.0, false);
            Assert.NotEqual(launch, after);
            // A second wait before a landing gives the ground its own turn back; not for a ship that stays up.
            Assert.Equal(launch + wait + 500.0, low.TurnSecondsAt(launch + wait + 500.0, launch, wait, 500.0, false));
            Assert.Equal(after, low.TurnSecondsAt(launch + wait + 500.0, launch, wait, 500.0, true));
            // No wait: the whole flight keeps the launch's turn.
            Assert.Equal(launch, low.TurnSecondsAt(launch + 5000.0, launch, 0.0, 0.0, false));
            Assert.True(double.IsNaN(low.WaitSecondsAt(double.NaN)));
            Assert.Equal(1.0, low.OffTheGroundSeconds(world.Bodies.RotationPeriod("Kerbin") + 1.0), 3);
        }

        [Fact]
        public void TheWait_IsSavedWithItsLaunch()
        {
            LowOrbitLaunch low = Fly("high", false).Unit.RelaunchSchedule.LowOrbit;
            Assert.Null(low.ToSaved(0.0));
            Assert.Equal(812.5, LowOrbitLaunch.ReadSaved(low.ToSaved(812.5)));
            Assert.Equal(0.0, LowOrbitLaunch.ReadSaved(null));
            Assert.Equal(0.0, LowOrbitLaunch.ReadSaved(new[] { new LadderWait { Kind = WaitKind.CoastLaps, StepSeconds = 5.0, Steps = 1 } }));
            Assert.Equal(0.0, LowOrbitLaunch.ReadSaved(new[] { new LadderWait { Kind = WaitKind.LowOrbit, StepSeconds = double.NaN, Steps = 1 } }));
        }

        [Theory]
        [InlineData(700e3, 0.0, true)]
        [InlineData(700e3, 0.009, true)]
        [InlineData(700e3, 0.02, false)]     // not round
        [InlineData(660e3, 0.0, false)]      // in the air
        public void OnlyARoundOrbitClearOfTheAir_IsStayedInLonger(double sma, double eccentricity, bool fits)
        {
            BodyOrbitLimits limits = MissionLoopUnitBuilder.OrbitLimitsOf(world.Bodies, "Kerbin").Value;
            var orbit = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = eccentricity, startUT = 0.0, endUT = 3000.0 };
            Assert.Equal(fits, LowOrbitLaunch.IsRoundEnough(orbit, limits));
            Assert.Equal(fits, MissionLoopUnitBuilder.TryFindLowOrbit(new List<OrbitSegment> { orbit }, 5000.0, limits, out _));
            Assert.False(MissionLoopUnitBuilder.TryFindLowOrbit(new List<OrbitSegment> { orbit }, 2000.0, limits, out _));
            orbit.isPredicted = true;
            Assert.False(LowOrbitLaunch.IsRoundEnough(orbit, limits));
        }

        // A warp or a scene change cuts one orbit into pieces: the ship waits at the end of the last.
        [Fact]
        public void TheWait_IsAtTheEndOfTheLastPieceOfTheOrbit()
        {
            BodyOrbitLimits limits = MissionLoopUnitBuilder.OrbitLimitsOf(world.Bodies, "Kerbin").Value;
            OrbitSegment Piece(double sma, double from, double to) => new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = sma, startUT = from, endUT = to };
            var line = new List<OrbitSegment> { Piece(700e3, 0, 100), Piece(701e3, 110, 200), Piece(900e3, 210, 300), Piece(700e3, 310, 400) };
            Assert.True(MissionLoopUnitBuilder.TryFindLowOrbit(line, 1000.0, limits, out OrbitSegment low));
            Assert.Equal(200.0, low.endUT);
        }
    }
}
