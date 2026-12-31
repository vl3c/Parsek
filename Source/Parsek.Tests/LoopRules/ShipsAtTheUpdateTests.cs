using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A ship that is under way when the player updates flies to its end (docs/parsek-missions-design.md 7.5a): whatever
    /// interval the loop has, from 1.0.5 and from 1.0.6, near one planet and between planets, aimed there or on the recorded timing. The flights are those of
    /// <see cref="MotherShipTests"/>, whose lander docks with its own ship again: the rules of 1.0.7 time each of them anew.
    /// </summary>
    [Collection("Sequential")]
    public class ShipsAtTheUpdateTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public ShipsAtTheUpdateTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
        }

        public void Dispose()
        {
            world.Dispose();
            ParsekFlight.LookRotationOverrideForTesting = null;
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // Longer in the moon's orbit than a hand-set interval: today's timing sends several ships at once too.
        private static Stop[] LongRoundTheMun(double stay) => new[]
        {
            Stop.Orbit("Kerbin", 100e3, 3), Stop.Orbit("Mun", 30e3, 3), Stop.Ground("Mun", waitSeconds: stay), Stop.Orbit("Mun", 30e3, 150),
        };

        // The lander waits higher up, and nothing lands: the time of launch hangs on no moon and no ground.
        private static Stop[] RoundKerbin(double stay) => new[]
        {
            Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3, 3), Stop.Orbit("Kerbin", 200e3, stay / 2205.0),
            Stop.Orbit("Kerbin", 100e3, 30),
        };

        // The lander waits higher up round Kerbin and docks again before the ship leaves for another planet.
        private static readonly Dictionary<string, Func<double, Stop[]>> DocksAtHome = new Dictionary<string, Func<double, Stop[]>>
        {
            ["Laythe"] = stay => new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3, 3), Stop.Orbit("Kerbin", 200e3, stay / 2205.0),
                Stop.Orbit("Kerbin", 100e3, 30), Stop.Orbit("Laythe", 60e3, 3) },
            ["Jool"] = stay => new[] { Stop.Orbit("Kerbin", 100e3, 3), Stop.Orbit("Kerbin", 200e3, stay / 2205.0),
                Stop.Orbit("Kerbin", 100e3, 30), Stop.Orbit("Jool", 2000e3, 3) },
        };

        // Its first wait is counted by the laps it flew since 1.0.7 (RetouchedFlights.LeaveTheFirstOrbitAtOnce): the timing of a tour changed for another reason too.
        private const string LapsAnew = "Duna and home, laps counted anew";
        private static Stop[] WaitsThenDunaAndHome(double stay) => new[]
        {
            Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3, 400), Stop.Orbit("Duna", 80e3, 3), Stop.Ground("Duna", waitSeconds: stay), Stop.Orbit("Duna", 80e3, 3),
            Stop.Ground("Kerbin"),
        };

        // The intervals: Auto, the one a mission is made with, and four set by hand, three of them as parts of the flight.
        private static readonly double[] Intervals = { 0.0, 10.0, 9000.0, 0.6, 0.15, 1.7 };

        /// <summary>The flight, whose lander closes in on its own ship and docks.</summary>
        private double Fly(string trip)
        {
            (Func<double, Stop[]> stops, int lander) = trip == "long round the Mun" ? (LongRoundTheMun, 2)
                : trip == "round Kerbin" ? (RoundKerbin, 2)
                : trip == LapsAnew ? (WaitsThenDunaAndHome, 3)
                : trip.StartsWith("home dock, ", StringComparison.Ordinal) ? (DocksAtHome[trip.Substring(11)], trip == "home dock, Jool" ? 1 : 2) : MotherShipTests.Trips[trip.Split(',')[0]];
            double stay = trip.StartsWith("Duna", StringComparison.Ordinal) || trip == "round Kerbin" ? 3600.0
                : MotherShip.StayToMeet(stops, lander, 3600.0, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops(stay));
            f.Name = trip;
            MotherShip.Meeting m = MotherShip.Part(f, stops(stay), lander, 0.9);
            LandingCompanionTests.CloseIn(world,
                f.Committed.Single(r => r.VesselPersistentId == MotherShip.LanderPid && r.TerminalStateValue == TerminalState.Docked),
                f.Committed.Single(r => r.RecordingId == f.WaitingRowId), m.DockUT - 300.0, m.DockUT);
            if (trip == LapsAnew)
                RetouchedFlights.LeaveTheFirstOrbitAtOnce(f);
            // A decoupler lets it go: an undock in a flight that begins in orbit may leave a station, and here does so
            // only where the flight goes from station to station.
            foreach (BranchPoint b in f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock && !trip.StartsWith("A ", StringComparison.Ordinal)))
            {
                b.Type = BranchPointType.JointBreak;
                b.SplitCause = "DECOUPLE";
            }
            f.PutInStore();
            return f.Tree.Recordings.Values.Max(r => r.EndUT) - f.Tree.Recordings.Values.Min(r => r.StartUT);
        }

        // Every ship of every row the flight has: the ships between planets fly on rows of their own.
        private static Func<double, List<double>> Ships(LoopFlight l)
        {
            List<LoopFlight> each = Enumerable.Range(1, l.Ships - 1).Select(l.FurtherShip).ToList();
            each.Insert(0, l);
            return ut => each.SelectMany(s => FirstPassLandingTests.ShipsAt(s, ut).Values).ToList();
        }

        // When each ship of a flight leaves, for the output of a failed test: seconds from `ut`.
        private static string Clocks(LoopFlight l, double ut) => string.Join("\n", Enumerable.Range(0, l.Ships).Select(s =>
        {
            GhostPlaybackLogic.LoopUnit u = l.EveryShip == null ? l.Unit : l.EveryShip[s];
            return string.Format(IC, "  ship {0}: first {1:F1}, every {2:F1}; run before: first {3:F1}, every {4:F1}, until {5:F1}", s, u.PhaseAnchorUT - ut, u.CadenceSeconds,
                u.EarlierRun?.Unit.PhaseAnchorUT - ut, u.EarlierRun?.Unit.CadenceSeconds, u.EarlierRun?.UntilUT - ut);
        }));

        private static LoopFlight At(LoopFlight l, double from105UT, double from106UT, double loadUT)
        {
            l.Mission.LoopTrueWindowsFromUT = from105UT;
            l.Mission.LoopRules107FromUT = from106UT;
            LoopFlight again = l.Reload(loadUT);
            Assert.True(again.Refusal == null, again.Refusal);
            return again;
        }

        /// <summary>The loop as the version before the update flew it. 1.0.5 is asked by its own rules, not through a
        /// hand-over: one that is left out would be left out here as well, and the loop compared with itself.</summary>
        private static LoopFlight AsItWas(LoopFlight l, bool from105, double onUT, double never)
        {
            LoopFlight old = At(l, onUT, never, onUT);
            if (!from105)
                return old;
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(old.Mission, old.Trees, old.Committed, 30.0,
                old.World.Bodies, old.Mode, old.Faithful, out GhostPlaybackLogic.LoopUnit unit));
            LoopFlight alone = LoopFlight.FromStore(l.World, l.Name).OnRecordedTiming(l.Faithful);
            alone.SetUnit(unit);
            return alone;
        }

        // catches: a loop with a hand-set interval that lost every ship at the first load after the update: one shorter than its
        // flight whose new timing sends several at once too, and one of any length that comes from 1.0.5, where no rule of
        // 1.0.6 times it.
        [Theory]
        [InlineData("long round the Mun", true, true)]
        [InlineData("long round the Mun", false, true)]
        [InlineData("Mun", true, true)]
        [InlineData("Mun", false, true)]
        [InlineData("Mun and home", true, true)]
        [InlineData("Mun and home", false, true)]
        [InlineData("Minmus", true, true)]
        [InlineData("Minmus", false, true)]
        [InlineData("round Kerbin", true, false)]
        [InlineData("round Kerbin", false, false)]
        [InlineData("Duna", true, false)]
        [InlineData("Duna", false, false)]
        [InlineData("Duna, recorded timing", true, true)]
        [InlineData("Duna, recorded timing", false, true)]
        [InlineData("Laythe", true, false)]
        [InlineData("Laythe", false, true)]
        [InlineData("A Mun B", true, true)]
        [InlineData("A Mun B", false, true)]
        public void EveryShipUnderWay_FliesToItsEnd(string trip, bool from105, bool severalAtOnce)
        {
            double lasts = Fly(trip);
            var wrong = new List<string>();
            bool several = false;
            foreach (double interval in Intervals)
                foreach (double share in trip == "Laythe" ? new[] { 0.4 } : new[] { 0.4, 0.85 }) // its launches take a search
                {
                    double every = interval > 0.0 && interval < 5.0 ? interval * lasts : interval;
                    LoopFlight l = LoopFlight.FromStore(world, trip).OnRecordedTiming(trip.EndsWith("recorded timing", StringComparison.Ordinal)).Loop(m =>
                    {
                        if (every > 0.0)
                            OneShipAtATimeTests.Every(m, every);
                    });
                    Assert.True(l.Refusal == null, l.Refusal);
                    double onUT = l.Mission.LoopAnchorUT;
                    LoopFlight old = AsItWas(l, from105, onUT, 1e12);
                    double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, onUT + 3.0 * lasts) + share * lasts;
                    Func<double, List<double>> before = Ships(old);
                    LoopFlight now = At(l, from105 ? loadUT : onUT, loadUT, loadUT);
                    Func<double, List<double>> after = Ships(now);
                    List<double> under = before(loadUT - 1.0);
                    several |= under.Count > 1;
                    string row = string.Format(IC, "every {0:F0} s, load {1} of a flight after a launch: {2} ships, now {3}, together before {4}, now {5}",
                        every, share, under.Count, after(loadUT + 1.0).Count, GhostPlaybackLogic.OverlapsItself(old.Unit.At(loadUT)), GhostPlaybackLogic.OverlapsItself(now.Unit));
                    output.WriteLine(row);
                    Assert.True(under.Count > 0, row);
                    for (double dt = 1.0; dt < lasts; dt += lasts / 23.0)
                    {
                        List<double> was = before(loadUT + dt).Where(p => under.Exists(u => Math.Abs(u + 1.0 + dt - p) < 1.0)).ToList(), are = after(loadUT + dt);
                        if (was.Exists(p => !are.Exists(q => Math.Abs(p - q) < 1.0)))
                        {
                            wrong.Add(string.Format(IC, "{0}: {1:F0} s after the load [{2}] are [{3}]", row, dt,
                                string.Join(", ", was.Select(p => p.ToString("F0", IC))), string.Join(", ", are.Select(p => p.ToString("F0", IC)))));
                            break;
                        }
                    }
                }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
            Assert.Equal(severalAtOnce, several);
        }

        // While the real lander is in orbit there, 1.0.6 took it for a station and aimed the flight at the other planet alone, not there and
        // back.
        // catches: the recorded flight's ship or the second one gone at the update (todo LOOP-TOUR-HAND-OVER-DROPS-COPIES), or
        // the run of a tour that never flew drawn instead; and a loop that goes on with one ship.
        [Theory]
        [InlineData("Duna and home", 0.05, 2)]
        [InlineData("Duna and home", 0.4, 1)]
        [InlineData("Duna and home", 0.85, 2)]
        [InlineData("Duna and home", 0.99, 2)]
        [InlineData(LapsAnew, 0.05, 2)]
        [InlineData(LapsAnew, 0.4, 1)]
        [InlineData(LapsAnew, 0.85, 2)]
        [InlineData(LapsAnew, 0.99, 2)]
        public void AFlightThereAndBack_ThatWaitedForItsOwnLander_FliesItsRunToTheEnd_AndThenAShipInEveryWindow(string trip, double share, int underWay)
        {
            double lasts = Fly(trip);
            Recording own = RecordingStore.CommittedRecordings.Single(r => r.VesselPersistentId == MotherShip.LanderPid && r.TerminalStateValue == TerminalState.Docked);
            world.AddStation(own.VesselPersistentId, own.RecordedVesselGuid, own.VesselName, RecordingStore.CommittedRecordings.Where(r => r.VesselPersistentId != MotherShip.LanderPid)
                .SelectMany(r => r.OrbitSegments).Last(o => o.bodyName == "Duna" && o.startUT < own.EndUT && o.endUT > own.EndUT - 600.0));
            LoopFlight l = LoopFlight.FromStore(world, trip).Loop(m => OneShipAtATimeTests.Every(m, LoopTiming.UntouchedLoopIntervalSentinel));
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Equal(2, l.Ships);
            double onUT = l.Mission.LoopAnchorUT;
            // The loop before the update knows its second ship by the run that one has when the update comes.
            LoopFlight old = Enumerable.Range(0, 8).Select(i => AsItWas(l, false, onUT, onUT + (12.0 + 0.125 * i) * lasts))
                .First(before106 => Enumerable.Range(0, before106.Ships).All(ship => before106.EveryShip[ship].EarlierRun != null));
            Assert.NotNull(old.Unit.EarlierRun.Unit.ReaimPlan);
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, onUT + 3.0 * lasts) + share * lasts;

            LoopFlight now = At(l, onUT, loadUT, loadUT);
            Func<double, List<double>> before = Ships(old), after = Ships(now);
            Assert.Equal(underWay, before(loadUT).Count);
            for (double dt = 1.0; dt < 2.0 * lasts; dt += lasts / 97.0)
                foreach (double was in before(loadUT + dt).Where(s => s > dt))
                    Assert.True(after(loadUT + dt).Exists(s => Math.Abs(s - was) < 1.0), $"at {dt:F0} s the ship {was:F0} s into its flight is gone");
            // No ship has to leave again before the run it finishes is over.
            for (int ship = 0; ship < now.Ships; ship++)
                if (now.EveryShip[ship].EarlierRun != null)
                    Assert.True(now.Unit.RelaunchSchedule.FlightOfSeveralShips.LaunchUTOf(ship) >= now.EveryShip[ship].EarlierRun.UntilUT - 1.0, Clocks(now, loadUT));
            Assert.Equal(2, Enumerable.Range(0, 60).Max(i => after(loadUT + (1.0 + i / 20.0) * lasts).Count));
        }

        private ForgedFlight ForgeWaitThenJool() => ForgeAWait("waits, then Jool", Stop.Orbit("Jool", 2000e3, 2));

        private ForgedFlight ForgeAWait(string name, params Stop[] then)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, new[] { Stop.Orbit("Kerbin", 100e3, 400) }.Concat(then).ToArray());
            f.Name = name;
            RetouchedFlights.LeaveTheFirstOrbitAtOnce(f);
            f.PutInStore();
            return f;
        }

        // catches: three ships on their way to Jool, of which two were gone at the first load after the update, because a lap
        // counted a millisecond longer moved every launch by a third of a second; and a loop that keeps the old lap, and with it
        // the jump, for all launches after them (owner 2026-12-23 21:04: new timing counts from the next launch).
        // Also catches: a window with no ship or with two, as the recorded flight's ship took the one before its own next (todo
        // LOOP-SHIPS-UNDER-WAY-GONE-AT-THE-UPDATE). `into`: how far that ship is into its flight at the load, over 1 = past it.
        [Theory]
        [InlineData(false, 0.05)]
        [InlineData(false, 0.2)]
        [InlineData(false, 0.4)]
        [InlineData(false, 0.6)]
        [InlineData(false, 0.8)]
        [InlineData(false, 1.0)]
        [InlineData(true, 0.05)]
        public void EveryShipBetweenPlanets_FliesToItsEnd_AndTheNextOnesCountTheirLapsAsFlown(bool andHome, double into)
        {
            ForgedFlight f = andHome ? ForgeAWait("waits, then Duna and home", Stop.Orbit("Duna", 80e3, 3), Stop.Orbit("Kerbin", 100e3, 2))
                : ForgeWaitThenJool();
            double lasts = f.Tree.Recordings.Values.Max(r => r.EndUT) - f.Tree.Recordings.Values.Min(r => r.StartUT);

            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            double onUT = l.Mission.LoopAnchorUT;
            // The launches of a flight there and back are searched one by one, and here all of them up to the update: a date the
            // others give as "never" would take thousands of years of them.
            double neverUT = onUT + 12.0 * lasts;
            LoopFlight today = At(l, onUT, onUT, onUT);
            // The loop before the update knows the further ships by the runs they have when it comes, so it is asked for them
            // soon after a launch, when as many as ever are under way.
            if (!andHome)
                neverUT = GhostPlaybackLogic.NextLoopLaunchUT(today.Unit, neverUT) + 0.01 * lasts;
            LoopFlight old = AsItWas(l, false, onUT, neverUT);
            Assert.Equal(andHome, old.Unit.RelaunchSchedule?.FlightOfSeveralShips != null);
            // Soon after a launch: the ship before that one is still under way, and to Duna and back only for the last part of it.
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, onUT + 3.0 * lasts) + into * lasts;
            Assert.True(loadUT + 3.0 * lasts < neverUT, "the update comes too early");
            // Switched on today its laps are counted on the orbit it stayed on, so it launches at another moment. It leaves for
            // the other planet at the same one: a ship past its wait is at the same place either way.
            Assert.InRange(Math.Abs(GhostPlaybackLogic.NextLoopLaunchUT(today.Unit, onUT) - GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, onUT)), 0.05, 2.0);

            LoopFlight now = SameShipsAfterTheUpdate(l, old, onUT, loadUT, lasts);
            // The later ones leave by the new lap: they launch at another moment, and are at the same place once their wait is over.
            double afterUT = loadUT + 2.0 * lasts;
            Assert.InRange(Math.Abs(GhostPlaybackLogic.NextLoopLaunchUT(now.Unit, afterUT) - GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, afterUT)), 0.05, 2.0);
        }

        // Updated at loadUT, the loop has at every moment of the next two flights the ships it would have had without.
        // `off`: by how much a ship that leaves after it may stand elsewhere.
        private LoopFlight SameShipsAfterTheUpdate(LoopFlight l, LoopFlight old, double onUT, double loadUT, double lasts, double off = 2.0)
        {
            Func<double, List<double>> before = Ships(old);
            LoopFlight now = At(l, onUT, loadUT, loadUT);
            Func<double, List<double>> after = Ships(now);
            List<double> under = before(loadUT);
            Assert.True(under.Count > 1, under.Count + " ships");
            output.WriteLine("before:\n" + Clocks(old, loadUT) + "\nafter:\n" + Clocks(now, loadUT));
            for (double dt = 1.0; dt < 2.0 * lasts; dt += lasts / 23.0)
            {
                List<double> was = before(loadUT + dt), are = after(loadUT + dt);
                was.Sort();
                are.Sort();
                // A ship under way stays where it was to the millisecond; each later window has its one ship too, a moment off.
                bool Left(double p) => under.Exists(u => Math.Abs(u + dt - p) < 1e-3);
                Assert.True(was.Count == are.Count && !was.Where((p, i) => Math.Abs(p - are[i]) > (Left(p) ? 0.001 : off)).Any(), string.Format(IC,
                    "{0:F0} s after the load [{1}] are [{2}]", dt, string.Join(", ", was.Select(p => p.ToString("F1", IC))), string.Join(", ", are.Select(p => p.ToString("F1", IC)))));
            }
            return now;
        }

        // catches: a window that is lost because the update comes between its even step and the launch on its own path, which can
        // be days apart: the ship that was to fly it, the recorded flight's (0) or a further one, waited for its next window.
        // Also one flown twice because its ship has just left, and the same where the path leaves before the even step.
        [Theory]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, false)]
        public void AnUpdateAroundALaunchBetweenPlanets_KeepsThatLaunch(int ship, bool leavesAfterItsEvenStep)
        {
            ForgedFlight f = ForgeWaitThenJool();
            double lasts = f.Tree.Recordings.Values.Max(r => r.EndUT) - f.Tree.Recordings.Values.Min(r => r.StartUT);
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            double onUT = l.Mission.LoopAnchorUT, neverUT = onUT + 200.0 * lasts;
            GhostPlaybackLogic.LoopUnit today = At(l, onUT, onUT, onUT).Unit;
            // The loop before the update knows a ship by the run it has when the update comes, so it is asked for one that finds
            // all four under way: the flight lasts three to four windows.
            LoopFlight old;
            int tries = 0;
            do
            {
                neverUT = GhostPlaybackLogic.NextLoopLaunchUT(today, neverUT) + 0.01 * lasts;
                old = AsItWas(l, false, onUT, neverUT);
                Assert.Equal(4, old.Ships);
            }
            while (Enumerable.Range(0, 4).Any(s => old.EveryShip[s].EarlierRun == null) && ++tries < 40);
            Assert.True(tries < 40, "never four ships under way");
            GhostPlaybackLogic.LoopUnit u = old.EveryShip[ship].EarlierRun.Unit;
            double Late(long n) => u.Launches.LaunchUT(n) - (u.PhaseAnchorUT + n * u.CadenceSeconds);
            long launch = Enumerable.Range(0, 1000).Select(n => (long)n).SkipWhile(n => u.Launches.LaunchUT(n) < onUT + 3.0 * lasts)
                .TakeWhile(n => u.Launches.LaunchUT(n) < neverUT - 3.0 * lasts).Where(n => leavesAfterItsEvenStep ? Late(n) > 7200.0 : Late(n) < -7200.0)
                .DefaultIfEmpty(-1).First();
            Assert.True(launch >= 0, "no such launch: " + string.Join(", ", Enumerable.Range(0, 12).Select(n => Late(n).ToString("F0", IC))));
            double leavesUT = u.Launches.LaunchUT(launch);
            output.WriteLine(string.Format(IC, "launch {0} leaves {1:F0} s after its even step", launch, Late(launch)));
            foreach (double loadUT in new[] { leavesUT - 3600.0, leavesUT + 3600.0 })
                // The first launch after the update keeps a day clear of it, so its path may be a few steps from the other.
                SameShipsAfterTheUpdate(l, old, onUT, loadUT, lasts, 65000.0);
        }

        // catches: a loop that lost all but one of its ships at the update (todo LOOP-SHIPS-UNDER-WAY-GONE-AT-THE-UPDATE). 1.0.6
        // read the flight's own lander as a station at the start and kept the launch to the recorded hour; the rules of 1.0.7 do
        // not, so every launch moves by hours, and each ship first ends the run it had.
        [Theory]
        [InlineData("Laythe", 3)]
        [InlineData("Jool", 3)]
        public void AFlightThatDocksWithItsOwnShipAtHome_KeepsItsFurtherShipsAtTheUpdate(string to, int before)
        {
            double lasts = Fly("home dock, " + to);
            LoopFlight l = LoopFlight.FromStore(world, "home dock, " + to).Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            double onUT = l.Mission.LoopAnchorUT;
            LoopFlight today = At(l, onUT, onUT, onUT), old = AsItWas(l, false, onUT, 1e12);
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, onUT + 3.0 * lasts) + 0.4 * lasts;
            Assert.InRange(Math.Abs(GhostPlaybackLogic.NextLoopLaunchUT(today.Unit, onUT) - GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, onUT)), 3600.0, 21600.0);

            Func<double, List<double>> were = Ships(old), are = Ships(At(l, onUT, loadUT, loadUT));
            List<double> under = were(loadUT - 1.0);
            Assert.Equal(before, under.Count);
            for (double dt = 1.0; dt < lasts; dt += lasts / 23.0)
            {
                List<double> now = are(loadUT + dt);
                foreach (double p in were(loadUT + dt).Where(p => under.Exists(u => Math.Abs(u + 1.0 + dt - p) < 1.0)))
                    Assert.True(now.Exists(q => Math.Abs(p - q) < 1.0), string.Format(IC, "{0:F0} s after the load the ship at {1:F0} is gone: [{2}]",
                        dt, p, string.Join(", ", now.Select(q => q.ToString("F0", IC)))));
            }
        }

        // catches: a loop that launches as it always did and is handed over all the same: it would wait for a run to end, and
        // skip the launch it has while that one flies.
        [Theory]
        [InlineData(0.15, true)]
        [InlineData(0.15, false)]
        [InlineData(0.6, true)]
        [InlineData(0.6, false)]
        [InlineData(1.7, true)]
        [InlineData(1.7, false)]
        public void AFlightWhoseLaunchesDoNotChange_IsNotHandedOver(double interval, bool from105)
        {
            FlightForge.Forge(world, ForgedFlights.FromUT, new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3, 20) }).PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, "round Kerbin alone");
            double lasts = l.Tree.Recordings.Values.Max(r => r.EndUT) - l.Tree.Recordings.Values.Min(r => r.StartUT);
            l.Loop(m => OneShipAtATimeTests.Every(m, interval * lasts));
            double onUT = l.Mission.LoopAnchorUT;
            LoopFlight old = AsItWas(l, from105, onUT, 1e12);
            double loadUT = GhostPlaybackLogic.NextLoopLaunchUT(old.Unit, onUT + 3.0 * lasts) + 0.4 * lasts;
            LoopFlight now = At(l, from105 ? loadUT : onUT, loadUT, loadUT);
            Assert.Equal(interval < 0.5, GhostPlaybackLogic.OverlapsItself(old.Unit));
            Assert.Null(now.Unit.EarlierRun);
            for (double dt = 0.0; dt < 3.0 * lasts; dt += lasts / 7.0)
            {
                SortedDictionary<long, double> were = FirstPassLandingTests.ShipsAt(old, loadUT + dt);
                Assert.Equal(were, FirstPassLandingTests.ShipsAt(now, loadUT + dt));
                Assert.True(dt > 0.0 || were.Count > 0);
            }
        }
    }
}
