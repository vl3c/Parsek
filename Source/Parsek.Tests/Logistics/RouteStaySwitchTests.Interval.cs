using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    // "Every N runs" changed on a running route (RouteIntervalSwitch), on the relay with its live loop unit:
    // cut run 116.02 s, docks 44.38 and 116.02 s after a launch.
    public partial class RouteStaySwitchTests
    {
        private const double Start = 9000.0;

        // A relay already on its cut run, switched on at Start.
        private static Route RunningRelay(int cadence = 1)
        {
            Route route = StoreRelay(RouteStatus.Paused, cadence);
            Tick(Start, Start);
            Assert.True(RouteOrchestrator.TryActivate(route, Start));
            Assert.Equal(cadence * Cut, route.DispatchInterval, 3);
            return route;
        }

        private static string DocksOf(params double[] launches)
            => Expected(launches.SelectMany(l => new[] { l + FirstDock, l + Cut }).ToArray());

        private static double DrawnUT(Route route, double ut)
        {
            LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, ut).Value;
            return RouteLoopClock.TryGetRouteLoopState(unit, ut, out double loopUT, out _, out _) ? loopUT : double.NaN;
        }

        // catches: the press paying a dock again, losing one of the run under way, moving its ship, or the next
        // launch not keeping the new distance.
        [Theory]
        [InlineData(1, 20.0, 3)]    // before the first dock
        [InlineData(1, 60.0, 3)]    // between the docks
        [InlineData(3, 60.0, 1)]
        [InlineData(3, 20.0, 2)]
        [InlineData(1, 10 * Cut + 60.0, 2)]
        public void NChangedWithAShipInTheAir_ItFliesOnAndIsPaidOnce(int from, double at, int to)
        {
            Route route = RunningRelay(from);
            double pressUT = Start + at, launch = Start + Math.Floor(at / (from * Cut)) * from * Cut;
            Tick(Start + 1.0, pressUT);
            double drawn = DrawnUT(route, pressUT);
            string before = Flown();

            Assert.True(RouteCadence.ApplyMultiplier(route, to, pressUT));
            Assert.Equal(to * Cut, route.DispatchInterval, 3);
            Assert.Equal(drawn, DrawnUT(route, pressUT), 3);
            Tick(pressUT, pressUT);
            Assert.Equal(before, Flown());

            Tick(pressUT + 1.0, launch + (2 * to + 1) * Cut + 1.0);
            string all = Flown();
            Assert.EndsWith(DocksOf(launch, launch + to * Cut, launch + 2 * to * Cut), all);
            Assert.Equal(Windows().Count, Windows().Select(e => StopOf(e) + "@" + e.RunUT.ToString("0.0")).Distinct().Count());
            Assert.Equal(0, route.SkippedCycles);
        }

        // catches: a route waiting for its next launch that does not take a shorter interval, launches at once
        // on a longer one, or pays for runs that never flew between its last launch and now.
        [Theory]
        [InlineData(4, 200.0, new[] { 3 }, 3 * Cut)]
        [InlineData(4, 300.0, new[] { 2 }, 300.0)]
        [InlineData(4, 300.0, new[] { 1 }, 300.0)]
        [InlineData(2, 150.0, new[] { 3, 4, 5, 4, 3 }, 3 * Cut)]
        [InlineData(2, 150.0, new[] { 3, 2 }, 2 * Cut)]
        [InlineData(6, 400.0, new[] { 9, 2, 5 }, 400.0 + 5 * Cut)]
        public void NChangedBetweenRuns_TheNextLaunchKeepsTheNewDistance(int from, double at, int[] presses, double next)
        {
            Route route = RunningRelay(from);
            Tick(Start + 1.0, Start + at);
            foreach (int n in presses)
                Assert.True(RouteCadence.ApplyMultiplier(route, n, Start + at));
            Tick(Start + at, Start + next + Cut + 1.0);
            // The last case launches at once on the 2 and keeps that ship on the 5 pressed after it.
            Assert.Equal(DocksOf(presses.Length == 3 ? new[] { Start, Start + at, Start + next } : new[] { Start, Start + next }), Flown());
            Assert.Equal(presses.Last() * Cut, route.DispatchInterval, 3);
        }

        // catches: any order of presses, at any moment and tick length, that loses or repeats a dock. The
        // twelve orders at one tick a second come in four parts, each well under the 10 s a test may take.
        [Theory]
        [InlineData(1.0, 0, 3)]
        [InlineData(1.0, 3, 3)]
        [InlineData(1.0, 6, 3)]
        [InlineData(1.0, 9, 3)]
        [InlineData(37.0, 0, 12)]
        [InlineData(700.0, 0, 12)]
        public void ManyPresses_EveryLaunchIsPaidOnce(double step, int firstSeed, int seeds)
        {
            var bad = new List<string>();
            for (int seed = firstSeed; seed < firstSeed + seeds; seed++)
            {
                RouteStore.ResetForTesting();
                RouteEventLog.ResetForTesting();
                RecordingStore.ResetForTesting();
                RouteOrchestrator.FreezeCatchUpClockForTesting();
                var random = new Random(seed);
                int n = 1 + random.Next(4);
                Route route = RunningRelay(n);
                var launches = new List<double> { Start };
                double ut = Start;
                for (int press = 0; press < 8; press++)
                {
                    double pressUT = ut + step * (1 + random.Next((int)(900.0 / step) + 2));
                    while (launches.Last() + n * Cut <= pressUT)
                        launches.Add(launches.Last() + n * Cut);
                    Tick(ut + step, pressUT, step);
                    ut = pressUT;
                    int to = 1 + random.Next(4);
                    bool changed = to != n;
                    Assert.Equal(changed, RouteCadence.ApplyMultiplier(route, to, ut));
                    n = to;
                    if (launches.Last() + n * Cut <= ut)
                        launches.Add(ut);
                }
                double endUT = ut + 9.3 * Cut;
                while (launches.Last() + n * Cut <= endUT)
                    launches.Add(launches.Last() + n * Cut);
                for (; ut < endUT; ut += step)
                    RouteOrchestrator.Tick(Math.Min(endUT, ut + step), Env);
                string want = string.Join(" ", DocksOf(launches.ToArray()).Split(' ')
                    .Where(d => double.Parse(d.Substring(2), System.Globalization.CultureInfo.InvariantCulture) <= endUT));
                if (Flown() != want)
                    bad.Add($"seed={seed}\n  got  {Flown()}\n  want {want}\n  " + string.Join("\n  ", logLines.Where(l => l.Contains("Route interval") || l.Contains("RouteCadence:"))));
                logLines.Clear();
            }
            Assert.True(bad.Count == 0, string.Join("\n", bad.Take(3)));
        }

        // catches: a route paused with cargo still on its ship losing that run to a press before Send, or
        // paying the stop it has made again.
        [Fact]
        public void NChangedOnARoutePausedMidRun_SendFinishesThatRun()
        {
            Route route = RunningRelay();
            Tick(Start + 1.0, Start + 60.0);
            Assert.True(RouteOrchestrator.TryPause(route, Start + 60.0));
            Assert.True(RouteCadence.ApplyMultiplier(route, 3, Start + 80.0));
            Assert.Equal(3 * Cut, route.DispatchInterval, 3);
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, Start + 90.0));
            Tick(Start + 91.0, Start + 8 * Cut);
            Assert.Equal(DocksOf(Start), Flown());
            Assert.Equal(1, route.CompletedCycles);
        }

        // catches: a rewind to a save from before the change paying the last dock before the save again, or
        // moving the ship that was in the air there; the player's N stays.
        [Theory]
        [InlineData(1, 3, 2 * Cut + 60.0)]
        [InlineData(1, 3, 2 * Cut + 20.0)]
        [InlineData(3, 1, 3 * Cut + 60.0)]
        [InlineData(3, 2, 3 * Cut + 200.0)]
        public void GoingBackBeforeTheChange_NothingIsPaidAgain(int from, int to, double at)
        {
            Route route = RunningRelay(from);
            double saveUT = Start + at, launch = Start + Math.Floor(at / (from * Cut)) * from * Cut;
            Tick(Start + 1.0, saveUT);
            string before = Flown();
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route saved = Route.DeserializeFrom(node);
            Tick(saveUT + 1.0, saveUT + 500.0);
            Assert.True(RouteCadence.ApplyMultiplier(route, to, saveUT + 500.0));
            Tick(saveUT + 501.0, saveUT + 900.0);

            RouteEventLog.RetireFutureRouteActionsAtRewind(saveUT, out _);
            RouteRewindClassifier.ResetCycleStateForRewind(route, saveUT);
            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new List<Route> { route }, new List<Route> { saved }, saveUT, saveUT, out int changed, out _);
            Assert.Equal(0, changed);
            Assert.Equal(before, Flown());
            Tick(saveUT + 1.0, saveUT + 1.0);
            Assert.Equal(to, route.CadenceMultiplier);
            Assert.Equal(to * Cut, route.DispatchInterval, 3);
            Tick(saveUT + 2.0, launch + (to + 1) * Cut + 1.0);
            Assert.EndsWith(DocksOf(launch, launch + to * Cut), Flown());
            Assert.StartsWith(before, Flown());
            Assert.Equal(Windows().Count, Windows().Select(e => e.RunUT.ToString("0.0")).Distinct().Count());
        }

        // catches: docks of launches in the past paid at the press, on a route that has launched nothing yet and
        // whose list, built again for the new interval, begins earlier (its station flies another orbit since).
        [Fact]
        public void NChangedBeforeTheFirstLaunch_NoLaunchOfThePastIsPaid()
        {
            Route route = RunningRelay();
            Func<Route, double, LoopUnit?> laterForOneRun = null;
            laterForOneRun = (r, ut) =>
            {
                double anchor = r.LoopAnchorUT;
                RouteOrchestrator.LoopUnitResolverForTesting = null;
                if (Math.Abs(r.DispatchInterval - Cut) < 1.0)
                    r.LoopAnchorUT = Start + 50 * Cut;
                LoopUnit? unit = RouteOrchestrator.ResolveLoopUnit(r, ut);
                r.LoopAnchorUT = anchor;
                RouteOrchestrator.LoopUnitResolverForTesting = laterForOneRun;
                return unit;
            };
            RouteOrchestrator.LoopUnitResolverForTesting = laterForOneRun;
            double pressUT = Start + 4 * Cut + 60.0;
            Tick(Start + 1.0, pressUT);
            Assert.Equal("", Flown());

            Assert.True(RouteCadence.ApplyMultiplier(route, 2, pressUT));
            Tick(pressUT, pressUT + 1.0);
            Assert.Equal("", Flown());
            Tick(pressUT + 2.0, pressUT + Cut + 1.0);
            Assert.Equal(DocksOf(pressUT), Flown());
            RouteOrchestrator.LoopUnitResolverForTesting = null;
        }

        // catches: a dock paid twice after going back to a save written while the new interval still waited,
        // with N back where the save's interval already is.
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void GoingBackToASaveWhoseIntervalWaited_NothingIsPaidAgain(int then)
        {
            Route route = RunningRelay();
            double saveUT = Start + 2 * Cut + 60.0;
            Tick(Start + 1.0, saveUT);
            string before = Flown();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => null;
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, saveUT));
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route saved = Route.DeserializeFrom(node);
            Assert.True(RouteCadence.ApplyMultiplier(route, then, saveUT));
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            Tick(saveUT + 1.0, saveUT + 200.0);

            RouteEventLog.RetireFutureRouteActionsAtRewind(saveUT, out _);
            RouteRewindClassifier.ResetCycleStateForRewind(route, saveUT);
            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new List<Route> { route }, new List<Route> { saved }, saveUT, saveUT, out _, out _);
            Tick(saveUT + 1.0, saveUT + 1.0);
            Assert.Equal(before, Flown());
            Assert.Equal(then * Cut, route.DispatchInterval, 3);
            Tick(saveUT + 2.0, Start + (3 + then) * Cut + 1.0);
            Assert.EndsWith(DocksOf(Start + 2 * Cut, Start + (2 + then) * Cut), Flown());
        }

        // catches: a press while the route's loop cannot be built (its recording is being read again) paying the
        // last dock once more when it can, or the N lost by a save in between.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NChangedWithNoLoopUnit_MovesWhenThereIsOne(bool saveBetween)
        {
            Route route = RunningRelay();
            Tick(Start + 1.0, Start + 60.0);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => null;
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, Start + 61.0));
            Assert.Equal(2, route.CadenceMultiplier);
            Assert.Equal(Cut, route.DispatchInterval, 3);
            if (saveBetween)
            {
                var node = new ConfigNode("ROUTE");
                route.SerializeInto(node);
                RouteStore.ResetForTesting();
                route = Route.DeserializeFrom(node);
                Assert.Equal(Cut, route.DispatchInterval, 3);
                RouteStore.AddRoute(route);
            }
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            Tick(Start + 62.0, Start + 3 * Cut + 1.0);
            Assert.Equal(2 * Cut, route.DispatchInterval, 3);
            Assert.Equal(DocksOf(Start, Start + 2 * Cut), Flown());
        }

        // catches: an interval no player chose (a route of an older save) read as a change of N.
        [Theory]
        [InlineData(300.0, 300.0, 1, false)]
        [InlineData(300.0, 300.0, 2, true)]
        [InlineData(600.0, 300.0, 1, true)]
        [InlineData(450.0, 300.0, 1, false)]
        [InlineData(0.0, 300.0, 1, false)]
        [InlineData(300.0, 0.0, 1, false)]
        [InlineData(double.NaN, 300.0, 1, false)]
        [InlineData(300.0, 300.0, 0, false)]
        public void AnIntervalOfAnotherN(double interval, double run, int n, bool stale)
            => Assert.Equal(stale, RouteIntervalSwitch.IsIntervalOfAnotherN(interval, run, n));
    }
}
