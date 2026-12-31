using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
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
                List<double> today = LaunchTable.First(l.Unit, 2).Select(x => x.UT).ToList();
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

        // catches: a loop there and back that sent one ship at a time before the update, whose ship under way is aimed by the
        // grown limits, and one that goes on with a single ship after it.
        [Fact]
        public void ALoopThereAndBackThatRan_FinishesItsRunByTheStockLimits_AndThenSendsAShipInEveryWindow()
        {
            using (LoopWorld w = WorldOf("2.5x"))
            {
                const string name = "2.5x:kerbin-duna-base-and-back";
                RescaledFlights.Make(w, name).PutInStore();
                LoopFlight l = LoopFlight.FromStore(w, name).Loop();
                l.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
                l.Mission.LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel;
                l.Mission.LoopRules107FromUT = l.NowUT + 60.0 * Situations.YearSeconds;
                l.Build();
                // The launches before the update are taken in turn by the two ships that fly after it.
                List<double> Launches(LoopFlight f) => new[] { f, f.FurtherShip(1) }
                    .SelectMany(ship => LaunchTable.First(ship.Unit, 3).Select(x => x.UT)).OrderBy(ut => ut).ToList();
                Assert.Equal(2, l.Ships);
                List<double> old = Launches(l);
                double lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT, loadUT = old[1] + 0.3 * lasts;
                Assert.True(old[2] - old[1] > lasts, "several ships are under way at once");
                List<double> uts = Enumerable.Range(0, 60).Select(i => loadUT + 5.0 + i * 0.69 * lasts / 60.0).ToList();
                LoopFlight flying = l.FurtherShip(1);
                flying.SetUnit(flying.Unit.At(loadUT));
                var probe = new ReplayProbe(flying);
                List<Dictionary<int, Vector3d>> was = uts.Select(ut => GhostsAt(probe, ut)).ToList();
                Assert.True(was.Count(x => x.Count > 0) > 50, "the ship is not under way");

                l.Mission.LoopRules107FromUT = loadUT;
                l = l.Reload(loadUT);
                Assert.True(l.Refusal == null, l.Refusal);
                Assert.False(l.Unit.Limits.AreStock);
                List<double> now = Launches(l);
                string what = "old: " + string.Join(" ", old) + "\nnow: " + string.Join(" ", now) + "\nload: " + loadUT;
                Assert.True(now.Take(2).Zip(old, (a, b) => Math.Abs(a - b)).Max() < 1.0, what);
                double window = 0.5 * (old[2] - old[1]);
                Assert.True(now[2] > loadUT && now[2] - now[1] < 1.2 * window && now[3] - now[2] < 1.2 * window, what);
                Assert.InRange(MostMoved(l.FurtherShip(1), uts, was), 0.0, 5.0);
            }
        }

        internal static Dictionary<int, Vector3d> GhostsAt(ReplayProbe probe, double ut)
            => probe.Flight(ut).Where(g => g.Placed).ToDictionary(g => g.Member, g => g.Pos);

        // How far the ghosts of the run launched first are from where `was` has them, from a tenth of the way on.
        internal static double MostMoved(LoopFlight now, List<double> uts, List<Dictionary<int, Vector3d>> was)
        {
            now.SetUnit(now.Unit.At(uts[0]));
            var probe = new ReplayProbe(now);
            double most = 0.0;
            for (int i = 0; i < uts.Count; i++)
            {
                Dictionary<int, Vector3d> at = GhostsAt(probe, uts[i]);
                Assert.Equal(was[i].Keys.OrderBy(x => x), at.Keys.OrderBy(x => x));
                foreach (KeyValuePair<int, Vector3d> ghost in was[i])
                    most = Math.Max(most, (at[ghost.Key] - ghost.Value).magnitude);
            }
            return most;
        }

        private static List<double> TimesOfTheFirstRun(LoopFlight l, out double loadUT)
        {
            List<double> launches = LaunchTable.First(l.Unit, 2).Select(x => x.UT).ToList();
            double lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT, from = loadUT = launches[0] + 0.1 * lasts;
            return Enumerable.Range(0, 60).Select(i => from + 5.0 + i * 0.9 * lasts / 60.0).Where(ut => ut < launches[1]).ToList();
        }

        // catches: a loop that ran at the update, whose launch times the new limits leave as they are, with the ship that is up
        // aimed anew, or whose next launches move.
        [Theory]
        [InlineData("jnsq:kerbin-bop-tylo-landing")]
        [InlineData("2.5x:kerbin-ground-laythe-tylo-stations")]
        [InlineData("jnsq:kerbin-ground-station-tilted")]
        [InlineData("2.5x:kerbin-ground-station")]
        [InlineData("2.5x:kerbin-orbit")]
        [InlineData("jnsq:kerbin-mun-landing")]
        public void ALoopsShipUnderWay_FliesOnAsItLeft(string name)
        {
            using (LoopWorld w = WorldOf(RescaledFlights.SystemOf(name)))
            {
                RescaledFlights.Make(w, name).PutInStore();
                LoopFlight l = LoopFlight.FromStore(w, name).Loop();
                List<double> fresh = LaunchTable.First(l.Unit, 4).Select(x => x.UT).ToList();
                l.Mission.LoopRules107FromUT = l.NowUT + 60.0 * Situations.YearSeconds;
                l.SetUnit(l.Build().Unit.At(l.NowUT));
                Assert.True(l.Unit.Limits.AreStock);
                List<double> uts = TimesOfTheFirstRun(l, out double loadUT);
                var probe = new ReplayProbe(l);
                List<Dictionary<int, Vector3d>> was = uts.Select(ut => GhostsAt(probe, ut)).ToList();

                l.Mission.LoopRules107FromUT = loadUT;
                l = l.Reload(loadUT);
                Assert.False(l.Unit.Limits.AreStock);
                Assert.All(LaunchesFrom(l.Unit, loadUT, 3).Zip(fresh.Skip(1), (a, b) => Math.Abs(a - b)), late => Assert.InRange(late, 0.0, 1.0));
                Assert.False(l.Unit.At(fresh[1]).Limits.AreStock);
                Assert.InRange(MostMoved(l, uts, was), 0.0, 1.0);
            }
        }

        // catches: a loop that meets a station at a moon, or turns with one, whose clock of before the update is read off today's
        // launches: the ship that is up jumps to a launch it never made. The launch it made is the one that clock gives before
        // any has left: once one is up, it is what today's launches would be taken for.
        [Theory]
        [InlineData("2.5x:minmus-station-mun-base", 0)]
        [InlineData("2.5x:eve-station-gilly-base", 0)]
        [InlineData("10x:minmus-station-kerbin-base", 1)]
        [InlineData("jnsq:mun-station-kerbin-landing", 1)]
        public void ALoopWhoseLaunchesTheLimitsMove_FinishesTheRunThatIsUp(string name, int launch)
        {
            using (LoopWorld w = WorldOf(RescaledFlights.SystemOf(name)))
            {
                LoopFlight l = ForgedFlights.Play(w, RescaledFlights.Make(w, name), false);
                double today = LaunchTable.First(l.Unit, launch + 1)[launch].UT;
                l.Mission.LoopRules107FromUT = l.NowUT + 600.0 * Situations.YearSeconds;
                l = l.Reload(l.NowUT);
                Assert.True(l.Unit.At(l.NowUT).Limits.AreStock);
                double leftUT = LaunchTable.First(l.Unit.At(l.NowUT), launch + 1)[launch].UT;
                Assert.True(Math.Abs(leftUT - today) > 1000.0, "the limits move no launch of this flight");

                double loadUT = leftUT + 0.1 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
                l.Mission.LoopRules107FromUT = loadUT;
                l = l.Reload(loadUT);
                for (int build = 0; build < 2; build++) // a rebuild finds the launches the build before it said
                {
                    Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit.At(loadUT), loadUT, out double stillLeftUT, out double overUT));
                    Assert.Equal(leftUT, stillLeftUT, 3);
                    Assert.True(l.Unit.At(loadUT).Limits.AreStock);
                    double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, loadUT);
                    Assert.True(nextUT >= overUT - 1.0, "the next one leaves " + (overUT - nextUT) + " s before the ship that is up has ended");
                    Assert.False(l.Unit.At(nextUT + 1.0).Limits.AreStock);
                    l.SetUnit(l.Build().Unit);
                }
            }
        }

        private static List<double> LaunchesFrom(in GhostPlaybackLogic.LoopUnit unit, double ut, int count)
        {
            var launches = new List<double>();
            for (; launches.Count < count; ut = launches[launches.Count - 1] + 1.0)
                launches.Add(GhostPlaybackLogic.NextLoopLaunchUT(unit, ut));
            return launches;
        }

        // catches: a loop with an interval of its own, shorter or longer than its flight, that skips or shifts a launch at the
        // update; one whose copies share one path that moves those which are up.
        [Theory]
        [InlineData("jnsq:kerbin-two-stations", 0.3, false)]
        [InlineData("jnsq:kerbin-two-stations", 0.3, true)]
        [InlineData("2.5x:kerbin-tilted-orbit-landing", 0.3, false)]
        [InlineData("jnsq:kerbin-tilted-orbit-landing", 0.3, false)]
        [InlineData("2.5x:kerbin-station-minmus-station-ground-and-back", 0.3, false)]
        [InlineData("jnsq:kerbin-bop-tylo-landing", 1.7, false)]
        [InlineData("jnsq:kerbin-bop-tylo-landing", 2.6, false)]
        [InlineData("jnsq:kerbin-two-stations", 1.7, false)]
        public void ALoopWithAnIntervalOfItsOwn_KeepsItsLaunchesAtTheUpdate(string name, double flights, bool from105)
        {
            using (LoopWorld w = WorldOf(RescaledFlights.SystemOf(name)))
            {
                RescaledFlights.Make(w, name).PutInStore();
                LoopFlight l = LoopFlight.FromStore(w, name);
                double lasts = l.Tree.Recordings.Values.Max(r => r.EndUT) - l.Tree.Recordings.Values.Min(r => r.StartUT);
                l = l.Loop(m =>
                {
                    m.LoopTimeUnit = LoopTimeUnit.Sec;
                    m.LoopIntervalSeconds = Math.Round(flights * lasts);
                });
                void Update(double ut)
                {
                    l.Mission.LoopRules107FromUT = ut;
                    if (from105)
                        l.Mission.LoopTrueWindowsFromUT = ut;
                }
                Update(l.NowUT + 60.0 * Situations.YearSeconds);
                GhostPlaybackLogic.LoopUnit old = l.Build().Unit.At(l.NowUT);
                Assert.True(old.Limits.AreStock);
                double loadUT = LaunchTable.First(old, 2)[1].UT + 0.1 * lasts;
                List<double> due = LaunchesFrom(old, loadUT, 5);

                Update(loadUT);
                l = l.Reload(loadUT);
                Assert.All(LaunchesFrom(l.Unit, loadUT, 5).Zip(due, (a, b) => Math.Abs(a - b)), late => Assert.InRange(late, 0.0, 1.0));
                Assert.True(l.Unit.At(loadUT).Limits.AreStock);
                Assert.Equal(GhostPlaybackLogic.OverlapsItself(old), l.Unit.At(due[4]).Limits.AreStock);
            }
        }

        // catches: a loop that forgets, at its second update, the launches it counts from its first, or aims the ship that is up anew.
        [Theory]
        [InlineData("jnsq:kerbin-two-stations", 0.3)]
        [InlineData("2.5x:kerbin-tilted-orbit-landing", 0.3)]
        [InlineData("2.5x:kerbin-station-minmus-station-ground-and-back", 0.3)]
        [InlineData("2.5x:kerbin-ground-station", 0.3)]
        [InlineData("jnsq:kerbin-mun-landing", 0.3)]
        [InlineData("2.5x:mun-station-kerbin-landing", 0.3)]
        [InlineData("jnsq:kerbin-ground-station-tilted", 0.3)]
        public void ALoopUpdatedTwice_KeepsItsLaunches(string name, double flights)
        {
            using (LoopWorld w = WorldOf(RescaledFlights.SystemOf(name)))
            {
                RescaledFlights.Make(w, name).PutInStore();
                LoopFlight l = LoopFlight.FromStore(w, name);
                double lasts = l.Tree.Recordings.Values.Max(r => r.EndUT) - l.Tree.Recordings.Values.Min(r => r.StartUT);
                l = l.Loop(m =>
                {
                    m.LoopTimeUnit = LoopTimeUnit.Sec;
                    m.LoopIntervalSeconds = Math.Round(flights * lasts);
                });
                l.Mission.LoopRules107FromUT = l.Mission.LoopTrueWindowsFromUT = l.NowUT + 60.0 * Situations.YearSeconds;
                double firstUT = LaunchTable.First(l.Build().Unit.At(l.NowUT), 2)[1].UT + 0.1 * lasts;
                l.Mission.LoopTrueWindowsFromUT = firstUT;
                l = l.Reload(firstUT, savedByThisBuild: false);
                double secondUT = LaunchesFrom(l.Unit, firstUT, 9)[8] + 0.1 * lasts;
                l = l.Reload(secondUT, savedByThisBuild: false);
                List<double> due = LaunchesFrom(l.Unit, secondUT, 5);
                l.Mission.LoopRules107FromUT = secondUT;
                l = l.Reload(secondUT, savedByThisBuild: false);
                Assert.All(LaunchesFrom(l.Unit, secondUT, 5).Zip(due, (a, b) => Math.Abs(a - b)), late => Assert.InRange(late, 0.0, 1.0));
                Assert.True(l.Unit.At(secondUT).Limits.AreStock);
            }
        }

        // catches: several ships that are taken over by their numbers, on a loop that leaves out its first laps from the update on, and
        // aimed anew on their way down.
        [Fact]
        public void ShipsTakenOverByTheirNumbers_KeepTheirLimits()
        {
            using (LoopWorld w = WorldOf("2.5x"))
            {
                FlightForge.Forge(w, ForgedFlights.FromUT, Stop.Orbit("Kerbin", 250e3, 12.0), Stop.Ground("Kerbin", 0.0, 40.0)).PutInStore();
                LoopFlight l = LoopFlight.FromStore(w, "laps").Loop(m => OneShipAtATimeTests.Every(m, 30.0));
                Assert.True(l.Unit.LapsLeftOutSeconds > 0.0);
                l.Mission.LoopRules107FromUT = l.NowUT + 60.0 * Situations.YearSeconds;
                GhostPlaybackLogic.LoopUnit old = l.Build().Unit.At(l.NowUT);
                double loadUT = LaunchTable.First(old, 6)[5].UT + 100.0;
                l.Mission.LoopRules107FromUT = loadUT;
                l = l.Reload(loadUT);
                Assert.True(l.Unit.LapsLeftOutSeconds > 0.0 && l.Unit.EarlierRun != null && GhostPlaybackLogic.OverlapsItself(old));
                Assert.True(l.Unit.Limits.AreStock);
            }
        }

        // catches: a window that none of the ships of a flight between planets flies after the update, and one of them aimed anew
        // while it is up.
        [Theory]
        [InlineData(0.1)]
        [InlineData(0.5)]
        public void EveryShipOfAFlightBetweenPlanets_KeepsItsLaunchesAtTheUpdate(double share)
        {
            const string name = "jnsq:kerbin-lindor-orbit";
            using (LoopWorld w = WorldOf("jnsq"))
            {
                RescaledFlights.Make(w, name).PutInStore();
                LoopFlight l = LoopFlight.FromStore(w, name).Loop();
                double lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT, far = l.NowUT + 600.0 * Situations.YearSeconds;
                l.Mission.LoopRules107FromUT = far;
                double loadUT = LaunchTable.First(l.Build().Unit.At(l.NowUT), 2)[1].UT + share * lasts;
                List<List<double>> Launches(LoopFlight f) => Enumerable.Range(0, f.Ships).Select(ship => LaunchesFrom(f.EveryShip[ship], loadUT, 2)).ToList();
                l.Mission.LoopRules107FromUT = far;
                l = l.Reload(loadUT);
                List<List<double>> due = Launches(l);
                Assert.Equal(7, due.Count);

                l.Mission.LoopRules107FromUT = loadUT;
                l = l.Reload(loadUT);
                List<List<double>> now = Launches(l);
                Assert.Equal(due.Count, now.Count);
                for (int ship = 0; ship < due.Count; ship++)
                {
                    Assert.All(now[ship].Zip(due[ship], (a, b) => Math.Abs(a - b)), late => Assert.InRange(late, 0.0, 1.0));
                    Assert.True(l.EveryShip[ship].At(loadUT).Limits.AreStock, "ship " + ship + " is aimed anew");
                    Assert.False(l.EveryShip[ship].At(now[ship][0]).Limits.AreStock);
                }
            }
        }
    }
}
