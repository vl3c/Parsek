using System;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    // A station pushed by up to 5 m/s (docs/dev/route-and-loop-rules.md, "When a station counts as moved"), on whole computed flights.
    [Collection("Sequential")]
    public class PushedStationTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private LoopWorld world;

        public PushedStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // Every station the flight meets is pushed once its recordings are over.
        // The stations' orbits before Pushed burned them, by vessel id.
        private readonly Dictionary<uint, OrbitSegment> beforeThePush = new Dictionary<uint, OrbitSegment>();

        private LoopFlight Pushed(string name, bool route, double metersPerSecond, bool across)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            foreach (uint pid in world.StationPids.ToList())
            {
                if (world.StationOnSurface(pid))
                    continue;
                beforeThePush[pid] = world.StationOrbit(pid);
                double most = Math.Sign(metersPerSecond) * Most(pid, Math.Abs(metersPerSecond));
                world.BurnStation(pid, f.NowUT, across ? 0.0 : most, 0.0, across ? most : 0.0);
            }
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            return f;
        }

        private double Most(uint pid, double metersPerSecond)
        {
            OrbitSegment o = world.StationOrbit(pid);
            return Math.Min(metersPerSecond, metersPerSecond / 5.0 * 0.05 * Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis));
        }

        // The second ship is on its way, `part` of its flight done, or with more than 1 that many seconds of it.
        private double OnItsWay(LoopFlight f, double part) => OnItsWay(f, part, out _);

        private double OnItsWay(LoopFlight f, double part, out double takes)
        {
            Assert.True(f.Refusal == null, f.Refusal);
            LaunchTable.Launch second = LaunchTable.First(f.Unit, 2)[1];
            takes = f.Unit.RelaunchSchedule != null && f.Unit.RelaunchSchedule.TryGetLaunchTiming(second.Cycle, out LaunchTimingEntry timing)
                ? timing.EffectiveSpanSeconds : f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            return LookAt(f, second.UT + (part > 1.0 ? part : part * takes));
        }

        private double LookAt(LoopFlight f, double now)
        {
            world.ClockUT = now;
            if (f.Route != null && f.Unit.RelaunchSchedule is MissionRelaunchSchedule ladder && ladder.IsStationLadder
                && ladder.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch last))
            {
                f.Route.LastObservedLoopCycleIndex = last.Cycle - 1;
                RouteOrchestrator.RecordLadderBase(f.Route, ladder, now);
            }
            Build(f, now);
            return now;
        }

        internal static void Build(LoopFlight f, double now)
        {
            if (f.Route != null)
                f.Mission = RouteBackingMission.BuildMission(f.Route, now);
            f.BuildAgain(now);
        }

        internal static Dictionary<int, Vector3d> ShipsDrawn(LoopFlight f, double now)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(now));
            var drawn = new Dictionary<int, Vector3d>();
            foreach (ProbeGhost g in new ReplayProbe(f).Flight(now).Where(g => g.Placed && !drawn.ContainsKey(g.Member)))
                drawn[g.Member] = g.Pos;
            f.SetUnit(built);
            return drawn;
        }

        private static void AssertSamePlace(Dictionary<int, Vector3d> was, Dictionary<int, Vector3d> now, double within)
        {
            Assert.NotEmpty(was);
            Assert.Equal(was.Keys.OrderBy(k => k), now.Keys.OrderBy(k => k));
            foreach (KeyValuePair<int, Vector3d> ship in was)
                Assert.InRange((now[ship.Key] - ship.Value).magnitude, 0.0, within);
        }

        private void PushAll(double at, double metersPerSecond)
        {
            foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                world.BurnStation(pid, at, Most(pid, metersPerSecond), 0.0, 0.0);
        }

        // catches: a ship that is somewhere else, or gone, the moment the player docks with its station and pushes it: its launches,
        // how it is aimed at a moon or the coast to its dock are others by the new orbit.
        [Theory]
        [InlineData("kerbin-ground-mun-station", false, 0.85)]
        [InlineData("kerbin-ground-mun-station", true, 0.5)]
        [InlineData("kerbin-ground-station", false, 0.5)]
        [InlineData("kerbin-ground-station", true, 0.15)]
        [InlineData("kerbin-ground-synchronous-station", true, 0.5)]
        [InlineData("mun-minmus-stations-and-home", false, 0.5)]
        [InlineData("mun-minmus-stations-and-home", true, 0.85)]
        [InlineData("kerbin-ground-duna-station", true, 0.5)]
        [InlineData("kerbin-ground-duna-station", false, 0.15)]
        [InlineData("kerbin-ground-mun-station-base-station-kerbin-station", true, 0.5)]
        [InlineData("kerbin-ground-minmus-station-base", true, 0.5)]
        [InlineData("kerbin-ground-station-mun-station", false, 0.5)]
        [InlineData("kerbin-ground-station-mun-station", false, 0.85)]
        [InlineData("kerbin-ground-synchronous-station", false, 0.5)]
        [InlineData("kerbin-two-stations", false, 0.5)]
        [InlineData("kerbin-two-stations-base", false, 0.5)]
        [InlineData("kerbin-ground-two-stations-base", false, 0.85)]
        [InlineData("kerbin-two-stations-ground-station", false, 0.5)]
        [InlineData("kerbin-two-stations-ground-station", false, 0.85)]
        [InlineData("kerbin-ground-station-ground-station", false, 0.6)]
        [InlineData("kerbin-ground-two-stations", false, 0.3)]
        [InlineData("kerbin-ground-two-stations", false, 0.5)]
        [InlineData("kerbin-ground-two-stations", false, 0.85)]
        [InlineData("kerbin-ground-two-stations-back", false, 0.3)]
        [InlineData("kerbin-ground-two-stations-back", false, 0.5)]
        [InlineData("kerbin-ground-two-stations-back", false, 0.85)]
        // Climbing, just after an undock, round the Sun, waiting for days at the edge of Duna's reach, and with its orbit about to end in a wait.
        [InlineData("kerbin-ground-duna-station-base", true, 130.0)]
        [InlineData("kerbin-ground-station-duna-station-base", true, 189.5)]
        [InlineData("kerbin-ground-duna-station-base", true, 3890232.0)]
        [InlineData("kerbin-ground-duna-station-base", true, 5557473.0)]
        [InlineData("kerbin-ground-two-stations-base", true, 0.8)]
        // In its last minutes before a dock, and soon after a launch that its pushed station moves by hours.
        [InlineData("kerbin-ground-station", true, 0.9)]
        [InlineData("minmus-base-duna-station", true, 220.0)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", false, 0.3)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", false, 0.3)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", false, 0.75)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", false, 0.75)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", true, 0.95)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", true, 0.95)]
        public void AShipOnItsWay_FliesOnWhenItsStationsArePushed(string name, bool route, double part)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            double now = OnItsWay(f, part);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now);
            PushAll(now, 5.0);
            Build(f, now);
            AssertSamePlace(was, ShipsDrawn(f, now), 5.0);
        }

        // catches: a ship that keeps its place at the push and jumps later in the same run: it leaves the pushed station beside it
        // although it docked with a ghost where the station was, or on a path that begins where the station was.
        [Theory]
        [InlineData("kerbin-ground-mun-station", false, 0.6)]
        [InlineData("kerbin-orbit-long-wait-station", false, 0.6)]
        [InlineData("kerbin-station-mun-ground-same-station", false, 0.3)]
        [InlineData("kerbin-three-stations", false, 0.3)]
        [InlineData("kerbin-ground-two-stations", true, 0.3)]
        [InlineData("duna-station-ike-station-kerbin-station", false, 0.6)]
        [InlineData("kerbin-ground-sun-station", false, 0.3)]
        [InlineData("kerbin-minmus-base-duna-station", false, 0.6)]
        [InlineData("kerbin-ground-jool-station-eeloo-station", true, 0.6)]
        // Docked at its first stop near home, at its second, and on the way between the two.
        [InlineData("kerbin-station-minmus-station-duna-orbit", false, 0.05)]
        [InlineData("kerbin-two-stations-duna-station", true, 0.001)]
        [InlineData("kerbin-two-stations-duna-station", true, 0.02)]
        // On its way to the first of two stations round one moon, and docked there.
        [InlineData("kerbin-two-mun-stations", false, 0.3)]
        [InlineData("kerbin-two-mun-stations", true, 0.8)]
        [InlineData("kerbin-minmus-ground-station", true, 0.6)]
        // In the low orbit on its way home, where it waits for the last station.
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin-station", true, 0.8)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", false, 0.3)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", false, 0.3)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", false, 0.75)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", false, 0.75)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", true, 0.6)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", true, 0.6)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", true, 0.82)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", true, 0.82)]
        public void AShipOnItsWay_DoesNotJumpUpToTheEndOfItsRun(string name, bool route, double part)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, LaunchTable.First(f.Unit, 2)[1].UT + 1.0, out double leftUT, out double endUT));
            double now = LookAt(f, leftUT + part * (endUT - leftUT));
            // A scene has drawn the ship up to here.
            new ShipJumps(f, now - 30.0, now - 0.1);
            PushAll(now, 5.0);
            Build(f, now);
            var jumps = new ShipJumps(f, now, endUT - 2.0);
            output.WriteLine(jumps.Where);
            Assert.True(jumps.Meters < 100.0, jumps.Where);
        }

        // catches: a ship pushed off its path while its recorded time stands in orbit, that is put on the new path when the wait ends
        // and not on the way there: on one orbit nothing but the ship's own speed tells.
        [Theory]
        [InlineData("kerbin-ground-two-stations-base", false, 17400.0)]
        [InlineData("kerbin-ground-two-stations-base", true, 6863.0)]
        [InlineData("kerbin-ground-duna-station-base", true, 5557473.0)]
        public void AShipPushedDuringAWait_DoesNotJumpWhenTheWaitEnds(string name, bool route, double afterLaunchSeconds)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            double now = OnItsWay(f, afterLaunchSeconds);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now);
            double alone = MostUnevenAtTheEndOfTheWait(f, now);
            PushAll(now, 5.0);
            Build(f, now);
            AssertSamePlace(was, ShipsDrawn(f, now), 5.0);
            Assert.InRange(MostUnevenAtTheEndOfTheWait(f, now), 0.0, alone + 20.0);
        }

        // By how many metres a ship's steps differ from one quarter of a second to the next, around the end of the wait it is in at now.
        private static double MostUnevenAtTheEndOfTheWait(LoopFlight f, double now)
        {
            GhostPlaybackLogic.LoopUnit unit = f.Unit.At(now);
            double Recorded(double ut) => GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double at, out _) ? at : double.NaN;
            double stands = Recorded(now), from = now, to = now;
            Assert.Equal(stands, Recorded(now + 5.0), 3);
            for (double step = 10.0; Recorded(to) - stands < 1e-3; step *= 2.0)
                to = (from = to) + step;
            while (to - from > 1e-3)
            {
                double middle = 0.5 * (from + to);
                if (Recorded(middle) - stands < 1e-3)
                    from = middle;
                else
                    to = middle;
            }
            const double look = 0.25;
            double most = 0.0;
            for (double ut = to - 2.0; ut < to + 10.0; ut += look)
            {
                Dictionary<int, Vector3d> a = ShipsDrawn(f, ut), b = ShipsDrawn(f, ut + look), c = ShipsDrawn(f, ut + 2.0 * look);
                foreach (int ship in a.Keys.Where(k => b.ContainsKey(k) && c.ContainsKey(k)))
                    most = Math.Max(most, (a[ship] - 2.0 * b[ship] + c[ship]).magnitude);
            }
            return most;
        }

        // catches: a dock that the check for a missed one never finds again (the station a flight starts docked at has no dock moment):
        // every look at the loop then finishes the run under way, and searches the launches after it anew.
        [Theory]
        [InlineData("kerbin-three-stations")]
        [InlineData("kerbin-station-mun-ground-same-station")]
        [InlineData("mun-minmus-stations-and-home")]
        [InlineData("kerbin-ground-two-stations")]
        public void ALoopWhoseStationsAreLeftAlone_ChangesNothingWhenItIsBuiltAgain(string name)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            double now = OnItsWay(f, 0.3);
            double[] launches = LaunchTable.First(f.Unit, 4).Select(l => l.UT).ToArray();
            Build(f, now + 10.0);
            Assert.Null(f.Unit.EarlierRun);
            Assert.Equal(launches, LaunchTable.First(f.Unit, 4).Select(l => l.UT).ToArray());
        }

        // catches: a load that has forgotten by which orbits of its stations the ship on its way was timed, so it is drawn somewhere
        // else, or not at all, and the next launches come at other times.
        [Theory]
        [InlineData("kerbin-ground-mun-station", false)]
        [InlineData("kerbin-ground-mun-station", true)]
        [InlineData("kerbin-ground-station", true)]
        [InlineData("kerbin-tilted-orbit-mun-station", false)]
        [InlineData("mun-minmus-stations-and-home", false)]
        [InlineData("mun-minmus-stations-and-home", true)]
        [InlineData("kerbin-ground-minmus-station-base", true)]
        [InlineData("kerbin-ground-synchronous-station", true)]
        [InlineData("kerbin-two-stations-base", false)]
        [InlineData("kerbin-ground-duna-station", true)]
        [InlineData("kerbin-two-mun-stations", false)]
        [InlineData("kerbin-two-mun-stations", true)]
        [InlineData("kerbin-two-minmus-stations", true)]
        [InlineData("mun-station-mun-station-kerbin-station", true)]
        [InlineData("kerbin-mun-station-duna-orbit", false)]
        [InlineData("kerbin-minmus-station-duna-orbit", false)]
        [InlineData("kerbin-two-stations-duna-station", true)]
        // Several ships of one tour under way.
        [InlineData("kerbin-duna-station-and-back", false)]
        [InlineData("kerbin-station-duna-ground-kerbin-second-station", false)]
        // Past a dock with a station that had left its place: the ship is beside where that was.
        [InlineData("kerbin-two-mun-stations-kerbin-station", false)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin-station", false)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin-station", true)]
        // Pushed, that last station goes round so nearly as the ship does in its low orbit that no ship would wait there for it.
        [InlineData(HomeBesideAStation, false)]
        [InlineData(HomeBesideAStation, true)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", false)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", false)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", true)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", true)]
        public void ASaveOnTheWay_KeepsTheShipAndTheNextLaunches(string name, bool route)
        {
            LoopFlight f = name == HomeBesideAStation
                ? ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 100e3),
                    Stop.Station("M", "Mun", 30e3), Stop.Station("O", "Mun", 60e3), Stop.Orbit("Kerbin", 195e3, 1.5), Stop.Station("K", "Kerbin", 200e3)), route)
                : ForgedFlights.Play(world, name, route);
            double pushed = OnItsWay(f, 0.35, out double takes);
            PushAll(pushed, 5.0);
            Build(f, pushed + 1.0);
            double saved = world.ClockUT = pushed + 0.15 * takes;
            Build(f, saved);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, saved);
            List<LaunchTable.Launch> due = LaunchTable.First(f.Unit, 3, saved);

            LoopFlight after = f.Reload(saved, routeTicked: true);
            Assert.True(after.Refusal == null, after.Refusal);
            // The first look of a scene, then the one after it.
            AssertSamePlace(was, ShipsDrawn(after, saved), 1.0);
            Build(after, saved + 1.0);
            AssertSamePlace(was, ShipsDrawn(after, saved), 1.0);
            foreach ((LaunchTable.Launch kept, LaunchTable.Launch found) in due.Zip(LaunchTable.First(after.Unit, 3, saved), (a, b) => (a, b)))
                Assert.InRange(Math.Abs(found.UT - kept.UT), 0.0, 1.0);
        }

        private const string HomeBesideAStation = "two Mun stations, then laps beside a Kerbin station";

        // catches: a ship docked for days, until whole laps of its station bring the second one round, whose laps are counted again by the
        // lap the station has since a push of that one alone: its wait is then flown on another orbit, up to thousands of km away.
        [Theory]
        [InlineData(150e3, 300e3, 5.0, false, false)]
        [InlineData(150e3, 300e3, 5.0, true, false)]
        [InlineData(150e3, 300e3, 5.0, false, true)]
        [InlineData(1000e3, 100e3, 5.0, true, false)]
        [InlineData(200e3, 350e3, 1.0, false, false)]
        public void AShipDockedForWholeLaps_StaysWhereItIsWhenThatStationAloneIsPushed(double firstMeters, double secondMeters, double push, bool route, bool startsDocked)
        {
            var stops = new List<Stop> { Stop.Station("M", "Mun", 50e3), Stop.Station("A", "Kerbin", firstMeters, 5.0), Stop.Station("B", "Kerbin", secondMeters, 5.0) };
            if (startsDocked)
                stops.Insert(0, Stop.Station("A", "Kerbin", firstMeters, 5.0));
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops.ToArray()), route);
            Assert.True(f.Refusal == null, f.Refusal);
            uint pid = world.StationPids.Single(p => Math.Abs(world.StationOrbit(p).semiMajorAxis - 600e3 - firstMeters) < 1e3 && world.StationOrbit(p).bodyName == "Kerbin");
            double now = double.NaN, endUT = double.NaN, waits = 0.0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 12).Skip(1).TakeWhile(_ => waits < 71.0 * LapOf(pid)))
            {
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, launch.UT + 1.0, out double leftUT, out endUT));
                waits = LongestWait(f, leftUT, endUT, out now);
            }
            Assert.True(waits > 71.0 * LapOf(pid), "the longest wait is one of " + waits / LapOf(pid) + " laps");
            LookAt(f, now);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now);
            world.BurnStation(pid, now, push, 0.0, 0.0);
            Build(f, now);
            AssertSamePlace(was, ShipsDrawn(f, now), 5.0);

            double saved = world.ClockUT = now + 1000.0;
            Build(f, saved);
            was = ShipsDrawn(f, saved);
            LoopFlight after = f.Reload(saved, routeTicked: true);
            Assert.True(after.Refusal == null, after.Refusal);
            AssertSamePlace(was, ShipsDrawn(after, saved), 1.0);
            Build(after, saved + 1.0);
            var jumps = new ShipJumps(after, saved + 1.0, endUT - 2.0);
            output.WriteLine(jumps.Where);
            Assert.True(jumps.Meters < 100.0, jumps.Where);
        }

        // On the way out such a ship waits at both of its planet's stations.
        // catches: the wait at one of them flown on another orbit once that one alone is pushed, or after a save and load.
        [Theory]
        [InlineData(true, false, 'A', 0.06)]
        [InlineData(true, false, 'A', 0.3)]
        [InlineData(true, true, 'B', 0.5)]
        [InlineData(false, false, 'B', 0.3)]
        [InlineData(false, true, 'M', 0.7)]
        public void OnTheWayOut_AShipThatWaitsAtBoth_StaysWhereItIsWhenOneIsPushed(bool fromThePad, bool route, char pushed, double part)
        {
            var stops = new List<Stop> { Stop.Station("A", "Kerbin", 150e3, 5.0), Stop.Station("B", "Kerbin", 300e3, 5.0), Stop.Station("M", "Mun", 50e3) };
            if (fromThePad)
                stops.Insert(0, Stop.Ground("Kerbin", -0.0972, -74.5577));
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops.ToArray()), route);
            Assert.True(f.Refusal == null, f.Refusal);
            uint pid = world.StationPids.OrderBy(p => p).ElementAt("ABM".IndexOf(pushed));
            double launchUT = LaunchTable.First(f.Unit, 2)[1].UT;
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, launchUT + 1.0, out double leftUT, out double endUT));
            double now = leftUT + part * (endUT - leftUT), saved = now + 0.3 * (endUT - now);
            LookAt(f, now);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now);
            world.BurnStation(pid, now, pushed == 'M' ? 1.0 : 5.0, 0.0, 0.0);
            Build(f, now);
            AssertSamePlace(was, ShipsDrawn(f, now), 5.0);
            world.ClockUT = saved;
            Build(f, saved);
            was = ShipsDrawn(f, saved);
            LoopFlight after = f.Reload(saved, routeTicked: true);
            Assert.True(after.Refusal == null, after.Refusal);
            AssertSamePlace(was, ShipsDrawn(after, saved), 1.0);
            Build(after, saved + 1.0);
            var jumps = new ShipJumps(after, saved + 1.0, endUT - 2.0);
            Assert.True(jumps.Meters < 100.0, jumps.Where);
            world.ClockUT = saved + 1.0;
            AuditResult next = RuleAudit.Run(after, 2, endUT + 10.0);
            Assert.True(next.Worst(LoopEventKind.Dock) < 100.0 && next.WorstJump < 100.0, next.Table());
        }

        // catches: a wait of less than a lap beside the first station flown on an orbit as long as that station's of today, which moves the
        // ship up to 12 km once that one is pushed.
        [Theory]
        [InlineData(0.0, 0.03, 0.5, false)]
        [InlineData(2.5, 0.0, 0.5, true)]
        [InlineData(2.5, 0.0, 0.9, false)]
        public void OnTheWayOut_AShipThatWaitsForLessThanALap_StaysWhereItIsWhenThatStationIsPushed(double tilt, double ecc, double part, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577),
                Stop.Station("A", "Kerbin", 150e3, tilt, ecc), Stop.Station("B", "Kerbin", 300e3, tilt), Stop.Station("M", "Mun", 50e3)), route);
            Assert.True(f.Refusal == null, f.Refusal);
            uint pid = world.StationPids.Min();
            LoopInsert wait = default;
            LaunchTable.Launch at = LaunchTable.First(f.Unit, 40).First(l => f.Unit.Launches.TryGetActiveTiming(l.UT + 1.0, out _, out LaunchTimingEntry timing)
                && (wait = timing.Inserts.FirstOrDefault(i => i.Circling)).Seconds > 300.0 && wait.Seconds < 0.5 * LapOf(pid));
            Assert.True(f.Unit.Launches.TryGetEventUT(at.Cycle, wait.AtUT - 0.1, out double begins));
            double now = begins + part * wait.Seconds;
            LookAt(f, now);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now);
            world.BurnStation(pid, now, 5.0, 0.0, 0.0);
            Build(f, now);
            AssertSamePlace(was, ShipsDrawn(f, now), 5.0);
        }

        private double LapOf(uint pid)
        {
            OrbitSegment o = world.StationOrbit(pid);
            return 2.0 * Math.PI * Math.Sqrt(Math.Pow(o.semiMajorAxis, 3.0) / world[o.bodyName].gravParameter);
        }

        // The longest time a run's recorded clock stands still, and the middle of it.
        private static double LongestWait(LoopFlight f, double fromUT, double untilUT, out double middle)
        {
            double Recorded(double ut) => GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, ut, out double at, out _) ? at : double.NaN;
            double step = (untilUT - fromUT) / 2000.0, longest = 0.0;
            middle = double.NaN;
            for (double ut = fromUT + step, since = ut; ut < untilUT; ut += step)
            {
                if (!(Math.Abs(Recorded(ut) - Recorded(since)) < 1e-3))
                    since = ut;
                else if (ut - since > longest)
                    (longest, middle) = (ut - since, 0.5 * (since + ut));
            }
            return longest;
        }

        // catches: launches that are kept over one save and lost over the next, or counted from the last push alone.
        [Theory]
        [InlineData("kerbin-two-mun-stations", false)]
        [InlineData("kerbin-two-mun-stations", true)]
        [InlineData("kerbin-two-minmus-stations", true)]
        public void TwoPushesAndTwoSaves_KeepTheShipAndTheNumberOfItsLaunch(string name, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            double first = OnItsWay(f, 0.3, out double takes);
            long Flying(LoopFlight l, double ut) => LaunchTable.First(l.Unit, 40).Last(x => x.UT <= ut).Cycle;
            PushAll(first, 3.0);
            Build(f, first + 1.0);
            double second = world.ClockUT = GhostPlaybackLogic.NextLoopLaunchUT(f.Unit, first + 1.0) + 0.3 * takes;
            Build(f, second);
            PushAll(second, 3.0);
            Build(f, second + 1.0);
            double saved = world.ClockUT = second + 0.05 * takes;
            Build(f, saved);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, saved);
            // The launches of a loop are listed from its last change on.
            long number = route ? Flying(f, saved) : -1;
            for (int load = 0; load < 2; load++)
            {
                f = f.Reload(saved, routeTicked: true);
                Assert.True(f.Refusal == null, f.Refusal);
                AssertSamePlace(was, ShipsDrawn(f, saved), 1.0);
                if (route)
                    Assert.Equal(number, Flying(f, saved));
            }
        }

        // catches: a ship whose launch was found by a push made before it left, looked for by the orbit of now after a load: 737 km off.
        [Theory]
        [InlineData(0.05)]
        [InlineData(0.15)]
        [InlineData(0.6)]
        public void PushedBeforeTheLaunchAndAfterIt_TheShipKeepsItsPlaceOverALoad(double part)
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-station-duna-ground-and-back", false);
            double now = LookAt(f, f.NowUT + 1.0);
            PushAll(now, 10.0);
            LookAt(f, now);
            now = OnItsWay(f, 0.02, out double takes);
            PushAll(now, 5.0);
            LookAt(f, now + 1.0);
            double saved = LookAt(f, now + (part - 0.02) * takes);
            AssertTheSameAfterALoad(f, saved, false, () => f.Reload(saved));
        }

        // catches: launches that are read by the clock of the push before the last, not that of the load, and thrown away.
        [Theory]
        [InlineData("kerbin-two-mun-stations", false)]
        [InlineData("kerbin-two-mun-stations", true)]
        [InlineData("kerbin-mun-station-ground-station", false)]
        [InlineData("kerbin-mun-station-ground-station", true)]
        [InlineData("kerbin-orbit-long-wait-station", false)]
        public void ManyPushesAndASave_KeepTheShipAndTheNextLaunches(string name, bool route)
        {
            var random = new Random(4);
            for (int round = 0; round < 6; round++)
            {
                LoopFlight.ResetProduct();
                LoopFlight.ForgetSearches();
                LoopFlight f = ForgedFlights.Play(world, name, route);
                double now = OnItsWay(f, 0.2 + 0.3 * random.NextDouble(), out double takes);
                foreach (double push in new[] { -8.0, 5.0, 1.0 }.Skip(round % 2))
                {
                    PushAll(now, push);
                    LookAt(f, now + 1.0);
                    now = LookAt(f, now + (0.05 + 0.6 * random.NextDouble()) * takes);
                }
                AssertTheSameAfterALoad(f, now, route, () => f.Reload(now, routeTicked: true));
            }
        }

        // catches: the ship on its way of a flight whose launches take a search given up at a load, as nothing is found yet at the first look.
        [Theory]
        [InlineData("kerbin-two-stations-duna-station", false)]
        [InlineData("kerbin-two-stations-duna-station", true)]
        [InlineData("kerbin-mun-station-duna-orbit", false)]
        public void ALoadWhileTheLaunchesAreSearchedFor_KeepsTheShip(string name, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            double pushed = OnItsWay(f, 0.35, out double takes);
            PushAll(pushed, 5.0);
            Build(f, pushed + 1.0);
            double saved = LookAt(f, pushed + 0.15 * takes);
            AssertTheSameAfterALoad(f, saved, route, () =>
            {
                MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
                LoopFlight after = f.Reload(saved, routeTicked: true);
                MissionRelaunchSchedule waits = after.Mission.AwaitsSavedRun.Launches;
                Assert.Equal(!route && name == "kerbin-two-stations-duna-station", waits != null);
                MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
                Assert.NotEqual(false, waits?.KnowsWhatFollows(saved));
                return after;
            });
        }

        // catches: a loop with several ships that waits for good, as the launches it asks about were found by another window's look at it.
        [Fact]
        public void ALoopOfSeveralShipsThatWaitsAfterALoad_SeesWhatAnotherLookFound()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-station-duna-ground-kerbin-second-station", false);
            double pushed = OnItsWay(f, 0.35, out double takes);
            PushAll(pushed, 5.0);
            Build(f, pushed + 1.0);
            double saved = LookAt(f, pushed + 0.15 * takes);
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            LoopFlight after = f.Reload(saved, routeTicked: true);
            MissionRelaunchSchedule scene = after.Mission.AwaitsSavedRun.Launches;
            Build(after, saved);
            MissionRelaunchSchedule window = after.Mission.AwaitsSavedRun.Launches;
            Assert.NotNull(scene?.FlightOfSeveralShips);
            Assert.NotSame(scene, window);
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            Assert.True(scene.KnowsWhatFollows(saved));
            Assert.False(window.IsWorkingOutAfter(saved));
        }

        // catches: the first of two runs that pushes ended timed by launches a save has only counted, and a route that numbers its runs anew.
        [Fact]
        public void PushesTwoLaunchesApart_KeepTheNumbersOfARoutesRuns()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-mun-station-ground-station", true);
            double now = f.NowUT;
            foreach (double push in new[] { 4.0, -3.0 })
            {
                for (int i = 0; i < 2; i++)
                    now = GhostPlaybackLogic.NextLoopLaunchUT(f.Unit, now) + 1.0;
                LookAt(f, now += 3000.0);
                PushAll(now, push);
                LookAt(f, now + 1.0);
                now += 2000.0;
            }
            LookAt(f, now);
            AssertTheSameAfterALoad(f, now, true, () => f.Reload(now, routeTicked: true));
        }

        private void AssertTheSameAfterALoad(LoopFlight f, double now, bool route, Func<LoopFlight> load)
        {
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now);
            List<LaunchTable.Launch> due = LaunchTable.First(f.Unit, 3, now);
            LoopFlight after = load();
            Assert.True(after.Refusal == null, after.Refusal);
            Build(after, now);
            Dictionary<int, Vector3d> ships = ShipsDrawn(after, now);
            Assert.Equal(was.Keys.OrderBy(k => k), ships.Keys.OrderBy(k => k));
            foreach (KeyValuePair<int, Vector3d> ship in was)
                Assert.InRange((ships[ship.Key] - ship.Value).magnitude, 0.0, 1.0);
            foreach ((LaunchTable.Launch kept, LaunchTable.Launch found) in due.Zip(LaunchTable.First(after.Unit, 3, now), (a, b) => (a, b)))
            {
                Assert.InRange(Math.Abs(found.UT - kept.UT), 0.0, 1.0);
                if (route)
                    Assert.Equal(kept.Cycle, found.Cycle);
            }
        }

        // catches: a looped ship that left before the update to 1.0.7 drawn up to 1,163 km from its place after a push, a save and a
        // load, or after the next load again: it is found by the orbit of then and by the rules of 1.0.6.
        // As the loop's first ship or its second, and on the interval of 10 s that a loop has until the player sets one.
        [Theory]
        [InlineData("kerbin-mun-station-duna-orbit", 1, false, 2)]
        [InlineData("kerbin-mun-station-duna-orbit", 0, false, 1)]
        [InlineData("kerbin-minmus-station-duna-orbit", 1, false, 1)]
        [InlineData("kerbin-minmus-station-duna-orbit", 0, true, 1)]
        [InlineData("kerbin-duna-station-and-back", 0, true, 2)]
        [InlineData("kerbin-duna-station-and-back", 1, true, 1)]
        public void AShipThatLeftBeforeTheUpdate_KeepsItsPlaceOverALoad(string name, int launch, bool everyTenSeconds, int loads)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            if (everyTenSeconds)
            {
                f.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
                f.Mission.LoopIntervalSeconds = 10.0;
            }
            OnItsWay(f, 0.3, out double takes);
            f.Mission.LoopRules107FromUT = f.NowUT + 20.0 * takes;
            f = f.Reload(f.NowUT, savedByThisBuild: false);
            Assert.True(f.Refusal == null, f.Refusal);
            double updated = LaunchTable.First(f.Unit.EarlierRun?.Unit ?? f.Unit, launch + 1)[launch].UT + 0.3 * takes;
            f.Mission.LoopRules107FromUT = updated;
            f = f.Reload(updated, savedByThisBuild: false);
            Assert.True(f.Refusal == null, f.Refusal);
            LookAt(f, updated + 1.0);
            double pushed = LookAt(f, updated + 0.3 * takes);
            PushAll(pushed, 5.0);
            LookAt(f, pushed + 1.0);
            double saved = LookAt(f, pushed + 0.1 * takes);
            Assert.Equal("True", Saved(saved).GetNode("LOOP_RUNS").GetNode("TOUR").GetNodes("SHIP").Last().GetValue("asOf106"));
            for (int load = 0; load < loads; load++)
            {
                LoopFlight before = f;
                AssertTheSameAfterALoad(before, saved, false, () => f = before.Reload(saved));
            }
        }

        // A save cannot keep the launches of a flight whose ships part round the Sun (TourLaunches.LeftBy), and need not: with a station on
        // its way such a flight is not timed by them.
        [Fact]
        public void AFlightWithAStationThatAProbeLeavesRoundTheSun_KeepsItsShipsOverALoad()
        {
            ForgedFlight made = ForgedFlights.Make(world, "kerbin-mun-station-duna-orbit");
            OrbitSegment coast = made.Committed.SelectMany(r => r.OrbitSegments).First(s => s.bodyName == "Sun");
            ProbeLetGo.Add(world, made, 0.5 * (coast.startUT + coast.endUT), 10.0, ProbeLetGo.Faster(50.0), 2e6, inStore: false);
            LoopFlight f = ForgedFlights.Play(world, made, false);
            double pushed = OnItsWay(f, 0.35, out double takes);
            Assert.Empty(f.Unit.Parted);
            PushAll(pushed, 5.0);
            LookAt(f, pushed + 1.0);
            double saved = LookAt(f, pushed + 0.15 * takes);
            AssertTheSameAfterALoad(f, saved, false, () => f.Reload(saved));
        }

        // catches: a ship of a later time put into the game when the clock is further back, as after a rewind.
        [Theory]
        [InlineData("kerbin-ground-mun-station")]
        [InlineData("kerbin-ground-synchronous-station")]
        public void ASaveOfALaterTime_PutsNoShipOnItsWay(string name)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            double now = OnItsWay(f, 0.5);
            PushAll(now, 5.0);
            Build(f, now + 1.0);
            Dictionary<int, Vector3d> kept = ShipsDrawn(f, now + 1.0);
            ConfigNode node = Saved(now + 5000.0);

            Dictionary<int, Vector3d> Loaded(ConfigNode from)
            {
                LoopFlight.ForgetBuilds();
                MissionLoopUnitBuilder.LoadRuns(from);
                Build(f, now + 1.0);
                return ShipsDrawn(f, now + 1.0);
            }
            Dictionary<int, Vector3d> without = Loaded(new ConfigNode("PARSEK"));
            Assert.Contains(kept, ship => !without.TryGetValue(ship.Key, out Vector3d at) || (at - ship.Value).magnitude > 1000.0);
            AssertSamePlace(without, Loaded(node), 0.001);
        }

        // catches: a save made before a scene has built its loops that loses what the save loaded last had of them.
        [Fact]
        public void ASaveBeforeTheFirstLook_HandsOnTheShipsOnTheirWay()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-station", false);
            double now = OnItsWay(f, 0.5);
            PushAll(now, 5.0);
            Build(f, now + 1.0);
            ConfigNode first = new ConfigNode("PARSEK"), second = new ConfigNode("PARSEK");
            MissionLoopUnitBuilder.SaveRuns(first, now + 1.0);
            LoopFlight.ForgetBuilds();
            MissionLoopUnitBuilder.LoadRuns(first);
            MissionLoopUnitBuilder.SaveRuns(second, now + 2.0);
            Assert.Equal(first.ToString(), second.ToString());

            // A save of a build before this one has none, and nothing breaks.
            MissionLoopUnitBuilder.LoadRuns(new ConfigNode("PARSEK"));
            var third = new ConfigNode("PARSEK");
            MissionLoopUnitBuilder.SaveRuns(third, now + 2.0);
            Assert.Empty(third.GetNodes("LOOP_RUNS"));
        }

        private static ConfigNode Saved(double at, string otherMission = null)
        {
            var node = new ConfigNode("PARSEK");
            MissionLoopUnitBuilder.SaveRuns(node, at);
            Assert.NotEmpty(node.GetNodes("LOOP_RUNS"));
            if (otherMission != null)
                foreach (ConfigNode part in node.GetNode("LOOP_RUNS").GetNodes())
                    if (part.HasValue("mission"))
                        part.SetValue("mission", otherMission);
            return node;
        }

        // catches: one date for all that is saved: what waits for a loop that is never built (switched off, deleted) keeps its own,
        // of a later time after a rewind, and every later save of the ships on their way then looks as if it came from there.
        [Fact]
        public void WhatIsLeftOfALoopThatIsOff_FromALaterTime_LosesNoShip()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-station", false);
            double now = OnItsWay(f, 0.35);
            MissionLoopUnitBuilder.LoadRuns(Saved(now + 5e6, "off"));
            PushAll(now, 5.0);
            Build(f, now + 1.0);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now + 1.0);
            ConfigNode saved = Saved(now + 1.0);
            LoopFlight.ForgetBuilds();
            MissionLoopUnitBuilder.LoadRuns(saved);
            Build(f, now + 1.0);
            AssertSamePlace(was, ShipsDrawn(f, now + 1.0), 1.0);
        }

        // catches: the same the other way: an early date on what is left makes a later timeline's launches pass after a rewind.
        [Fact]
        public void WhatIsLeftOfALoopThatIsOff_FromAnEarlierTime_LetsNoLaterLaunchesIn()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-station", false);
            Assert.True(f.Refusal == null, f.Refusal);
            double back = LookAt(f, LaunchTable.First(f.Unit, 1)[0].UT + 1000.0);
            MissionLoopUnitBuilder.LoadRuns(Saved(back - 500.0, "off"));
            double now = OnItsWay(f, 0.35);
            PushAll(now, 5.0);
            Build(f, now + 1.0);
            ConfigNode later = Saved(now + 3e6);

            string Loaded(ConfigNode from)
            {
                LoopFlight.ForgetBuilds();
                MissionLoopUnitBuilder.LoadRuns(from);
                Build(f, back);
                return string.Join(" ", LaunchTable.First(f.Unit, 3, back).Select(l => l.UT.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)))
                    + " ships " + ShipsDrawn(f, back).Count;
            }
            Assert.Equal(Loaded(new ConfigNode("PARSEK")), Loaded(later));
        }

        // catches: whether the way to the Mun is aimed read off the present orbit of the station there, in what says that a flight is
        // the same one: a push then took the launches that had left for those of another flight, and the ship jumped 250 km.
        [Theory]
        [InlineData(0.002)]
        [InlineData(0.05)]
        [InlineData(0.6)]
        public void APushOfTheMunStationAcross_MovesNoShipOnItsWayToAnotherPlanet(double part)
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-station-mun-station-duna-orbit", false);
            Assert.True(f.Refusal == null, f.Refusal);
            LaunchTable.Launch second = LaunchTable.First(f.Unit, 2)[1];
            Assert.True(f.Unit.RelaunchSchedule.TryGetLaunchTiming(second.Cycle, out LaunchTimingEntry timing));
            double now = world.ClockUT = second.UT + part * timing.EffectiveSpanSeconds;
            Vector3d was = ShipAt(f, now);
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Mun");
            world.BurnStation(pid, now, 0.0, 0.0, Most(pid, 5.0));
            Assert.InRange((ShipAt(f, now) - was).magnitude, 0.0, 5.0);
            // The run under way is one of the launches still, or finished by those it left by.
            Assert.Equal(second.UT, LaunchTable.First(f.Unit.At(now), 2)[1].UT, 0);
        }

        // A ship docked for some laps when its station is pushed stays on that station, leaves with it, and docks with the next
        // one, though neither station's orbit of today says that the ship met it when it docked.
        [Fact]
        public void AShipDockedWhenItsStationIsPushed_LeavesWithItAndDocksWithTheNextOne()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-two-stations", false);
            Assert.True(f.Refusal == null, f.Refusal);
            LoopStationApproachPlan first = f.Unit.StationApproach, next = first.Next;
            double UTOf(long launch, double recordedUT)
            {
                Assert.True(f.Unit.Launches.TryGetEventUT(launch, recordedUT, out double liveUT));
                return liveUT;
            }
            double DockedSeconds(long launch) => UTOf(launch, first.DockedHoldEndUT) - UTOf(launch, first.DockUT);
            long docked = LaunchTable.First(f.Unit, 12).Select(l => l.Cycle).OrderByDescending(DockedSeconds).First();
            double UT(double recordedUT) => UTOf(docked, recordedUT);
            double now = world.ClockUT = UT(first.DockedHoldEndUT) - 120.0;
            f.BuildAgain(now);
            foreach (uint pid in world.StationPids.ToList())
                world.BurnStation(pid, now, 5.0, 0.0, 0.0);
            f.BuildAgain(now);
            Assert.False(f.Unit.Launches.TryGetActiveStationLeftover(now, first.LaterDock, out _, out _), "docked for " + DockedSeconds(docked) + " s");
            Assert.Null(f.Unit.EarlierRun);
            void Beside(uint pid, double ut)
            {
                ProbeGhost ship = new ReplayProbe(f).Flight(ut).First(g => g.Placed && g.Cycle == docked);
                Assert.Equal(pid, ship.Beside);
                Assert.InRange((ship.Pos - world.StationPos(pid, ut)).magnitude, 0.0, 100.0);
            }
            Beside(first.StationPid, now);
            Beside(first.StationPid, now + 100.0);
            Beside(next.StationPid, UT(next.DockUT) + 30.0);
        }

        // catches: a ship docked at its last station that goes to a ghost of it on the recorded orbit, hundreds of km from the station
        // that was nudged before, when that one is moved out of reach. It goes on with a ghost from where it is.
        [Theory]
        [InlineData("kerbin-two-stations", 30.0)]
        [InlineData("kerbin-three-stations", 30.0)]
        [InlineData("kerbin-two-stations-ground", 100.0)]
        [InlineData("kerbin-ground-two-stations", 30.0)]
        [InlineData("kerbin-ground-two-stations-back", 30.0)]
        public void AShipDockedWhenItsLastStationIsMovedAway_StaysAboutWhereItIs(string name, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, false, 3.0, across: false);
            LoopStationApproachPlan last = f.Unit.StationApproach;
            while (last.Next != null)
                last = last.Next;
            long launch = LaunchTable.First(f.Unit, 4)[3].Cycle;
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockUT, out double docksUT));
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockedHoldEndUT, out double leavesUT));
            double now = world.ClockUT = docksUT + 0.6 * (leavesUT - docksUT);
            Vector3d was = ShipAt(f, now);
            foreach (uint pid in world.StationPids.ToList())
                world.BurnStation(pid, now, metersPerSecond, 0.0, 0.0);
            Assert.InRange((ShipAt(f, now) - was).magnitude, 0.0, 10e3);
        }

        // catches: a ship docked at a ghost of its last station that jumps, by up to 550 km, to the real one when that comes back to
        // its orbit at another place of its lap.
        [Theory]
        [InlineData("kerbin-two-stations")]
        [InlineData("kerbin-three-stations")]
        [InlineData("kerbin-two-stations-ground")]
        [InlineData("kerbin-ground-two-stations")]
        [InlineData("kerbin-ground-two-stations-back")]
        public void AShipDockedAtAGhostOfItsStation_StaysThere_WhenTheRealOneComesBack(string name)
        {
            LoopFlight f = Pushed(name, false, 0.0, across: false);
            LoopStationApproachPlan last = f.Unit.StationApproach;
            while (last.Next != null)
                last = last.Next;
            uint station = last.StationPid;
            OrbitSegment was = world.StationOrbit(station);
            world.PushStation(station, 1.3);
            f.BuildAgain(f.NowUT);
            long launch = LaunchTable.First(f.Unit, 4)[3].Cycle;
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockUT, out double docksUT));
            Assert.True(f.Unit.Launches.TryGetEventUT(launch, last.DockedHoldEndUT, out double leavesUT));
            double now = world.ClockUT = docksUT + 0.6 * (leavesUT - docksUT);
            foreach (double degrees in new[] { 1.0, 10.0, 60.0 })
            {
                world.AddStation(station, null, "moved", was);
                world.PushStation(station, 1.3);
                LoopFlight.ForgetBuilds();
                Vector3d at = ShipAt(f, now);
                world.AddStation(station, null, "back", was);
                world.DriftStation(station, degrees);
                double steps = (ShipAt(f, now) - at).magnitude;
                output.WriteLine(degrees + ": " + steps);
                Assert.InRange(steps, 0.0, 10.0);
            }
        }

        // catches: a run that keeps a station as recorded after it was pushed out of reach and put back on its orbit: the ship
        // docks with the real one and its rows after the dock were placed by the recorded one, 731 to 1,397 m from it.
        [Theory]
        [InlineData("kerbin-ground-two-stations", 0.3)]
        [InlineData("kerbin-orbit-long-wait-station", 0.6)]
        public void AStationPushedAndPutBack_IsTheRealOneAgain(string name, double part)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, LaunchTable.First(f.Unit, 2)[1].UT + 1.0, out double leftUT, out double endUT));
            double now = LookAt(f, leftUT + part * (endUT - leftUT));
            Dictionary<uint, OrbitSegment> was = world.StationPids.Where(p => !world.StationOnSurface(p)).ToDictionary(p => p, p => world.StationOrbit(p));
            PushAll(now, 5.0);
            Build(f, now);
            // Its own ship is on the list too, all the time.
            bool AStationIsAsRecorded() => f.Unit.At(now).StationsAsRecorded?.Any(was.ContainsKey) == true;
            Assert.True(AStationIsAsRecorded());
            now += 60.0;
            foreach (KeyValuePair<uint, OrbitSegment> station in was)
                world.AddStation(station.Key, null, "back", station.Value);
            LookAt(f, now);
            Assert.False(AStationIsAsRecorded());
            var jumps = new ShipJumps(f, now, endUT - 2.0);
            Assert.True(jumps.Meters < 100.0, jumps.Where);
        }

        // catches: a watch that ends by itself where a ship leaves the replay of a station it docked with before, when that was still
        // in its place: its rows after the second dock were placed by the real one, now far away, and hidden as its double.
        [Theory]
        [InlineData("kerbin-ground-two-stations-back")]
        [InlineData("kerbin-station-mun-ground-same-station")]
        public void AStationPushedBetweenTwoDocks_IsTheRealOneAtTheFirstAlone(string name)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            Assert.True(f.Refusal == null, f.Refusal);
            LoopStationApproachPlan first = f.Unit.StationApproach, again = first.Next;
            while (again.StationPid != first.StationPid)
                again = again.Next;
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, LaunchTable.First(f.Unit, 2)[1].UT + 1.0, out double leftUT, out double endUT));
            double UT(double recordedUT)
            {
                GhostPlaybackLogic.LoopUnit flying = f.Unit.At(leftUT + 1.0);
                Assert.True(flying.Launches.TryGetActive(leftUT + 1.0, out long launch) & flying.Launches.TryGetEventUT(launch, recordedUT, out double at));
                return at;
            }
            double now = LookAt(f, 0.5 * (UT(first.DockedHoldEndUT) + UT(first.Next.DockUT)));
            PushAll(now, 5.0);
            Build(f, now);

            bool AsRecorded(double ut)
            {
                GhostPlaybackLogic.LoopUnit unit = f.Unit;
                var set = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit }, unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
                uint[] pids = set.StationsAsRecordedFor(f.Committed[again.CarrierIndex].RecordingId, f.Committed, ut);
                return pids != null && pids.Contains(first.StationPid);
            }
            Assert.False(AsRecorded(now), "leaving the real one");
            Assert.True(AsRecorded(UT(again.DockUT) + 1.0), "docked with its replay");
            Assert.True(AsRecorded(UT(again.DockedHoldEndUT) + 5.0), "leaving its replay");

            // The rows of the station: those of the first dock hide for the real one, those of the second are drawn.
            bool Drawn(double recordedUT)
            {
                double ut = UT(recordedUT);
                world.ClockUT = ut;
                return Enumerable.Range(0, f.Committed.Count).Any(i => again.CarrierIndex != i
                    && f.Committed[i].VesselPersistentId == first.StationPid
                    && f.Committed[i].StartUT <= recordedUT && recordedUT < f.Unit.MemberEndUT(i, f.Committed[i].EndUT)
                    && !GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                        f.Unit.At(ut), i, ut, recordedUT, GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting));
            }
            Assert.False(Drawn(first.DockedHoldEndUT - 5.0), "docked with the real one");
            Assert.False(Drawn(first.DockedHoldEndUT + 5.0), "the real one it has left");
            Assert.True(Drawn(again.DockUT + 1.0), "the replay it is docked with");
            Assert.True(Drawn(again.DockedHoldEndUT + 5.0), "the replay it leaves");
        }

        // catches: a ship at the real station that is drawn beside the recorded one, because the ship that left before it docked with
        // its replay the second time and is still on its trip: every ship was given the answer of the first.
        [Fact]
        public void AStationPushedBetweenTwoDocksOfOneShip_IsTheRealOneForTheNextShip()
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, new[]
            {
                Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Station("D", "Duna", 100e3), Stop.Station("E", "Duna", 200e3), Stop.Again("D"),
                Stop.Ground("Duna", waitSeconds: 2e7), Stop.Ground("Kerbin"),
            }), false);
            Assert.True(f.Refusal == null, f.Refusal);
            LoopStationApproachPlan first = f.Unit.StationApproach, again = first.Next;
            while (again.StationPid != first.StationPid)
                again = again.Next;
            double leaves = LaunchTable.First(f.Unit, 2)[1].UT + 10.0;
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(f.Unit, leaves, first.DockedHoldEndUT, out double from)
                & GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(f.Unit, leaves, again.SectionStartUT - 10.0, out double to));
            double now = LookAt(f, 0.5 * (from + to));
            PushAll(now, 4.9);

            GhostPlaybackLogic.LoopUnitSet BuiltAt(double ut)
            {
                world.ClockUT = f.NowUT = world.BuildUT = ut;
                return MissionLoopUnitBuilder.Build(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);
            }
            bool AsRecorded(GhostPlaybackLogic.LoopUnitSet units, int owner, double ut)
                => ParsekFlight.StationsAsRecordedFor(units, PlaybackRows.All[units.UnitsByOwner[owner].MemberIndices.Last()].RecordingId, ut)
                    ?.Contains(first.StationPid) == true;

            GhostPlaybackLogic.LoopUnitSet set = BuiltAt(now);
            int next = 0;
            foreach (int owner in set.UnitsByOwner.Keys.Where(o => o != f.Unit.OwnerIndex).ToList())
                foreach (double undock in new[] { first.DockedHoldEndUT, again.DockedHoldEndUT })
                    for (double look = now; look < now + 4e7; look += 1e6)
                        if (GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(set.UnitsByOwner[owner].At(look), look, undock + 5.0, out double at) && at > to
                            && AsRecorded(BuiltAt(at), f.Unit.OwnerIndex, at))
                        {
                            Assert.False(AsRecorded(BuiltAt(at), owner, at), "ship " + owner + " at " + at.ToString("F0"));
                            next++;
                            break;
                        }
            Assert.True(next >= 2, "no other ship at the station while the first is still on its trip");
        }

        // catches: a watched ship that is lost at its second undock from the replay of one station: the rows after that dock are
        // hidden for the first one too.
        [Theory]
        [InlineData("kerbin-station-ground-station")]
        [InlineData("kerbin-ground-two-stations-back")]
        [InlineData("kerbin-station-and-back")]
        [InlineData("kerbin-station-mun-ground-same-station")]
        public void AWatchedShipThatDocksTwiceAtAReplayedStation_IsFollowedAtEveryUndock(string name)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                world.PushStation(pid, 1.3);
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            int undocks = 0;
            for (LoopStationApproachPlan plan = f.Unit.StationApproach; plan != null; plan = plan.Next)
            {
                if (!plan.AsRecorded || plan.DockedHoldNextIndex < 0)
                    continue;
                int docked = f.Unit.MemberIndices.First(i => i != plan.CarrierIndex && Array.IndexOf(plan.HiddenAfterDockMembers, i) >= 0
                    && Math.Abs(f.Unit.MemberEndUT(i, f.Committed[i].EndUT) - plan.DockedHoldEndUT) <= 1.0);
                Assert.Equal(plan.DockedHoldNextIndex,
                    GhostPlaybackEngine.StationTheWatchedShipLeaves(f.Unit, f.Committed, docked, guid => false)?.DockedHoldNextIndex);
                undocks++;
            }
            Assert.True(undocks >= 1);
        }

        private static Vector3d ShipAt(LoopFlight f, double now)
        {
            f.BuildAgain(now);
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(now));
            ProbeGhost ship = new ReplayProbe(f).Flight(now).First(g => g.Placed);
            f.SetUnit(built);
            return ship.Pos;
        }

        // The whole rule for the player: it goes on, docks with the real station and leaves from it, and nothing jumps.
        [Theory]
        [InlineData("kerbin-station-ground-station", false)]
        [InlineData("kerbin-two-stations-base", false)]
        [InlineData("kerbin-two-stations-base", true)]
        [InlineData("kerbin-ground-two-stations-base", true)]
        [InlineData("kerbin-ground-two-stations-back", false)]
        [InlineData("kerbin-ground-two-stations-back", true)]
        [InlineData("kerbin-two-stations-ground-station", false)]
        [InlineData("kerbin-two-stations-ground-station", true)]
        [InlineData("kerbin-ground-station-ground-station", false)]
        [InlineData("kerbin-ground-station-ground-station", true)]
        [InlineData("kerbin-three-stations", true)]
        [InlineData("mun-station-ground-station", false)]
        [InlineData("mun-station-ground-station", true)]
        [InlineData("kerbin-ground-ike-station", false)]
        [InlineData("kerbin-ground-ike-station", true)]
        [InlineData("kerbin-ground-duna-station-base", true)]
        [InlineData("kerbin-duna-station-and-back", false)]
        [InlineData("kerbin-ike-tilted-station-and-back", false)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", false)]
        [InlineData("kerbin-station-mun-station-low-orbit-same-station", true)]
        [InlineData("kerbin-station-duna-ground-kerbin-second-station", false)]
        // Its second undock from the pushed station it started at.
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", false)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", false)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", true)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", true)]
        [InlineData("kerbin-mun-minmus-mun-stations-home", false)]
        [InlineData("kerbin-mun-minmus-mun-stations-home", true)]
        [InlineData("kerbin-station-minmus-ground-mun-station-home", true)]
        public void APushOf5MetersPerSecond_StopsNothingAndIsFollowed(string name, bool route)
        {
            AssertFollowed(Pushed(name, route, 5.0, across: false), name, route);
        }

        private void AssertFollowed(LoopFlight f, string name, bool route)
        {
            Assert.False(route && RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _), name);
            AuditResult a = RuleAudit.Run(f, 2);
            output.WriteLine(a.Table());
            Assert.Equal(2, a.Launches.Count);
            Assert.InRange(a.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(a.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APushSideways_IsFollowedToo(bool route)
        {
            LoopFlight f = Pushed("mun-station-ground-station", route, 5.0, across: true);
            AuditResult a = RuleAudit.Run(f, 2);
            Assert.Equal(2, a.Launches.Count);
            Assert.InRange(a.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
        }

        // Farther than a push of 5 m/s, and still within what the ships' coasts reach. Each flight once ran with a jump of many km:
        // aimed before a wait in orbit, a start station the ship leaves without a coast, no launch at all, a second dock that the pushed
        // orbit of the first station was too stretched for, and a slide straight through the Mun.
        [Theory]
        [InlineData("kerbin-ground-two-stations", false, 10.0)]
        [InlineData("mun-station-mun-base", true, -10.0)]
        [InlineData("minmus-station-kerbin-station-and-back", true, -10.0)]
        [InlineData("kerbin-two-stations-mun-station", true, 10.0)]
        [InlineData("kerbin-two-duna-stations", true, 10.0)]
        [InlineData("kerbin-duna-station-ike-station", true, 10.0)]
        [InlineData("mun-station-base-station-home", true, -10.0)]
        public void APushOf10MetersPerSecond_IsFollowedByACoastOrASlide(string name, bool route, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, route, metersPerSecond, across: false);
            AssertFollowed(f, name, route);
        }

        // The second and third: within reach where the ship leaves the station, beyond it where the ship comes back to it. Such a route
        // went on with a launch in 140 years.
        [Theory]
        [InlineData("mun-station-ground-station", 40.0)]
        [InlineData("kerbin-station-minmus-base-and-back", 20.0)]
        [InlineData("mun-station-mun-base-and-back", 20.0)]
        public void APushFartherThanTheShipReaches_HoldsARoute(string name, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, true, metersPerSecond, across: false);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out StationLoopReading reading));
            output.WriteLine(reading.HowFarOff + "; expected " + reading.ExpectedOrbit);

            // catches: an orbit to put the station back on that is not the one it was on before it was pushed (owner, 2027-01-01).
            string expected = Say(beforeThePush[reading.StationPid]);
            Assert.StartsWith(expected, reading.ExpectedOrbit);
            LogisticsWindowUI.RouteLegibility leg = Row(f);
            Assert.Contains(expected, leg.ExpectedOrbitLine);
            Assert.Contains(Say(world.StationOrbit(reading.StationPid)), leg.OrbitNowLine);
            Assert.StartsWith(leg.HoldCellText + " (" + reading.HowFarOff + "). Expected orbit: " + expected, leg.HoldHover);

            // catches: the orbit of the last build shown as the one now, while the player flies the station back.
            world.PushStation(reading.StationPid, 1.5);
            Assert.Contains(Say(world.StationOrbit(reading.StationPid)), Row(f).OrbitNowLine);
        }

        private LogisticsWindowUI.RouteLegibility Row(LoopFlight f)
        {
            var leg = new LogisticsWindowUI.RouteLegibility();
            LogisticsWindowUI.ApplyStandingEndpointHold(f.Route, ref leg, f.NowUT,
                (RouteEndpoint e, out string reason) => { reason = string.Empty; return true; }, null);
            return leg;
        }

        private string Say(OrbitSegment o)
        {
            double radius = world[o.bodyName].Radius;
            return "Ap " + StationOrbitShape.FormatKm(o.semiMajorAxis * (1.0 + o.eccentricity) - radius)
                + " km, Pe " + StationOrbitShape.FormatKm(o.semiMajorAxis * (1.0 - o.eccentricity) - radius)
                + " km, inclination " + o.inclination.ToString("F1", CultureInfo.InvariantCulture) + "\u00B0";
        }

        // Launches between planets and to a moon time one dock of each stay. Over a long one the pushed station gains so much that the ship
        // leaves it far from its own path. It docks and undocks with the real one all the same, and is on its way with no jump.
        // catches: a loop within the limit of a push sent to the recorded station; the ship jumping at the undock, also where the
        // station passes half a lap from its recorded place while the ship slides back (the third launch).
        [Theory]
        [InlineData("mun-minmus-stations-and-home", false, 5.0)]
        [InlineData("mun-minmus-stations-and-home", false, -5.0, 3)]
        [InlineData("mun-minmus-stations-and-home", true, 5.0)]
        [InlineData("mun-station-base-station-home", false, 5.0)]
        [InlineData("mun-station-base-station-home", false, -5.0)]
        [InlineData("kerbin-ground-laythe-vall-tylo-stations", false, 5.0)]
        [InlineData("kerbin-minmus-orbit-station-duna-orbit", false, 5.0)]
        public void ALongStayAtAPushedStation_IsLeftWithNoJump(string name, bool route, double metersPerSecond, int launches = 2)
        {
            LoopFlight f = Pushed(name, route, metersPerSecond, across: false);
            Assert.Null(StationsAsFlown.ReadAsRecorded(f.Mission.Id));
            AuditResult a = RuleAudit.Run(f, launches);
            output.WriteLine(a.Table());
            Assert.Equal(launches, a.Launches.Count);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
            Assert.InRange(a.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(a.Worst(LoopEventKind.Undock), 0.0, 5.0);
        }

        // A tour turns with its station. Where no turn follows the pushed one, the loop flies to it as recorded, whole.
        // catches: the launches falling to a method that knows no dock, so the ship misses the station it is drawn for by hundreds of
        // km and jumps there.
        [Theory]
        [InlineData("kerbin-minmus-orbit-station-duna-orbit", 15.0)]
        [InlineData("kerbin-station-duna-ground-and-back", 15.0)]
        public void ALoopThatNoTurnBringsToItsPushedStation_FliesToTheRecordedOne(string name, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, false, metersPerSecond, across: false);
            Assert.NotNull(StationsAsFlown.ReadAsRecorded(f.Mission.Id));
            AuditResult a = RuleAudit.Run(f, 2);
            output.WriteLine(a.Table());
            Assert.Equal(2, a.Launches.Count);
            // The second flight steps by 1.2 km where it leaves a recorded station (todo PUSHED-STATION-LONG-STAYS).
            Assert.InRange(a.WorstJump, 0.0, 2000.0);
        }

        // A ship that begins to circle within seconds or minutes of such an undock circles beside its planned orbit, and goes back to
        // its own path afterwards, at its usual speed.
        // catches: the ship crossing tens of km before the wait begins, at up to 960 m/s.
        [Theory]
        [InlineData("kerbin-ground-two-stations-mun-station", false, 5.0)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", true, -5.0)]
        public void AShipThatCirclesSoonAfterSuchAnUndock_IsNotHurriedBack(string name, bool route, double metersPerSecond)
        {
            LoopFlight f = Pushed(name, route, metersPerSecond, across: false);
            var leaves = new HashSet<string>();
            ParsekLog.TestSinkForTesting = line => { if (line.Contains("coast from the station: ") && line.Contains("circles aside at ut=")) leaves.Add(line); };
            AuditResult a = RuleAudit.Run(f, 2);
            ParsekLog.TestSinkForTesting = null;
            Assert.InRange(a.WorstJump, 0.0, 5.0);
            Assert.NotEmpty(leaves);
            foreach (string leave in leaves)
            {
                output.WriteLine(leave);
                double speed = double.Parse(Regex.Match(leave, @"([\d.]+)m/s at most").Groups[1].Value, CultureInfo.InvariantCulture);
                Assert.InRange(speed, 0.0, StationApproachCoast.SlideMetersPerSecond + 1.0);
            }
        }

        // The place a ship slides through while its station gains more than half a lap, also on a stretched orbit and over many hours.
        // catches: the ship on the other side of the planet at once, where the short way round changes sides.
        [Theory]
        [InlineData(0.0, 179.0, 1.004, 600.0)]
        [InlineData(0.0, 10.0, 0.98, 75000.0)]
        [InlineData(0.2, 120.0, 1.004, 60000.0)]
        [InlineData(0.2, -170.0, 1.02, 20000.0)]
        public void WayRound_KeepsItsSidePastHalfALap(double eccentricity, double degreesAhead, double pushed, double seconds)
        {
            const double mu = 3.5316e12, r = 750000.0;
            double v = Math.Sqrt(mu / r * (1.0 + eccentricity)), at = degreesAhead * Math.PI / 180.0;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(new Vector3d(r, 0.0, 0.0), new Vector3d(0.0, v, 0.0), mu, 0.0, out var then));
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                new Vector3d((r - 9000.0) * Math.Cos(at), (r - 9000.0) * Math.Sin(at), 0.0),
                new Vector3d(-Math.Sin(at), Math.Cos(at), 0.002) * (v * pushed), mu, 0.0, out var now));
            var round = new StationApproachCoast.WayRound(then, now, 0.0);
            double most = 0.0, mostTheShortWay = 0.0;
            Vector3d? last = null, lastTheShortWay = null;
            for (double ut = 0.0; ut <= seconds; ut += 1.0)
            {
                Vector3d a = then.GetPositionAtUT(ut), b = now.GetPositionAtUT(ut);
                Vector3d place = StationApproachCoast.SlidOver(a, a, b, 0.5, round, ut), shortWay = StationApproachCoast.SlidOver(a, a, b, 0.5);
                most = Math.Max(most, last.HasValue ? (place - last.Value).magnitude : 0.0);
                mostTheShortWay = Math.Max(mostTheShortWay, lastTheShortWay.HasValue ? (shortWay - lastTheShortWay.Value).magnitude : 0.0);
                last = place;
                lastTheShortWay = shortWay;
            }
            Assert.InRange(most, 0.0, 1.5 * v);
            Assert.True(mostTheShortWay > 5.0 * v, "the two never pass half a lap");
        }
    }
}
