using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>The limits of loops and routes that are speeds, and how they grow with the home planet (rules file, G9).</summary>
    [Collection("Sequential")]
    public class SpeedLimitsTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public SpeedLimitsTests()
        {
            LoopFlight.ResetProduct();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static LoopWorld WorldOf(string system)
            => system == "stock" ? LoopWorld.Stock() : RescaledFlights.World(system);

        // catches: a stock limit moved by a rounding, and a scale by size or by pull alone.
        [Theory]
        [InlineData("stock", 100, 700, 1000)]
        [InlineData("2.5x", 158, 1107, 1581)]
        [InlineData("jnsq", 163, 1143, 1633)]
        [InlineData("10x", 316, 2214, 3162)]
        public void TheLimits_GrowWithTheSpeedRoundTheHomePlanet(string system, int aiming, int keptBurn, int cleanLaunch)
        {
            using (LoopWorld w = WorldOf(system))
            {
                SpeedLimits limits = LaunchPlanRequest.LimitsOf(w.Bodies);
                Assert.Equal(new double[] { aiming, keptBurn, cleanLaunch },
                    new[] { limits.Aiming, limits.KeptBurn, limits.CleanLaunch }.Select(x => system == "stock" ? x : Math.Round(x)));
                Assert.Equal(system == "stock", limits.AreStock);
            }
        }

        // catches: a smaller home, a home as good as stock's, or one whose numbers are not known with other limits than stock's.
        [Theory]
        [InlineData(6.5138398e10, 200000.0)]
        [InlineData(3.6e12, 600000.0)]
        [InlineData(double.NaN, 600000.0)]
        [InlineData(3.5316e12, 0.0)]
        [InlineData(0.0, 0.0)]
        public void AnyOtherHome_HasTheStockLimits(double gravParameter, double radius)
        {
            SpeedLimits limits = SpeedLimits.OfHome(gravParameter, radius);
            Assert.True(limits.AreStock);
            Assert.Equal((100.0, 700.0, 1000.0), (limits.Aiming, limits.KeptBurn, limits.CleanLaunch));
        }

        private static LaunchPlanRequest Asked(LoopWorld w, in UnitTiming timing)
            => new LaunchPlanRequest { Settings = LaunchSettings.For(new Mission { Id = "m" }, timing), Bodies = w.Bodies };

        // catches: a ship under way at the update that is aimed anew by limits its launch did not have.
        [Fact]
        public void TheTimingOfAnEarlierRelease_HasTheStockLimits()
        {
            using (LoopWorld w = WorldOf("jnsq"))
            {
                Assert.False(Asked(w, default).Limits.AreStock);
                Assert.True(Asked(w, default(UnitTiming).AsOf106()).Limits.AreStock);
                Assert.True(Asked(w, UnitTiming.Earlier()).Limits.AreStock);
            }
        }

        // catches: a loop past other planets that ran at the update and whose run under way changes its times; new launches that
        // keep the stock limits.
        [Fact]
        public void ALoopThatRan_FinishesItsRunByTheStockLimits()
        {
            using (LoopWorld w = WorldOf("2.5x"))
            {
                const string name = "2.5x:kerbin-past-eve-moho";
                RescaledFlights.Make(w, name).PutInStore();
                MissionLoopUnitBuilder.SuppressLogging = false;
                LoopFlight l = LoopFlight.FromStore(w, name).Loop();
                List<double> today = LaunchTable.First(l.Unit, 3).Select(x => x.UT).ToList();
                Assert.Contains(log, x => x.Contains("tour=") && x.Contains("limits=[1.58x aiming=158 keptBurn=1107 cleanLaunch=1581]"));

                l.Mission.LoopRules107FromUT = l.NowUT + 60.0 * Situations.YearSeconds;
                double old = LaunchTable.First(l.Build().Unit, 1)[0].UT;
                Assert.True(Math.Abs(old - today[0]) > 86400.0, "the limits change nothing on this flight");

                double loadUT = old + 0.4 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
                l.Mission.LoopRules107FromUT = loadUT;
                l = l.Reload(loadUT);
                List<double> now = LaunchTable.First(l.Unit, 2).Select(x => x.UT).ToList();
                Assert.Equal(old, now[0], 3);
                Assert.Contains(now[1], today);
            }
        }
    }
}
