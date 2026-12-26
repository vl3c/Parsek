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

        // catches: several ships on a route there and back, or on a flight past a third planet, whose windows are not even.
        [Theory]
        [InlineData("kerbin-duna-base-and-back", true)]
        [InlineData("kerbin-past-eve-moho", false)]
        public void EveryOtherTour_StaysAtOneShip(string name, bool route) => Assert.Equal(1, Play(name, route).Ships);
    }
}
