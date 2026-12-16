using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half of the fire reach measurement (lane GFR-1, todo REENTRY-FIRE-300M-REACH).
    /// </summary>
    public class GhostFireReachTimingTests
    {
        // catches: a drift of the machine (heat, another session) landing on one mode.
        [Fact]
        public void Order_GivesEachModeTheSameShareAndTheSameMeanPlace()
        {
            var places = GhostFireReachTiming.Order
                .Select((mode, at) => new { mode, at })
                .GroupBy(x => x.mode)
                .ToDictionary(g => g.Key, g => g.Select(x => x.at).ToList());
            Assert.Equal(3, places.Count);
            foreach (List<int> p in places.Values)
            {
                Assert.Equal(4, p.Count);
                Assert.Equal((GhostFireReachTiming.Order.Length - 1) / 2.0, p.Average());
            }
        }

        [Fact]
        public void Cases_CoverOneAndFourGhosts_AndPriceShorterReachesInTheSameFlight()
        {
            Assert.Equal(new[] { 1, GhostAeroFx.FullFireCap }, GhostFireReachTiming.BurningCounts);
            Assert.Contains(GhostFireReachTiming.Distances, d => d < GhostFireReachTiming.OldReach);
            Assert.Contains(GhostFireReachTiming.Distances, d => d > GhostFireReachTiming.OldReach);
            Assert.Equal(new[] { 350f, 650f, 1250f, 1750f, 2300f },
                GhostFireReachTiming.Distances.Select(GhostFireReachTiming.TrialReach));
            // The shipped reach is one the lane prices, or shorter than one it prices.
            Assert.True(GhostAeroFx.FullFireReachMeters
                <= GhostFireReachTiming.TrialReach(GhostFireReachTiming.Distances.Max()));
        }

        [Fact]
        public void Quantile_InterpolatesAndTakesAnyOrder()
        {
            Assert.Equal(2.5, GhostFireReachTiming.Quantile(new List<double> { 4, 1, 3, 2 }, 0.5), 9);
            Assert.Equal(4.0, GhostFireReachTiming.Quantile(new List<double> { 4, 1, 3, 2 }, 1.0), 9);
            Assert.Equal(7.0, GhostFireReachTiming.Quantile(new List<double> { 7 }, 0.95), 9);
            Assert.True(double.IsNaN(GhostFireReachTiming.Quantile(new List<double>(), 0.5)));
            Assert.True(double.IsNaN(GhostFireReachTiming.Mean(null)));
            Assert.Equal(2.0, GhostFireReachTiming.Mean(new List<double> { 1, 3 }), 9);
        }

        [Fact]
        public void Case_SplitsTheFiresShareAndWhatTheReachAdds()
        {
            var r = new GhostFireReachTiming.CaseResult
            {
                Burning = 4, Distance = 2200f, Reach = 2300f, OffMs = 6.0, Reach300Ms = 6.1, ReachFullMs = 7.5,
                OffP95 = 7, Reach300P95 = 7.2, ReachFullP95 = 9, Cpu300Ms = 0.1, CpuFullMs = 1.2,
                Drawn300 = 0, Glows300 = 4, DrawnFull = 4, GlowsFull = 0, Submeshes = 376, FarClipFull = 2312f,
            };
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal("Fire reach case: burning=4 dist=2200m reach=2300m offMs=6.000 r300Ms=6.100 fullMs=7.500 "
                    + "fire300Ms=0.100 fireFullMs=1.500 addedMs=1.400 p95=(7.000,7.200,9.000) "
                    + "cpu300Ms=0.100 cpuFullMs=1.200 r300=(drawn=0 glow=4) full=(drawn=4 glow=0) "
                    + "drawCalls=376 farClip=2312m", GhostFireReachTiming.FormatCase(r));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }
}
