using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that stop at a moon of their own planet and go on from there to another planet (<c>TourWayThere</c>, rules file
    /// section 12): the ship waits at the moon until its window, and comes to it where it then is.</summary>
    [Collection("Sequential")]
    public class TourWayThereTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public TourWayThereTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Play(string name, bool route = false, double laterYears = 0.0)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight f = ForgedFlights.Play(world, name, route, laterYears);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: a way there that is timed for the first launches only, and one that leaves out windows or waits at the moon for
        // the window after the next.
        [Theory]
        [InlineData("kerbin-mun-ground-duna-orbit", false)]
        [InlineData("kerbin-minmus-station-duna-orbit", false)]
        [InlineData("kerbin-minmus-base-duna-station", true)]
        public void FortyYearsOn_EveryWindowIsFlown_WithNoJump(string name, bool route)
        {
            LoopFlight f = Play(name, route, 40.0);
            Assert.Contains(log, l => l.Contains("@M") && l.Contains("Kerbin+"));
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 6);
            foreach ((LaunchTable.Launch a, LaunchTable.Launch b) in launches.Zip(launches.Skip(1), (a, b) => (a, b)))
                Assert.InRange((b.UT - a.UT) / DaySeconds, 850.0, 960.0);
            AuditResult audit = RuleAudit.Run(f, 3, f.NowUT);
            List<RuleBreak> broken = Situations.Judge(f, audit);
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // catches: the ship of a loop that ran at the update thrown onto the new timing in the middle of its flight, and a loop
        // that keeps the old timing after it.
        [Theory]
        [InlineData("kerbin-minmus-ground-duna-landing")]
        [InlineData("kerbin-minmus-station-duna-orbit")]
        public void TheShipUnderWay_FinishesAsItStarted_AndTheNextOneTakesTheNewTiming(string name)
        {
            LoopFlight l = Play(name);
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            List<double> today = LaunchTable.First(l.Unit, 4).Select(x => x.UT).ToList();
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 6.0 * lasts, onUT);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + 0.4 * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.98 * lasts; ut += lasts / 23.0)
            {
                double was = Assert.Single(FirstPassLandingTests.ShipsAt(before, ut).Values);
                Assert.Equal(was, Assert.Single(FirstPassLandingTests.ShipsAt(after, ut).Values), 0);
            }
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT);
            Assert.True(nextUT >= leftUT + 0.99 * lasts, "launches again after " + (nextUT - leftUT));
            Assert.Contains(today, ut => Math.Abs(ut - nextUT) < 1.0);
        }

        // catches: a split where a station of the planet and Minmus each want their own time: one of them would be missed.
        [Fact]
        public void AStationOnTheWayToTheMoon_KeepsTheEarlierTiming()
        {
            Play("kerbin-station-minmus-ground-duna-orbit");
            Assert.DoesNotContain(log, l => l.Contains("@Minmus"));
        }
    }
}
