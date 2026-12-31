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

        // An orbit four laps a day of Kerbin.
        private static readonly double QuarterDayMeters = Math.Pow(3.5316e12 * Math.Pow(21549.425 / 4.0 / (2.0 * Math.PI), 2.0), 1.0 / 3.0) - 600e3;

        private static Stop[] Shape(string shape)
        {
            Stop a = Stop.Station("A", "Mun", 20e3), low = Stop.Orbit("Mun", 60e3, 2.3), down = Stop.Ground("Mun", 0.0, 20.0, 3600.0),
                b = Stop.Station("B", "Mun", 200e3), ground = Stop.AtBase("Base", "Mun", 0.0, 20.0), kerbinLow = Stop.Orbit("Kerbin", 100e3, 2.3), kerbinDown = Stop.Ground("Kerbin", 0.0, 60.0, 3600.0);
            switch (shape)
            {
                case "level": return new[] { a, low, down, low, b };
                case "stretched-a-hair": return new[] { Stop.Station("A", "Mun", 20e3, double.NaN, 0.002), low, down, low, Stop.Station("B", "Mun", 200e3, double.NaN, 0.004) };
                case "landing": return new[] { a, low, down, low, b, low, down };
                case "tilted-start": return new[] { Stop.Station("A", "Mun", 20e3, 10.0), low, down, low, b };
                case "tilted": return new[] { a, low, down, low, Stop.Station("B", "Mun", 200e3, 20.0) };
                case "stretched": return new[] { a, low, down, low, Stop.Station("B", "Mun", 200e3, double.NaN, 0.2) };
                case "tilted-way-up": return new[] { a, low, down, Stop.Orbit("Mun", 60e3, 2.3, 5.0), Stop.Station("B", "Mun", 200e3, 5.0) };
                case "equally-high": return new[] { Stop.Station("A", "Mun", 100e3), low, down, low, Stop.Station("B", "Mun", 100e3) };
                case "nearly-equally-high": return new[] { Stop.Station("A", "Mun", 100e3), low, down, low, Stop.Station("B", "Mun", 101e3) };
                case "synchronous-start":
                    return new[] { Stop.Station("A", "Kerbin", 2863.334e3), kerbinLow, kerbinDown, kerbinLow, Stop.Station("B", "Kerbin", 300e3) };
                case "nearly-synchronous-start": return new[] { Stop.Station("A", "Kerbin", 2863.434e3), kerbinLow, kerbinDown, kerbinLow, Stop.Station("B", "Kerbin", 300e3) };
                case "quarter-day": return new[] { Stop.Station("A", "Kerbin", 150e3), kerbinLow, kerbinDown, kerbinLow, Stop.Station("B", "Kerbin", QuarterDayMeters + 60.0, 30.0) };
                case "both-tilted":
                    Stop slant = Stop.Orbit("Kerbin", 100e3, 2.3, 10.0);
                    return new[] { Stop.Station("A", "Kerbin", 150e3, 10.0), slant, Stop.Ground("Kerbin", 0.0, 60.0, 3600.0), slant, Stop.Station("B", "Kerbin", 300e3, 10.0) };
                case "back": return new[] { a, low, ground, low, Stop.Again("A") };
                case "back-tilted": return new[] { Stop.Station("A", "Mun", 20e3, 10.0), Stop.Orbit("Mun", 60e3, 2.3, 10.0), Stop.AtBase("Base", "Mun", 5.0, 20.0), Stop.Orbit("Mun", 60e3, 2.3, 10.0), Stop.Again("A") };
                case "back-stretched": return new[] { Stop.Station("A", "Mun", 20e3, double.NaN, 0.2), ground, Stop.Again("A") };
                case "back-stretched-a-hair": return new[] { Stop.Station("A", "Mun", 20e3, double.NaN, 0.004), ground, Stop.Again("A") };
                case "back-twice": return new[] { a, low, ground, low, Stop.Again("A"), low, Stop.AgainAtBase("Base"), low, Stop.Again("A") };
                case "back-and-down": return new[] { a, low, ground, low, Stop.Again("A"), low, down };
                case "back-and-on": return new[] { a, low, ground, low, Stop.Again("A"), low, b };
                case "three": return new[] { a, low, b, low, down, low, Stop.Station("C", "Mun", 300e3) };
                default: throw new ArgumentException(shape);
            }
        }

        private LoopFlight Fly(string shape, bool route, Action<ForgedFlight> change = null)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape));
            change?.Invoke(f);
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
        // way, one that waits two laps of Station A or longer in orbit, and launches with laps of Station A between them.
        // A stretched orbit passes the recorded place a little higher or lower: the ship stands beside it by that much
        // at the undock (todo STATION-GROUND-STATION). A loop's landing after B waits as any landing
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
                Assert.InRange(l.Circling?.Seconds ?? 0.0, 0.0, 2.0 * low.PeriodSeconds);
                if (i > 0)
                    Assert.InRange(at[i].UT - at[i - 1].UT, 0.0, f.Unit.SpanEndUT - f.Unit.SpanStartUT + landingWait + 6.0 * low.PeriodSeconds);
            }
        }

        // catches: a loop or route back to the station it left that runs back to back (its dock was up to 492 km off) or
        // waits for whole turns of the ground (a route left every 431 Kerbin days): one pass of the station over the
        // recorded ground repeats the whole flight, so every launch leaves, lands and docks in place, without a wait.
        [Theory]
        [InlineData("back", false, true)]
        [InlineData("back", true, true)]
        [InlineData("back-tilted", false, false)]
        [InlineData("back-stretched", false, false)]
        [InlineData("back-stretched", true, false)]
        [InlineData("back-stretched-a-hair", false, false)]
        [InlineData("back-twice", false, true)]
        [InlineData("back-twice", true, true)]
        [InlineData("back-and-down", false, true)]
        public void BackToTheStationItLeft_EveryLaunchRepeatsTheFlight(string shape, bool route, bool onEveryPass)
        {
            LoopFlight f = Fly(shape, route);
            Assert.Contains(log, l => l.Contains("method=ground-between-stations"));
            var grid = Assert.IsType<SameStationLaunch>(f.Unit.RelaunchSchedule.LadderGrid);
            AssertAllInPlace(RuleAudit.Run(f, 5));
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 7);
            double span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            for (int i = 1; i < at.Count; i++)
                Assert.InRange(at[i].UT - at[i - 1].UT, span - 1.0, span + (onEveryPass ? grid.PeriodSeconds + 1.0 : 50.0 * 21549.425));
        }

        // catches: a flight that calls at the station it left once more before it goes on to another one, timed by
        // neither (both docks were up to 780 km off).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BackToTheStationItLeftAndOnToAnother_MeetsAllThree(bool route)
        {
            LoopFlight f = Fly("back-and-on", route);
            Assert.Contains(log, l => l.Contains("method=ground-between-stations"));
            Assert.NotNull(LowOrbitOf(f));
            AssertAllInPlace(RuleAudit.Run(f, 6));
        }

        private static void AssertAllInPlace(AuditResult audit)
        {
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Landing, LoopEventKind.Liftoff, LoopEventKind.Dock })
                Assert.True(audit.Worst(kind) < 1.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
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

        // catches: a loop or route that never leaves, or stops for months: two stations equally high, whose wait is as
        // long on every pass and longer than a lap.
        [Theory]
        [InlineData("equally-high", false, 60000.0)]
        [InlineData("equally-high", true, 60000.0)]
        [InlineData("nearly-equally-high", false, 60000.0)]
        [InlineData("nearly-equally-high", true, 60000.0)]
        public void StationsThatHardlyMoveAgainstEachOther_AreServedAllTheTime(string shape, bool route, double longest)
        {
            LoopFlight f = Fly(shape, route);
            Assert.Contains(log, l => l.Contains("method=ground-between-stations"));
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 30);
            Assert.Equal(30, at.Count);
            Assert.All(at.Zip(at.Skip(1), (a, b) => b.UT - a.UT), gap => Assert.InRange(gap, 0.0, longest));
            AuditResult audit = RuleAudit.Run(f, 6);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Landing, LoopEventKind.Liftoff, LoopEventKind.Dock })
                Assert.True(audit.Worst(kind) < 1.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
        }

        // catches: a start station that keeps its place over the ground, or nearly, left from ever farther beside it: it
        // comes back to the recorded place once in decades, so the flight keeps the timing it had.
        [Theory]
        [InlineData("synchronous-start")]
        [InlineData("nearly-synchronous-start")]
        public void AStartStationThatStandsStill_IsNotTimed(string shape)
        {
            LoopFlight f = Fly(shape, true);
            Assert.DoesNotContain(log, l => l.Contains("method=ground-between-stations"));
            Assert.False(f.Unit.RelaunchSchedule?.LadderGrid is LowOrbitMeeting);
        }

        // catches: a loop whose list of launches ends for years because one search found none.
        [Fact]
        public void ALoopBetweenTiltedStations_TakesEveryLaunchThereIs()
        {
            LoopFlight f = Fly("both-tilted", false);
            var grid = Assert.IsType<GroundWaitLaunch>(f.Unit.RelaunchSchedule.LadderGrid);
            double year = 426.0 * 21600.0;
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 60);
            var all = new List<double>();
            for (long step = grid.StepOf(at[0].UT - f.Unit.SpanStartUT, 0.0); all.Count == 0 || all[all.Count - 1] < at[59].UT; step++)
                if (grid.TryReadLaunch(step, out LowOrbitMeeting.Launch l))
                    all.Add(f.Unit.SpanStartUT + l.LeavesAfterSeconds);
            double widest = all.Zip(all.Skip(1), (a, b) => b - a).Max();
            Assert.All(at.Zip(at.Skip(1), (a, b) => b.UT - a.UT), gap => Assert.InRange(gap, 0.0, widest + 0.2 * year));
        }

        // catches: a station whose passes over the ground nearly repeat and drift out of reach, asked for thousands of
        // passes again for every pass of the first one: the game stood still for two minutes.
        [Fact]
        public void APassThatStaysAwayForYears_IsNotAskedForAgainAndAgain()
        {
            LoopFlight f = Fly("quarter-day", true);
            Assert.Contains(log, l => l.Contains("method=ground-between-stations"));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            LaunchTable.First(f.Unit, 3);
            Assert.True(watch.Elapsed.TotalSeconds < 5.0, watch.Elapsed.TotalSeconds + " s");
        }

        // catches: two tilted stations whose passes fit within one lap of the first one years apart.
        [Fact]
        public void TwoTiltedStations_WaitOnTheGroundForAsLongAsItTakes()
        {
            LoopFlight f = Fly("both-tilted", true);
            Assert.IsType<GroundWaitLaunch>(f.Unit.RelaunchSchedule.LadderGrid);
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 8);
            // One launch in about 13 days; it was years.
            Assert.True(at.Count == 8 && at[7].UT - at[0].UT < 100.0 * 21600.0, "8 launches in " + (at.Last().UT - at[0].UT) + " s");
            AuditResult audit = RuleAudit.Run(f, 3);
            Assert.True(audit.Worst(LoopEventKind.Landing) < 1.0 && audit.Worst(LoopEventKind.Dock) < 5.0 && audit.WorstJump < 1000.0, audit.Table());
        }

        // catches: a stage dropped in orbit that jumps with the ground as the ship's wait on it ends, and a stage that
        // stands beside the landing place taken for the end of the way to the station.
        [Theory]
        [InlineData("tilted", "stage in orbit")]
        [InlineData("level", "stage in orbit")]
        [InlineData("tilted", "probe on the ground")]
        [InlineData("level", "probe on the ground")]
        public void WhatIsLeftBehind_StaysWhereItIs(string shape, string left)
        {
            var mates = new List<Recording>();
            LoopFlight f = Fly(shape, false, x => LeaveBehind(x, left, mates));
            Assert.Contains(log, l => l.Contains("method=ground-between-stations"));
            AuditResult audit = RuleAudit.Run(f, 4);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Landing, LoopEventKind.Liftoff, LoopEventKind.Dock })
                Assert.True(audit.Worst(kind) < 1.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
        }

        // catches: a mother ship left in the low orbit that jumps hundreds of km when the wait on the ground ends. Round
        // it a level flight waits in orbit, where nothing jumps; a tilted one keeps the timing it had.
        [Theory]
        [InlineData("level", true)]
        [InlineData("tilted", false)]
        public void AShipLeftInOrbit_IsNeverTurnedByAWaitOnTheGround(string shape, bool taken)
        {
            LoopFlight f = Fly(shape, false, x => LeaveBehind(x, "ship in orbit", new List<Recording>()));
            Assert.Equal(taken, log.Any(l => l.Contains("method=ground-between-stations")));
            Assert.Equal(!taken, log.Any(l => l.Contains("is in orbit while the ship waits on the ground")));
            if (taken)
                Assert.True(RuleAudit.Run(f, 4).WorstJump < 5.0);
            else
                Assert.False(f.Unit.RelaunchSchedule?.LadderGrid is LowOrbitMeeting);
        }

        // With a decoupler: an undock may leave a station no dock was recorded for, and such a flight is not read.
        private static List<Recording> Decouple(ForgedFlight f, double ut)
        {
            List<Recording> mates = LandingCompanionTests.LetGo(f, ut);
            f.Tree.BranchPoints.Last().Type = BranchPointType.JointBreak;
            return mates;
        }

        // Something that parts from the ship on its first low orbit and stays there, or on the ground and stands there.
        private static void LeaveBehind(ForgedFlight f, string left, List<Recording> mates)
        {
            FlightForge.Piece ground = f.Pieces.Last(p => p.Kind == FlightForge.PieceKind.Ground);
            FlightForge.Piece low = f.Pieces.Last(p => p.Kind == FlightForge.PieceKind.Coast && p.EndUT <= ground.StartUT && p.EndUT - p.StartUT > 6000.0);
            if (left == "probe on the ground")
            {
                mates.AddRange(Decouple(f, ground.StartUT + 60.0));
                foreach (Recording gone in mates.Skip(1))
                    LandingCompanionTests.Drop(f, gone);
                Recording stands = mates[0];
                LandingCompanionTests.Until(stands, ground.EndUT - 60.0);
                stands.ExplicitEndUT = f.EndUT;
                TrackSection s = stands.TrackSections.Last();
                s.endUT = f.EndUT;
                stands.TrackSections[stands.TrackSections.Count - 1] = s;
                stands.TerminalStateValue = TerminalState.Landed;
                return;
            }
            mates.AddRange(Decouple(f, low.StartUT + 0.3 * (low.EndUT - low.StartUT)));
            LandingCompanionTests.StayInOrbit(f, mates, low.EndUT - 60.0);
            foreach (Recording m in mates)
                m.IsDebris = left == "stage in orbit";
        }

        // catches: a third station left out: the timing here knows two, so such a flight goes to the one for any number of them.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AThirdStation_IsMetByTheTimingForSeveral(bool route)
        {
            LoopFlight f = Fly("three", route);
            Assert.Contains(log, l => l.Contains("Launch plan:") && l.Contains("method=ground-on-the-way"));
            AuditResult audit = RuleAudit.Run(f, 4);
            Assert.True(audit.Of(LoopEventKind.Dock).Select(d => d.Event.UT).Distinct().Count() >= 2 && audit.Of(LoopEventKind.Landing).Any());
            Assert.All(audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Landing)), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            // Out of its 60 km orbit no coast takes up the way down (todo LOOP-WAY-DOWN-STEPS-BEHIND-SEVERAL-STATIONS).
            Assert.True(audit.WorstJump <= 5000.0, audit.Table());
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
