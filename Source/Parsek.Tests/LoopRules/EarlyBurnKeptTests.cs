using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Whether a flight is aimed before or after the big burn it makes soon after a moon is said by the recorded flight alone, so a
    /// dock that nudges a station does not take a ship under way to the other path (todo ROUTE-STAGE-OF-THE-CLIMB-HOLDS-THE-LAUNCHES).
    /// </summary>
    [Collection("Sequential")]
    public class EarlyBurnKeptTests : IDisposable
    {
        private const double Day = 21600.0, NoStep = 5.0;
        private readonly List<string> lines = new List<string>();
        private LoopWorld world;

        public EarlyBurnKeptTests() => Begin();

        public void Dispose()
        {
            MissionLoopUnitBuilder.KeepsEarlyBurnForTesting = null;
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private void Begin()
        {
            world?.Dispose();
            LoopFlight.ResetProduct();
            world = LoopWorld.StockAsTheGameReadsIt();
            ParsekLog.TestSinkForTesting = lines.Add;
        }

        private LoopFlight Play(double burnAfter, bool endsInOrbit, bool route, double laterDays)
        {
            LoopFlight f = ForgedFlights.Play(world, HomeFromMinmus.Make(world, burnAfter, endsInOrbit), route, laterDays * Day / Situations.YearSeconds);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // The ship of the first launch at `part` of its run, built as the game builds it then.
        private double FlyUntil(LoopFlight f, double part, out double endUT)
        {
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, LaunchTable.First(f.Unit, 1)[0].UT + 1.0, out double leftUT, out endUT));
            double now = leftUT + part * (endUT - leftUT);
            world.ClockUT = now;
            if (f.Route != null && f.Unit.RelaunchSchedule is MissionRelaunchSchedule ladder && ladder.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch last))
            {
                f.Route.LastObservedLoopCycleIndex = last.Cycle - 1;
                RouteOrchestrator.RecordLadderBase(f.Route, ladder, now);
            }
            PushedStationTests.Build(f, now);
            return now;
        }

        private static void AssertSamePlace(Dictionary<int, Vector3d> was, LoopFlight f, double now, string what)
        {
            Dictionary<int, Vector3d> then = PushedStationTests.ShipsDrawn(f, now);
            Assert.NotEmpty(was);
            Assert.True(was.Keys.OrderBy(k => k).SequenceEqual(then.Keys.OrderBy(k => k)), what + ": other rows are drawn");
            Assert.True(was.All(ship => (then[ship.Key] - ship.Value).magnitude <= NoStep),
                what + ": moved " + was.Max(ship => (then[ship.Key] - ship.Value).magnitude) + " m");
        }

        private static void AssertNoJump(LoopFlight f, double now, double endUT, string what)
        {
            var jumps = new ShipJumps(f, now, endUT - 2.0);
            Assert.True(jumps.Meters <= NoStep, what + ": " + jumps.Where);
        }

        // Which way the last build aimed, by its own line; the next build writes it again.
        private bool KeepsTheBurn()
        {
            string line = lines.LastOrDefault(l => l.Contains(" its burn soon after Minmus"));
            lines.Clear();
            ParsekLog.ResetRateLimits();
            Assert.NotNull(line);
            return line.Contains(" is aimed after ");
        }

        // catches: the way chosen by the launches of the stations as they go round now. A nudge at a dock changed it, and the ship
        // under way, which kept its launch, was drawn on the other path: 2,887 km off for 0.05 m/s, 1,691 km for 0.2 m/s.
        [Theory]
        [InlineData(5000.0, 82.931, 0.05, true, false)]
        [InlineData(3000.0, 84.946, 0.2, true, false)]
        [InlineData(5000.0, 132.819, 0.1, true, false)]
        [InlineData(3000.0, 37.578, 0.2, true, false)]
        [InlineData(5000.0, 82.931, 1.0, true, false)]
        [InlineData(double.NaN, 0.0, 0.05, false, false)]
        [InlineData(double.NaN, 0.0, 0.05, false, true)]
        [InlineData(double.NaN, 0.0, 0.2, false, false)]
        [InlineData(double.NaN, 0.0, 0.2, false, true)]
        [InlineData(double.NaN, 0.0, 1.0, false, false)]
        [InlineData(double.NaN, 0.0, 1.0, false, true)]
        [InlineData(8000.0, 0.0, 0.2, false, false)]
        [InlineData(8000.0, 0.0, 0.2, false, true)]
        public void ANudgedStation_LeavesTheShipOnItsPath(double burnAfter, double laterDays, double metersPerSecond, bool endsInOrbit, bool route)
        {
            foreach (double part in new[] { 0.1, 0.244, 0.262, 0.6, 0.9 })
            {
                Begin();
                LoopFlight f = Play(burnAfter, endsInOrbit, route, laterDays);
                double now = FlyUntil(f, part, out double endUT);
                KeepsTheBurn();
                string what = "at " + part;
                Dictionary<int, Vector3d> was = PushedStationTests.ShipsDrawn(f, now);

                world.BurnStation(world.StationPids.OrderBy(p => p).ElementAt(part > 0.5 && !endsInOrbit ? 1 : 0), now, metersPerSecond, 0.0, 0.0);
                PushedStationTests.Build(f, now);

                Assert.True(KeepsTheBurn(), what);
                AssertSamePlace(was, f, now, what + " nudged");
                AssertNoJump(f, now, endUT, what + " nudged");

                double saved = now + 600.0;
                world.ClockUT = saved;
                PushedStationTests.Build(f, saved);
                was = PushedStationTests.ShipsDrawn(f, saved);
                lines.Clear();
                f = f.Reload(saved, routeTicked: true);
                PushedStationTests.Build(f, saved);

                AssertSamePlace(was, f, saved, what + " loaded");
                AssertNoJump(f, saved, endUT, what + " loaded");
            }
        }

        // catches: a ship whose launch is among the new ones too, though aimed from another place on, taken for the same: it jumped.
        // No station does that any more, so the other way is forced here.
        [Theory]
        [InlineData(5000.0, 82.931, 0.1)]
        [InlineData(5000.0, 82.931, 0.262)]
        [InlineData(3000.0, 84.946, 0.235)]
        public void TheOtherWay_HandsTheShipOver(double burnAfter, double laterDays, double part)
        {
            LoopFlight f = Play(burnAfter, true, false, laterDays);
            double now = FlyUntil(f, part, out double endUT);
            Dictionary<int, Vector3d> was = PushedStationTests.ShipsDrawn(f, now);

            MissionLoopUnitBuilder.KeepsEarlyBurnForTesting = false;
            for (int build = 0; build < 3; build++)
            {
                PushedStationTests.Build(f, now);

                Assert.NotNull(f.Unit.EarlierRun);
                AssertSamePlace(was, f, now, "build " + build);
            }
            AssertNoJump(f, now, endUT, "handed over");
        }

        // catches: the same on a route, whose ships are asked by LosesItsShip alone. No forged route launches together by both ways, so
        // the clocks of the loop stand in. Past the last aimed coast there is nothing left to lose.
        [Fact]
        public void TheOtherWay_LosesARouteShipUntilItsAimedCoastIsOver()
        {
            LoopFlight f = Play(5000.0, true, false, 82.931);
            double now = FlyUntil(f, 0.1, out double endUT);
            GhostPlaybackLogic.LoopUnit was = f.Unit;
            MissionLoopUnitBuilder.KeepsEarlyBurnForTesting = false;
            StationLaunchCommitment.ForgetRun(f.Mission.Id);
            PushedStationTests.Build(f, now);
            Assert.Null(f.Unit.EarlierRun);

            Assert.True(MissionLoopUnitBuilder.LosesItsShip(was, f.Unit, now, out double launchUT, out double untilUT));
            Assert.InRange(launchUT, now - 0.2 * (endUT - now), now);
            Assert.InRange(untilUT, endUT - 1.0, endUT + 1.0);
            Assert.False(MissionLoopUnitBuilder.LosesItsShip(was, f.Unit, endUT - 10.0, out _, out _));
            Assert.False(MissionLoopUnitBuilder.LosesItsShip(was, was, now, out _, out _));
        }

        // catches: a rule that gives the flight this was built for other launches.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheFlightHome_LeavesOnTheseDays(bool route)
        {
            LoopFlight f = Play(double.NaN, false, route, 0.0);

            Assert.Equal(new[] { 33.0, 45.0, 83.0, 95.0, 133.0, 145.0 },
                LaunchTable.First(f.Unit, 6, f.NowUT).Select(l => Math.Round((l.UT - f.NowUT) / Day)));
        }

        // catches: both ways worked out on every build, four times the cost, while a docking ship has the plan built seven times a second.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OnlyOneWayIsWorkedOut(bool route)
        {
            LoopFlight f = Play(double.NaN, false, route, 0.0);
            double now = FlyUntil(f, 0.9, out _);
            for (int build = 0; build < 3; build++)
            {
                lines.Clear();
                ParsekLog.ResetRateLimits();
                world.BurnStation(world.StationPids.Max(), now, 0.01, 0.0, 0.0);
                PushedStationTests.Build(f, now + build);

                Assert.Single(lines, l => l.Contains(" turned with Minmus to its station: "));
            }
        }

        // catches: a burn kept though the ship parts from a stage too soon after it, or though the coast before it is long enough to be
        // aimed; and one not kept where it is not.
        [Theory]
        [InlineData(500.0, double.NaN, true)]
        [InlineData(14000.0, double.NaN, true)]
        [InlineData(15000.0, double.NaN, false)]
        [InlineData(18000.0, double.NaN, false)]
        [InlineData(5000.0, 10000.0, false)]
        [InlineData(5000.0, 15000.0, false)]
        [InlineData(5000.0, 16000.0, true)]
        [InlineData(5000.0, 100000.0, true)]
        public void TheRecordedFlightSaysWhichWay(double burnAfter, double stageAfterTheBurn, bool kept)
        {
            ForgedFlight made = HomeFromMinmus.Make(world, burnAfter);
            if (!double.IsNaN(stageAfterTheBurn))
                HomeFromMinmus.LetGo(made, HomeFromMinmus.EdgeUT + burnAfter + stageAfterTheBurn);
            LoopFlight f = ForgedFlights.Play(world, made, false);

            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Equal(kept, KeepsTheBurn());
            foreach (uint station in world.StationPids.ToList())
                foreach (double metersPerSecond in new[] { 0.05, -0.2, 1.0, -5.0 })
                {
                    world.BurnStation(station, f.NowUT, metersPerSecond, 0.0, 0.0);
                    f.Rebuild();
                    Assert.Equal(kept, KeepsTheBurn());
                }
        }

        // catches: a stay in orbit at the end counted as a part of the way home. Every burn on that way was then an early one, and the
        // one into the low orbit the last of them.
        [Theory]
        [InlineData(5000.0, true)]
        [InlineData(18000.0, false)]
        public void AStayAtThePlanet_IsNoPartOfTheWayHome(double burnAfter, bool kept)
        {
            ForgedFlight made = HomeFromMinmus.Make(world, burnAfter, endsInOrbit: true, stays: 200.0 * Day);

            LoopFlight f = ForgedFlights.Play(world, made, false);

            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Equal(kept, KeepsTheBurn());
        }
    }
}
