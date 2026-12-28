using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Near one planet a loop flies one ship at a time unless the player set a shorter interval
    /// (docs/dev/route-and-loop-rules.md "How often a route sends a ship", for loops too: owner,
    /// 2026-12-25). On made-up flights played through the product.
    /// </summary>
    [Collection("Sequential")]
    public class OneShipAtATimeTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public OneShipAtATimeTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>The player asks for a launch every so many seconds.</summary>
        internal static void Every(Mission m, double seconds)
        {
            m.LoopTimeUnit = LoopTimeUnit.Sec;
            m.LoopIntervalSeconds = seconds;
        }

        // The interval a mission is made with.
        private static void Untouched(Mission m) => Every(m, LoopTiming.UntouchedLoopIntervalSentinel);

        private static Stop[] Flight(string name)
        {
            Stop pad = Stop.Ground("Kerbin", -0.0972, -74.5577), low = Stop.Orbit("Kerbin", 100e3, 3);
            switch (name)
            {
                case "up and down": return new[] { pad, low, Stop.Ground("Kerbin") };
                // Longer than one turn of the ground, and than one lap of the moon.
                case "up, many laps": return new[] { pad, Stop.Orbit("Kerbin", 100e3, 30) };
                case "Mun": return new[] { pad, low, Stop.Orbit("Mun", 30e3, 3) };
                case "Minmus landing": return new[] { pad, low, Stop.Orbit("Minmus", 20e3, 3), Stop.Ground("Minmus") };
                case "in orbit": return new[] { Stop.Orbit("Kerbin", 100e3, 3), Stop.Orbit("Kerbin", 300e3, 3) };
                case "orbit to the Mun, many laps": return new[] { low, Stop.Orbit("Mun", 30e3, 150) };
                case "Duna": return new[] { pad, low, Stop.Orbit("Duna", 80e3, 3) };
                case "Jool": return new[] { pad, low, Stop.Orbit("Jool", 5000e3, 3) };
                default: throw new ArgumentException(name);
            }
        }

        private LoopFlight Loop(string name, Action<Mission> change)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Flight(name));
            f.Name = name;
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, name).Loop(change);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // catches: a loop whose interval nobody touched sending a ship every ten seconds, or twenty of them for each flight.
        [Theory]
        [InlineData("up and down")]
        [InlineData("up, many laps")]
        [InlineData("Mun")]
        [InlineData("Minmus landing")]
        [InlineData("in orbit")]
        [InlineData("orbit to the Mun, many laps")]
        public void AnIntervalNobodySet_FliesOneShipAtATime(string name)
        {
            foreach (Action<Mission> interval in new Action<Mission>[] { Untouched, m => { } })
            {
                LoopFlight.ResetStores();
                LoopFlight l = Loop(name, interval);
                Assert.False(GhostPlaybackLogic.OverlapsItself(l.Unit));
                Assert.Equal(1, l.Ships);
                List<LaunchTable.Launch> launches = LaunchTable.First(l.Unit, 4);
                Assert.Equal(4, launches.Count);
                double lasts = GhostPlaybackLogic.PlayedSpanSeconds(l.Unit);
                for (int n = 1; n < launches.Count; n++)
                    Assert.True(launches[n].UT >= launches[n - 1].UT + lasts - 1.0,
                        name + ": launch " + n + " leaves " + (launches[n].UT - launches[n - 1].UT) + " s after the last, which flies " + lasts);
                for (double ut = launches[0].UT; ut < launches[3].UT; ut += lasts / 37.0)
                    Assert.InRange(FirstPassLandingTests.ShipsAt(l, ut).Count, 0, 1);
            }
        }

        // catches: a flight a rounding error longer than whole periods (145.000000000016 s, launched every 145 s) taken for one
        // that overlaps itself.
        [Fact]
        public void AFlightARoundingErrorLongerThanItsPeriod_DoesNotOverlapItself()
        {
            LoopFlight l = LoopFlight.Fixture(world, "refly-autopilot-recorded").Loop(Untouched);
            Assert.True(l.Refusal == null, l.Refusal);
            double lasts = GhostPlaybackLogic.PlayedSpanSeconds(l.Unit), whole = Math.Round(lasts / 5.0) * 5.0;
            Assert.True(lasts > whole && lasts < whole + 1e-9, "the fixture's flight takes " + lasts.ToString("R", CultureInfo.InvariantCulture));
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(l.Unit));
            Assert.False(GhostPlaybackLogic.OverlapsItself(l.Unit));
            Assert.True(l.Unit.CadenceSeconds >= lasts);
        }

        // catches: the interval the player set by hand read as if nobody had.
        [Theory]
        [InlineData("up, many laps")]
        [InlineData("in orbit")]
        [InlineData("orbit to the Mun, many laps")]
        public void AnIntervalSetByHand_StillSendsShipsSideBySide(string name)
        {
            LoopFlight l = Loop(name, m => Every(m, 900.0));
            Assert.True(GhostPlaybackLogic.OverlapsItself(l.Unit));
            Assert.InRange(l.Unit.OverlapCadenceSeconds, 900.0, 0.7 * GhostPlaybackLogic.PlayedSpanSeconds(l.Unit));
        }

        // catches: a flight between planets held back until the last ship is home: one leaves in every window.
        [Theory]
        [InlineData("Duna")]
        [InlineData("Jool")]
        public void BetweenPlanets_OneShipLeavesInEveryWindow(string name)
        {
            LoopFlight l = Loop(name, Untouched);
            Assert.True(l.Unit.ReaimPlan.HasValue);
            double synodic = l.Unit.ReaimSchedule.Value.SynodicPeriodSeconds, lasts = GhostPlaybackLogic.PlayedSpanSeconds(l.Unit);
            Assert.Equal((int)Math.Ceiling(lasts / synodic), l.Ships);
        }

        // catches: a loop that sent ships side by side dropping those under way at the update, sending more of them after it, or
        // starting on today's timing while one still flies.
        [Theory]
        [InlineData("up, many laps", true)]
        [InlineData("up, many laps", false)]
        [InlineData("in orbit", true)]
        [InlineData("in orbit", false)]
        [InlineData("orbit to the Mun, many laps", true)]
        [InlineData("orbit to the Mun, many laps", false)]
        public void ShipsUnderWayAtTheUpdate_AllFlyToTheirEnd_ThenOneAtATime(string name, bool since106)
        {
            LoopFlight l = Loop(name, Untouched);
            double lasts = GhostPlaybackLogic.PlayedSpanSeconds(l.Unit), loadUT = l.Mission.LoopAnchorUT + 5.37 * lasts;
            l.Mission.LoopRules107FromUT = loadUT;
            l.Mission.LoopTrueWindowsFromUT = since106 ? l.Mission.LoopAnchorUT : loadUT;
            l = l.Reload(loadUT);

            Assert.Contains(log, x => x.Contains("one ship at a time hand-over") && x.Contains("finishes=ships-under-way"));
            GhostPlaybackLogic.LoopUnit old = l.Unit;
            while (old.EarlierRun != null) old = old.EarlierRun.Unit;
            double step = old.OverlapCadenceSeconds, untilUT = l.Unit.EarlierRun.UntilUT;
            Assert.InRange(step, 0.0, 0.7 * lasts);
            long last = (long)Math.Floor((loadUT - old.PhaseAnchorUT) / step);
            Assert.InRange(untilUT, old.PhaseAnchorUT + last * step + lasts, old.PhaseAnchorUT + (last + 1) * step + lasts);
            for (double ut = loadUT; ut < untilUT; ut += lasts / 97.0)
            {
                SortedDictionary<long, double> ships = FirstPassLandingTests.ShipsAt(l, ut);
                Assert.True(ships.Keys.All(k => k <= last), "a ship left on the old clock at load+" + (ut - loadUT));
                for (long k = Math.Max(0, last - 25); k <= last; k++)
                {
                    double plays = old.SpanStartUT + ut - (old.PhaseAnchorUT + k * step);
                    if (plays > old.SpanEndUT - 0.5)
                        continue;
                    Assert.True(ships.TryGetValue(k, out double shown), "ship " + k + " lost at load+" + (ut - loadUT));
                    Assert.InRange(shown, plays - 0.01, plays + 0.01);
                }
            }

            // From then on it is a loop switched on at that time.
            double firstUT = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, loadUT);
            Assert.True(firstUT >= untilUT - 1e-3, "the first launch " + (untilUT - firstUT) + " s too early");
            Assert.False(GhostPlaybackLogic.OverlapsItself(l.Unit));
            for (double ut = untilUT; ut < firstUT + 2.5 * lasts; ut += lasts / 97.0)
                Assert.InRange(FirstPassLandingTests.ShipsAt(l, ut).Count, 0, 1);
            LoopFlight fresh = Loop2(l, untilUT);
            Assert.Equal(GhostPlaybackLogic.NextLoopLaunchUT(fresh.Unit, untilUT), firstUT, 0);

            // The same on every later load.
            LoopFlight again = l.Reload(loadUT + 0.4 * lasts);
            Assert.Equal(untilUT, again.Unit.EarlierRun.UntilUT, 2);
            Assert.Equal(firstUT, GhostPlaybackLogic.NextLoopLaunchUT(again.Unit, loadUT), 2);
        }

        // catches: docked time on the ground kept by a loop whose interval nobody set, for copies it no longer sends; or taken
        // away from the copies that are still under way at the update.
        [Fact]
        public void DockedTimeOnTheGround_IsLeftOut_ButNotOfTheShipsUnderWay()
        {
            LoopFlight l = LoopFlight.Fixture(world, "rover-route-recorded").Loop(Untouched);
            double recorded = l.Unit.SpanEndUT - l.Unit.SpanStartUT, lasts = GhostPlaybackLogic.PlayedSpanSeconds(l.Unit);
            Assert.True(GhostPlaybackLogic.LeavesOutDockedTime(l.Unit) && lasts < recorded - 30.0, lasts + " of " + recorded);
            Assert.Equal(lasts, l.Unit.CadenceSeconds, 6);
            Assert.Equal(lasts, l.Unit.OverlapCadenceSeconds, 6);
            Assert.DoesNotContain(log, x => x.Contains("stay cuts refused"));

            double loadUT = l.Mission.LoopAnchorUT + 5.37 * recorded;
            l.Mission.LoopRules107FromUT = loadUT;
            l = l.Reload(loadUT);
            GhostPlaybackLogic.LoopUnit old = l.Unit;
            while (old.EarlierRun != null) old = old.EarlierRun.Unit;
            Assert.False(GhostPlaybackLogic.LeavesOutDockedTime(old));
            Assert.True(GhostPlaybackLogic.OverlapsItself(old) && GhostPlaybackLogic.LeavesOutDockedTime(l.Unit));
            double untilUT = l.Unit.EarlierRun.UntilUT, firstUT = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, loadUT);
            Assert.True(untilUT >= loadUT + 0.5 * recorded && firstUT >= untilUT - 1e-3, firstUT + " " + untilUT);
            Assert.Equal(lasts, l.Unit.OverlapCadenceSeconds, 6);
        }

        // The same mission switched off and on again at a time.
        private static LoopFlight Loop2(LoopFlight l, double ut)
        {
            var fresh = new LoopFlight { World = l.World, Name = l.Name, Tree = l.Tree, Trees = l.Trees, Committed = l.Committed, NowUT = ut };
            return fresh.Loop(m => { Untouched(m); m.LoopRules107FromUT = ut; });
        }

        // catches: a loop that is timed as before asked to finish a run first, and with it to miss a launch.
        [Fact]
        public void ALoopTheRulesDoNotChange_HandsNothingOver()
        {
            LoopFlight l = Loop("in orbit", m => Every(m, 900.0));
            double step = l.Unit.OverlapCadenceSeconds, anchorUT = l.Unit.PhaseAnchorUT;
            l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT + 50.0 * step;
            l = l.Reload(l.Mission.LoopRules107FromUT);
            Assert.Null(l.Unit.EarlierRun);
            Assert.Equal(step, l.Unit.OverlapCadenceSeconds, 6);
            Assert.Equal(anchorUT, l.Unit.PhaseAnchorUT, 6);
        }
    }
}
