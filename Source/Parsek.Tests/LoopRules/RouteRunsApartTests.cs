using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Near one planet a supply route finishes the run under way before it sends the next ship (docs/dev/route-and-loop-rules.md
    /// "How often a route sends a ship"; owner, 2026-12-30), also when its stations are pushed or the game is loaded while the
    /// ship is on its way. Read from the ships the scenes draw, on made-up flights played through the product.
    /// </summary>
    [Collection("Sequential")]
    public class RouteRunsApartTests : IDisposable
    {
        private const double PartsOfARun = 200.0;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public RouteRunsApartTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Route(string name)
        {
            LoopFlight l = ForgedFlights.Play(world, name, true);
            Assert.True(l.Refusal == null, name + ": " + l.Refusal);
            return l;
        }

        // From a launch to the next: one ship at most, always this launch's, and it gets to the end of the run.
        private void FliesToItsEnd(LoopFlight l, long cycle, double fromUT, double nextUT, string what)
        {
            double run = l.Unit.SpanEndUT - l.Unit.SpanStartUT, step = run / PartsOfARun, reached = double.NegativeInfinity;
            var at = new List<double>();
            for (double ut = fromUT + 0.01; ut < nextUT && at.Count < 20.0 * PartsOfARun; ut += step)
                at.Add(ut);
            at.Add(nextUT - 0.01);
            foreach (double ut in at)
            {
                SortedDictionary<long, double> ships = FirstPassLandingTests.ShipsAt(l, ut);
                Assert.True(ships.Count <= 1, what + ": " + ships.Count + " ships at once");
                Assert.True(ships.Count == 0 || ships.ContainsKey(cycle), what + ": another ship before the next launch");
                foreach (double shown in ships.Values)
                    reached = Math.Max(reached, shown);
            }
            // To the second: a ship still drawn when the next one leaves is at the end of its run.
            foreach (double shown in FirstPassLandingTests.ShipsAt(l, nextUT - 0.01).Values)
                Assert.True(shown >= l.Unit.SpanEndUT - 1.0, what + ": the next ship leaves " + (l.Unit.SpanEndUT - shown) + " s before the end of the run");
            output.WriteLine(what + ": run " + run + " s, next after " + (nextUT - fromUT) + " s, seen up to " + (l.Unit.SpanEndUT - reached) + " s before its end");
            Assert.True(reached >= l.Unit.SpanEndUT - 1.5 * step, what + ": the ship is gone " + (l.Unit.SpanEndUT - reached) + " s before the end of its run");
        }

        public static IEnumerable<object[]> NearOnePlanet => new[]
        {
            "kerbin-ground-station", "kerbin-ground-orbit-station", "kerbin-ground-base", "mun-base-mun-station", "mun-station-ground-station",
            "kerbin-two-stations", "kerbin-three-stations", "kerbin-ground-mun-base", "kerbin-ground-mun-station", "kerbin-ground-station-mun-station",
            "kerbin-ground-minmus-base", "kerbin-station-mun-base-and-back", "mun-station-minmus-station", "minmus-station-kerbin-base",
            "kerbin-two-stations-base", "kerbin-ground-two-stations-base",
            "kerbin-two-stations-ground-station", "kerbin-ground-station-ground-station",
        }.Select(n => new object[] { n });

        // catches: a route that sends a ship while the last one still flies, or takes the last one away to send it.
        [Theory]
        [MemberData(nameof(NearOnePlanet))]
        public void TheNextShipLeavesAfterTheRunHasEnded(string name)
        {
            LoopFlight l = Route(name);
            Assert.Equal(1, l.Ships);
            List<LaunchTable.Launch> launches = LaunchTable.First(l.Unit, 4);
            Assert.Equal(4, launches.Count);
            for (int n = 0; n < 3; n++)
                FliesToItsEnd(l, launches[n].Cycle, launches[n].UT, launches[n + 1].UT, name + " launch " + n);
        }

        // catches: a route timed anew in the middle of a run (its stations pushed, the game loaded) that sends the next ship before
        // the one on its way is done.
        [Theory]
        [InlineData("kerbin-ground-station", 0.3)]
        [InlineData("kerbin-ground-station", 0.95)]
        [InlineData("mun-station-ground-station", 0.5)]
        [InlineData("kerbin-two-stations", 0.5)]
        [InlineData("kerbin-two-stations", 0.95)]
        [InlineData("kerbin-ground-mun-station", 0.5)]
        [InlineData("kerbin-ground-station-mun-station", 0.5)]
        [InlineData("mun-station-minmus-station", 0.5)]
        public void AChangeInTheMiddleOfARun_WaitsForItsEnd(string name, double part)
        {
            foreach (bool pushed in new[] { true, false })
            {
                LoopFlight.ResetStores();
                LoopFlight l = Route(name);
                LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
                double now = second.UT + part * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
                world.ClockUT = now;
                if (pushed)
                {
                    l.BuildAgain(now);
                    foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                        world.BurnStation(pid, now, 2.0, 0.0, 0.0);
                    l.BuildAgain(now);
                }
                else
                    l = l.Reload(now);
                double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, now);
                SortedDictionary<long, double> ships = FirstPassLandingTests.ShipsAt(l, now);
                Assert.Single(ships);
                FliesToItsEnd(l, ships.Keys.First(), now, nextUT, name + (pushed ? " pushed" : " loaded") + " at " + part);
            }
        }
    }
}
