using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops to another planet and back in one recording, whose run is longer than the time between two transfer windows
    /// (docs/dev/route-and-loop-rules.md section 14 and "How often a route sends a ship"; todo TOUR-THERE-AND-BACK-ONE-SHIP):
    /// one ship leaves in every window, several under way at once, each on recordings of its own.
    /// </summary>
    [Collection("Sequential")]
    public class TourEveryWindowTests : IDisposable
    {
        private const double Window = 19645697.3;
        private readonly LoopWorld world;

        public TourEveryWindowTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private LoopFlight Play(string name, bool route = false)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: a loop there and back that keeps the next ship home until the last one is home, so that every second window
        // goes by without one; a ship that leaves twice in one window; and a further ship that misses its ground.
        [Fact]
        public void ALoopToDunaAndBack_SendsAShipInEveryWindow()
        {
            LoopFlight f = Play("kerbin-duna-base-and-back");
            Assert.True(f.Unit.DrawsEachLaunch, "not a tour");
            Assert.Equal(2, f.Ships);
            List<double> own = LaunchTable.First(f.Unit, 4).Select(l => l.UT).ToList(), other = LaunchTable.First(f.FurtherShip(1).Unit, 4).Select(l => l.UT).ToList();
            List<double> all = own.Concat(other).OrderBy(ut => ut).ToList();
            for (int i = 1; i < 7; i++)
                Assert.InRange((all[i] - all[i - 1]) / Window, 0.9, 1.1);
            double run = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            for (int i = 1; i < 4; i++)
                Assert.True(own[i] - own[i - 1] > 0.9 * run && other[i] - other[i - 1] > 0.9 * run, "a ship leaves before it is home");
            foreach (LoopFlight ship in new[] { f, f.FurtherShip(1) })
            {
                AuditResult audit = RuleAudit.Run(ship, 3);
                Assert.True(audit.Launches.Count == 3 && audit.Worst(LoopEventKind.Landing) < 5.0 && audit.Worst(LoopEventKind.Liftoff) < 5.0
                    && audit.WorstJump < 5.0, audit.Table());
            }
        }

        // catches: launches of the ship that already flies moved by the ones that join it.
        [Fact]
        public void TheRecordedShip_KeepsTheLaunchesItHadAlone()
        {
            LoopFlight f = Play("kerbin-duna-base-and-back");
            List<double> now = LaunchTable.First(f.Unit, 3).Select(l => l.UT).ToList();
            f.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            f.Mission.LoopIntervalSeconds = 1.0;
            f.Build();
            Assert.Equal(1, f.Ships);
            List<double> alone = LaunchTable.First(f.Unit, 3).Select(l => l.UT).ToList();
            Assert.True(now.Zip(alone, (a, b) => Math.Abs(a - b)).Max() < 1.0, string.Join(" ", now) + "\n" + string.Join(" ", alone));
        }

        private static void AsMade(Mission m)
        {
            m.LoopTimeUnit = LoopTimeUnit.Sec;
            m.LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel;
        }

        // catches: the seconds a mission is made with read as asked for by the player, which kept the next ship home until the
        // last one was back.
        [Fact]
        public void AnIntervalNobodySet_SendsAShipInEveryWindow()
        {
            LoopFlight f = Play("kerbin-duna-base-and-back");
            List<double> auto = LaunchTable.First(f.Unit, 3).Select(l => l.UT).ToList();
            AsMade(f.Mission);
            f.Mission.LoopRules107FromUT = f.Mission.LoopAnchorUT;
            f.Build();
            Assert.Equal(2, f.Ships);
            Assert.Equal(auto, LaunchTable.First(f.Unit, 3).Select(l => l.UT).ToList());
        }

        // catches: a loop that ran one ship at a time before the update whose ship under way is lost or moved by it, and one
        // that goes on with a single ship after it.
        [Fact]
        public void AnIntervalNobodySet_FinishesTheRunUnderWayAtTheUpdate()
        {
            LoopFlight f = Play("kerbin-duna-base-and-back");
            double onUT = f.Mission.LoopAnchorUT;
            // Any interval that is asked for flies as 1.0.6 did with the one it was made with.
            f.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            f.Mission.LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel + 1.0;
            f.Build();
            Assert.Equal(1, f.Ships);
            List<double> before = LaunchTable.First(f.Unit, 3).Select(l => l.UT).ToList();
            double run = f.Unit.SpanEndUT - f.Unit.SpanStartUT, loadUT = before[1] + 0.3 * run;
            AsMade(f.Mission);
            f.Mission.LoopRules107FromUT = loadUT;
            LoopFlight now = f.Reload(loadUT);
            Assert.True(now.Refusal == null, now.Refusal);
            Assert.Equal(onUT, now.Mission.LoopAnchorUT);
            Assert.Equal(2, now.Ships);
            List<double> all = Enumerable.Range(0, 2).SelectMany(s => LaunchTable.First((s == 0 ? now : now.FurtherShip(s)).Unit, 3).Select(l => l.UT))
                .OrderBy(ut => ut).ToList();
            string what = "before: " + string.Join(" ", before) + "\nnow: " + string.Join(" ", all) + "\nload: " + loadUT;
            Assert.True(Math.Abs(all[0] - before[0]) < 1.0 && Math.Abs(all[1] - before[1]) < 1.0, what);
            Assert.True(all[2] > loadUT && all[2] < before[2] - 0.5 * Window, what);
            for (int i = 3; i < 5; i++)
                Assert.True(Math.Abs((all[i] - all[i - 1]) / Window - 1.0) < 0.1, what);
        }

        // catches: a flight that sends one ship at a time either way handed over all the same, which searches its next launch anew.
        [Fact]
        public void AnIntervalNobodySet_OnATourOfOneShip_ChangesNothingAtTheUpdate()
        {
            LoopFlight f = Play("kerbin-past-eve-moho");
            double loadUT = LaunchTable.First(f.Unit, 1)[0].UT + 1000.0;
            f.Mission.LoopRules107FromUT = loadUT;
            LoopFlight now = f.Reload(loadUT);
            bool handsOver = now.Unit.RelaunchSchedule.HandsOverItself;
            List<double> auto = LaunchTable.First(now.Unit, 3).Select(l => l.UT).ToList();
            AsMade(now.Mission);
            now.Build();
            Assert.Equal(handsOver, now.Unit.RelaunchSchedule.HandsOverItself);
            Assert.Equal(auto, LaunchTable.First(now.Unit, 3).Select(l => l.UT).ToList());
        }

        // catches: the ship under way of a flight that sends one at a time either way, gone while the launches of only one of the
        // two timings are found yet: they have to be one search.
        [Fact]
        public void AnIntervalNobodySet_OnATourOfOneShip_KeepsItsShipWhileTheNextLaunchIsWorkedOut()
        {
            LoopFlight f = Play("kerbin-past-eve-moho");
            AsMade(f.Mission);
            f.Build();
            double firstUT = LaunchTable.First(f.Unit, 1)[0].UT, loadUT = firstUT + 0.3 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            f.Mission.LoopRules107FromUT = loadUT;
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            LoopFlight now = f.Reload(loadUT);
            Assert.False(now.Unit.RelaunchSchedule.HandsOverItself);
            Assert.True(double.IsNaN(GhostPlaybackLogic.NextLoopLaunchUT(now.Unit, loadUT)), "found at once");
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            Assert.False(double.IsNaN(GhostPlaybackLogic.NextLoopLaunchUT(now.Unit, loadUT)));
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            now.Build();
            Assert.Null(now.Unit.EarlierRun);
            Assert.Equal(firstUT, LaunchTable.First(now.Unit, 1)[0].UT);
        }

        // catches: several ships on a route there and back, or on a flight past a third planet, whose windows are not even.
        [Theory]
        [InlineData("kerbin-duna-base-and-back", true)]
        [InlineData("kerbin-past-eve-moho", false)]
        public void EveryOtherTour_StaysAtOneShip(string name, bool route) => Assert.Equal(1, Play(name, route).Ships);
    }
}
