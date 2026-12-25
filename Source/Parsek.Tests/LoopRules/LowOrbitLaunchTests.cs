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
                // Its coast cannot be aimed on every launch.
                case "nearly-round": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 800e3, double.NaN, 0.03) };
                case "nearly-round-low": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 300e3, double.NaN, 0.03) };
                case "nearly-level": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 1500e3, 2.0) };
                case "slightly-tilted-landing": return new[] { Pad(), low, Stop.Station("A", "Kerbin", 800e3, 6.0), Stop.Orbit("Kerbin", 100e3, 2), Pad() };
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

        private static LowOrbitLaunch LowOrbitOf(LoopFlight f) => f.Unit.RelaunchSchedule.LadderGrid as LowOrbitLaunch;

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
            LowOrbitLaunch low = LowOrbitOf(f);
            Assert.NotNull(low);
            double[] gaps = Gaps(f);
            Assert.True(gaps.Average() <= meanHours * 3600.0, "a launch every " + (gaps.Average() / 3600.0) + " h");
            AuditResult audit = RuleAudit.Run(f, 4);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 1.0, audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Liftoff) < 1.0, audit.Table());
            Assert.True(!shape.EndsWith("landing") || route || audit.Worst(LoopEventKind.Landing) < 1.0, audit.Table());
            // The wait before a landing ends beside the way down (todo LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP).
            Assert.True(audit.WorstJump < (shape.EndsWith("landing") && !route ? 2400.0 : 5.0), audit.Table());
            for (long k = 0; k < 4; k++)
                if (f.Unit.RelaunchSchedule.TryGetLadderLaunch(k, out LadderLaunch l))
                {
                    // A lap over the turning ground at the most, and never without the station in place.
                    double lap = 2.0 * Math.PI / Math.Abs(low.LowOrbit.Rate);
                    Assert.InRange(l.Circling?.Seconds ?? 0.0, 0.0, lap / (1.0 - lap / world.Bodies.RotationPeriod("Kerbin")) + 1.0);
                }
        }

        // catches: a frame or two of the ship hundreds of km off as it leaves the low orbit, on the launches whose
        // coast is flown as recorded.
        [Theory]
        [InlineData("nearly-round", false)]
        [InlineData("nearly-round", true)]
        [InlineData("nearly-round-low", true)]
        [InlineData("nearly-level", false)]
        [InlineData("nearly-level", true)]
        public void ItLeavesItsLowOrbit_WithoutAFlashElsewhere(string shape, bool route)
        {
            LoopFlight f = Fly(shape, route);
            LowOrbitLaunch low = LowOrbitOf(f);
            Assert.NotNull(low);
            var probe = new ReplayProbe(f);
            double leaves = low.LowOrbit.LeaveUT - f.Unit.SpanStartUT;
            int waited = 0;
            foreach (LaunchTable.Launch at in LaunchTable.First(f.Unit, 30))
            {
                Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(at.Cycle, out LadderLaunch l));
                if (l.Circling == null)
                    continue;
                waited++;
                double from = l.LaunchUT + leaves + l.Circling.Seconds;
                Vector3d? last = null;
                for (double t = -2.013; t < 2.0; t += 0.05)
                {
                    ProbeGhost ship = probe.Flight(from + t).FirstOrDefault(g => g.Placed && g.Cycle == at.Cycle && !f.Committed[g.Member].IsDebris);
                    Assert.True(ship.Placed);
                    Assert.True(last == null || (ship.Pos - last.Value).magnitude < 1000.0,
                        "launch " + at.Cycle + " steps " + (ship.Pos - last.GetValueOrDefault()).magnitude + " m at " + t);
                    last = ship.Pos;
                }
            }
            Assert.True(waited > 5);
        }

        // catches: one lucky start on the first day that decides for the low orbit, where a landing's place seldom
        // comes back with it.
        [Fact]
        public void ALandingThatSeldomFits_DoesNotTakeTheLowOrbit()
        {
            LoopFlight f = Fly("slightly-tilted-landing", false);
            Assert.Null(LowOrbitOf(f));
            Assert.Contains(log, l => l.Contains("longer-low-orbit: " + LaunchRefusals.NoSooner));
        }

        // catches: a stop on the ground between the low orbit and the station drawn off its ground, for a ship that keeps
        // its identity through the dock: its landing after the station made the whole ship pass for a landing one.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStopOnTheGroundBeforeTheStation_StaysOnItsGround(bool keepsItsIdentity)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, new[]
            {
                Pad(), Stop.Orbit("Kerbin", 100e3, 1.3), Stop.Ground("Kerbin", 0.0, 60.0), Stop.Orbit("Kerbin", 100e3, 1.3),
                Stop.Station("A", "Kerbin", 150e3, double.NaN, 0.21), Stop.Orbit("Kerbin", 100e3, 2), Pad(),
            });
            Recording first = f.Committed.OrderBy(r => r.StartUT).First(r => !r.IsDebris);
            if (keepsItsIdentity)
                foreach (Recording r in f.Committed.Where(r => !r.IsDebris && r.VesselName == first.VesselName))
                {
                    r.VesselPersistentId = first.VesselPersistentId;
                    r.RecordedVesselGuid = first.RecordedVesselGuid;
                }
            f.PutInStore();
            f.AddStationsTo(world);
            AuditResult audit = RuleAudit.Run(LoopFlight.FromStore(world, "a stop on the way").Loop(), 3);
            Assert.True(audit.Worst(LoopEventKind.Landing) < 1.0, audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Liftoff) < 1.0, audit.Table());
        }

        // catches: a longer orbit where a launch without it is as soon.
        [Theory]
        [InlineData("level", false)]
        [InlineData("level", true)]
        public void AStationMetAsSoonWithoutIt_KeepsItsLaunches(string shape, bool route)
            => KeepsItsLaunches(shape, route, LaunchRefusals.NoSooner);

        // catches: a tilted orbit turned about the planet's axis, which is another orbit.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATiltedLowOrbit_IsNotStayedInLonger(bool route)
            => KeepsItsLaunches("tilted-low-orbit", route, LaunchRefusals.NoLowOrbit);

        private void KeepsItsLaunches(string shape, bool route, string refusal)
        {
            LoopFlight f = Fly(shape, route);
            Assert.True(log.Any(l => l.Contains("longer-low-orbit: " + refusal)),
                string.Join("\n", log.Where(l => l.Contains("Launch plan:") || l.Contains("MissionLoopUnit"))));
            Assert.Null(LowOrbitOf(f));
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
            Assert.True(l.Circling.Seconds > 100.0);
            double holdUT = LowOrbitOf(f).LowOrbit.LeaveUT;
            var probe = new ReplayProbe(f);
            double hold = l.LaunchUT + holdUT - f.Unit.SpanStartUT;
            var seen = new List<Vector3d>();
            for (double t = 5.0; t < l.Circling.Seconds; t += l.Circling.Seconds / 7.0)
            {
                List<ProbeGhost> flight = probe.Flight(hold + t).Where(g => g.Placed && g.Beside == 0 && !f.Committed[g.Member].IsDebris).ToList();
                ProbeGhost ship = Assert.Single(flight);
                Assert.True(probe.Map(ship.Member, hold + t, out ProbeGhost onMap));
                Assert.True((onMap.Pos - ship.Pos).magnitude < 1.0, "map " + (onMap.Pos - ship.Pos).magnitude + " m off");
                seen.Add(ship.Pos);
                Assert.InRange(ship.ReplayUT - holdUT, -1.0, 1.0);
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
            Assert.True(first.Circling.Seconds > 0.0);
            double now = first.LaunchUT + LowOrbitOf(f).LowOrbit.LeaveUT - f.Unit.SpanStartUT + 0.5 * first.Circling.Seconds;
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
                Assert.Equal(l.Circling.Seconds, again.Circling.Seconds, 3);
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

        // catches: a part of the path turned with the ground that is not, or the other way round.
        [Fact]
        public void ThePath_TurnsWithTheGroundUpToTheWaitAndFromTheLandingOn_AndKeepsOneAngleBetween()
        {
            LoopFlight f = Fly("stretched-landing", false);
            MissionRelaunchSchedule s = f.Unit.RelaunchSchedule;
            LowOrbitLaunch low = LowOrbitOf(f);
            Assert.False(low.Anywhere);
            Assert.True(s.TryGetLadderLaunch(1, out LadderLaunch l));
            Assert.True(l.Circling != null && l.LandingSeconds > 0.0);
            LoopPathTurn turn = f.Unit.Launches.PathTurn;
            double leave = low.LowOrbit.LeaveUT, hold = low.Landing.Wait.HoldUT, x = l.LaunchUT - f.Unit.SpanStartUT;
            Assert.Same(LoopPathTurn.WithGround, turn.At(leave));
            Assert.Same(LoopPathTurn.WithGround, turn.At(hold + LandingWait.HoldBeforeEndSeconds));
            Assert.Same(turn, turn.At(leave + 1.0));
            Assert.Same(turn, turn.At(hold));
            // A ship that stays up keeps the angle.
            Assert.Same(turn.WithoutAfter, turn.WithoutAfter.At(hold + 5000.0));
            double angle = low.TurnedSeconds(x, l.Circling.Seconds);
            foreach (double late in new[] { l.Circling.Seconds, l.Circling.Seconds + 0.5 * l.LandingSeconds, l.Circling.Seconds + l.LandingSeconds })
                Assert.Equal(angle, (x + late) * turn.ShareAt("Kerbin", x + late), 3);
            // The station of a stretched orbit is met at its recorded place: the path is not turned at all.
            Assert.Equal(0.0, Math.IEEERemainder(angle, world.Bodies.RotationPeriod("Kerbin")), 3);
            Assert.True(f.Unit.Launches.TryGetEventUT(1, hold + 1.0, out double down));
            Assert.Equal(l.LaunchUT + hold + 1.0 - f.Unit.SpanStartUT + l.Circling.Seconds + l.LandingSeconds, down, 3);
            Assert.Contains("until ", turn.ToString());
        }

        // catches: a line of the launch drawn as late as the ship is now, and not as late as it is there.
        [Fact]
        public void ALineOfTheLaunch_TakesTheWaitsBeforeItAlone()
        {
            var turn = new LoopPathTurn(new Dictionary<string, double> { { "Kerbin", 0.5 } })
                .Between(100.0, LoopPathTurn.WithGround, 200.0, LoopPathTurn.WithGround);
            var bodies = new LoopTurnBackBodies(null, null, null) { PathTurn = turn };
            var launch = new LoopPathLaunch(1000.0, 150.0,
                new[] { new PathChange { AtUT = 100.0, Seconds = 40.0 }, new PathChange { AtUT = 199.0, Seconds = 7.0 } }, _ => "Kerbin");
            LoopTurnBack At(double drawn, double late, double flown, double landing) => new LoopTurnBack(1000.0 + late, bodies, drawn)
            {
                PathWait = new LoopPathTurn.Wait { Launch = launch, FlownSeconds = flown + landing },
            };
            foreach (LoopTurnBack head in new[] { At(50.0, 0.0, 0.0, 0.0), At(150.0, 40.0, 40.0, 0.0), At(199.0, 43.0, 40.0, 3.0), At(250.0, 47.0, 40.0, 7.0) })
            {
                Assert.Equal(1000.0, head.For(90.0).ReplayOffsetSeconds, 9);
                Assert.Equal(1040.0, head.For(150.0).ReplayOffsetSeconds, 9);
                Assert.Equal(1047.0, head.For(210.0).ReplayOffsetSeconds, 9);
            }
        }

        // catches: a route or a loop whose coast to the station is not aimed on such a launch.
        [Theory]
        [InlineData("high")]
        [InlineData("tilted")]
        public void TheCoastToTheStation_IsAimedOnItsTurnedPath(string shape)
        {
            LoopFlight f = Fly(shape, false);
            Assert.NotNull(f.Unit.StationApproach.Coast);
            Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(1, out LadderLaunch l));
            Assert.True(f.Unit.Launches.TryGetStationTurn(1, out double offset, out double turned, out _));
            Assert.Equal(LowOrbitOf(f).TurnedSeconds(offset, l.Circling?.Seconds ?? 0.0), turned, 6);
        }

        // ---- the low orbit ----

        private LowOrbitWait Find(IEnumerable<OrbitSegment> line, double beforeUT, bool first = true)
        {
            var rec = new Recording { RecordingId = "ship", VesselPersistentId = 7, OrbitSegments = line.ToList() };
            var pieces = new List<MoonTrip.Piece> { new MoonTrip.Piece { Recording = rec, FromUT = 0.0, ToUT = 1e6 } };
            return LowOrbitWait.TryFind(pieces, 7, ((IStationGeometrySource)world.Bodies).BodyRotationOf("Kerbin").Value, beforeUT, out _, first: first);
        }

        private static OrbitSegment Piece(double sma, double from, double to, double eccentricity = 0.0, double inclination = 0.0)
            => new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = eccentricity, inclination = inclination, startUT = from, endUT = to };

        [Theory]
        [InlineData(0.0, 0.0, true)]
        [InlineData(0.019, 1.9, true)]
        [InlineData(0.021, 0.0, false)]     // not round
        [InlineData(0.0, 2.1, false)]       // not level
        [InlineData(0.0, 178.5, true)]      // level the other way round
        public void OnlyARoundLevelOrbit_IsStayedInLonger(double eccentricity, double inclination, bool fits)
        {
            OrbitSegment orbit = Piece(700e3, 0.0, 3000.0, eccentricity, inclination);
            Assert.Equal(fits, Find(new[] { orbit }, 5000.0) != null);
            Assert.Null(Find(new[] { orbit }, 2000.0));
            orbit.isPredicted = true;
            Assert.Null(Find(new[] { orbit }, 5000.0));
        }

        // A warp or a scene change cuts one orbit into pieces: the ship waits at the end of the last. Near a high station
        // it may go round once more, where a lap takes hours.
        [Fact]
        public void TheWait_IsAtTheEndOfTheFirstOrbit()
        {
            var line = new[] { Piece(700e3, 0, 100), Piece(701e3, 110, 200), Piece(900e3, 210, 300, 0.2), Piece(2600e3, 310, 400) };
            Assert.Equal(200.0, Find(line, 1000.0).LeaveUT);
            Assert.Equal(400.0, Find(line, 1000.0, first: false).LeaveUT);
        }

        // catches: a kept launch turned by another angle than the one its wait was worked out for.
        [Theory]
        [InlineData(0.0)]
        [InlineData(1.9)]
        [InlineData(178.5)]
        public void TheTurnOfAWait_IsReadBackFromItsLength(double inclination)
        {
            LowOrbitWait low = Find(new[] { Piece(700e3, 0, 1234.5, 0.0, inclination) }, 1e5);
            double ground = 2.0 * Math.PI / world.Bodies.RotationPeriod("Kerbin");
            for (double turn = -3.0; turn < 3.0; turn += 0.37)
            {
                double seconds = low.SecondsFor(turn, ground);
                Assert.Equal(0.0, Math.IEEERemainder(low.TurnAfter(seconds) - (turn + ground * seconds), 2.0 * Math.PI), 9);
            }
        }
    }
}
