using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights with two or more stops near Kerbin, at stations on other tilts too, and then on to another planet
    /// (docs/dev/route-and-loop-rules.md section 12): the ship waits at each stop until the next one is in place.</summary>
    [Collection("Sequential")]
    public class StopsNearHomeThenOnwardTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;
        private List<double> undocksUT;
        private readonly List<string> log = new List<string>();

        public StopsNearHomeThenOnwardTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // "K3": a station (K, L, J round Kerbin, M, V round the Mun, N round Minmus) tilted by 3 degrees. "m", "n": the ground of the Mun or Minmus.
        // "*" in front of them all: the flight starts docked at the first.
        private static Stop StopAt(string at)
        {
            double tilt = at.Length > 1 ? double.Parse(at.Substring(1), CultureInfo.InvariantCulture) : 0.0;
            switch (at[0])
            {
                case 'K': return Stop.Station("K", "Kerbin", 200e3, tilt);
                case 'L': return Stop.Station("L", "Kerbin", 300e3, tilt);
                case 'J': return Stop.Station("J", "Kerbin", 500e3, tilt);
                case 'M': return Stop.Station("M", "Mun", 50e3, tilt);
                case 'V': return Stop.Station("V", "Mun", 90e3, tilt);
                case 'N': return Stop.Station("N", "Minmus", 30e3, tilt);
                case 'm': return Stop.Ground("Mun");
                case 'n': return Stop.Ground("Minmus");
                case 'D': return Stop.Station("D", "Duna", 100e3, tilt);
                case 'k': return Stop.Ground("Kerbin");
                default: throw new ArgumentException(at);
            }
        }

        private LoopFlight Fly(string stops, bool route, string method = "method=tour")
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT,
                (stops[0] == '*' ? new Stop[0] : new[] { Stop.Ground("Kerbin", -0.0972, -74.5577) }).Concat(stops.TrimStart('*').Split(' ').Select(StopAt)).ToArray());
            made.Name = stops;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains(log, l => l.Contains(method));
            return f;
        }

        private static void AssertMet(LoopFlight f, int launches, double mostDays)
        {
            AuditResult audit = RuleAudit.Run(f, launches, f.NowUT);
            Assert.Equal(launches, audit.Launches.Count);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Liftoff, LoopEventKind.Landing, LoopEventKind.Dock, LoopEventKind.Undock })
                Assert.True(!audit.Of(kind).Any() || audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstEdgeFraction < 0.1 && audit.WorstJump < 100.0, audit.Table());
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, mostDays);
        }

        // catches: a flight timed for the other planet alone, 600 to 1,700 km beside its stations near home, where two of them go round in different
        // planes, or where a station of Kerbin comes after a stop at a moon.
        [Theory]
        [InlineData("K3 L0 D", false)]
        [InlineData("K0 L3 D", true)]
        [InlineData("K5 L1 J2 D", false)]
        [InlineData("M8 V2 D", false)]
        [InlineData("M0 K3 D", true)]
        [InlineData("m K3 D", false)]
        [InlineData("n K3 D", true)]
        [InlineData("M0 N0 K4 D", false)]
        [InlineData("M0 K0 n D", true)]
        // Between a tilted station of Kerbin and a moon what is flown at the moon turns for itself, on some of its ways only.
        [InlineData("K0 M0 L3 D", false)]
        [InlineData("K3 L0 D k", false)]
        public void EveryStopIsMet(string stops, bool route) => AssertMet(Fly(stops, route), 5, 1900.0);

        // catches: the climb to a tilted station turned about that one's axis, which takes the launch site up to 750 m along.
        [Theory]
        [InlineData("K5 N0 M0 k", "method=each-stop")]
        [InlineData("K5 m N4 L0 k", "method=each-stop")]
        [InlineData("K3 m D", "method=tour")]
        public void UpToATiltedStationFirst_ItLiftsOffFromItsPad(string stops, string method) => AssertMet(Fly(stops, false, method), 4, 1000.0);

        // catches: a flight that leaves at every window kept to the small turns only a flight with no other way needs: 4,800 days between two launches.
        [Theory]
        [InlineData("M20 m D", false)]
        [InlineData("M45 m D", true)]
        public void DownFromATiltedStationOfAMoon_ItLeavesAtEveryWindow(string stops, bool route) => AssertMet(Fly(stops, route), 5, 950.0);

        // catches: one of two stations of a moon pushed by 5 m/s, which tilts or stretches its orbit a little: the next launches were timed for the other
        // planet alone, 830 km beside the stations as a route and 500 km as a loop.
        [Theory]
        [InlineData("M0.2 V0.2 D", 0, false)]
        [InlineData("M0.2 V0.2 D", 1, true)]
        [InlineData("M0.2 V0.2 n D", 0, true)]
        [InlineData("K0 L0 D", 1, false)]
        // Its last approach was recorded at a place every 6 s: too seldom to read how fast the station went, and so how far a push takes it.
        [InlineData("m n N0.2 D", 0, true)]
        public void AfterAPushOfOneStation_TheShipUnderWayStaysAndTheNextLaunchesMeetThemAll(string stops, int which, bool route)
        {
            LoopFlight f = Fly(stops, route);
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 3);
            foreach (bool across in new[] { false, true })
            {
                double now = world.ClockUT = launches[across ? 2 : 1].UT + 0.3 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
                f.BuildAgain(now);
                double was = ShipAt(f, now);
                uint pid = world.StationPids.ElementAt(which);
                world.BurnStation(pid, now, across ? 0.0 : 5.0, 0.0, across ? 5.0 : 0.0);
                f.BuildAgain(now);
                Assert.Equal(was, ShipAt(f, now), 1);
            }
            double ut = world.ClockUT = launches[2].UT + 2.0 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            f.BuildAgain(ut);
            AuditResult audit = RuleAudit.Run(f, 3, ut);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Undock) < 5.0 && audit.WorstEdgeFraction < 0.1, audit.Table());
        }

        // catches: a ship that docked beside its station (93 m to 29 km), jumped as it docked or, on a route, went to another place at once or vanished,
        // because its station was nudged while it was on its way there. Where the station stood years later, at the end of the run, was what was asked.
        [Theory]
        [InlineData("M D", 0, 0, 1500.0, 0.1, false)]
        [InlineData("M D", 0, 0, 400.0, 5.0, false)]
        [InlineData("K D", 0, 0, 400.0, 0.1, false)]
        [InlineData("K D", 0, 0, 1500.0, 5.0, false)]
        [InlineData("M K D", 0, 0, 1500.0, 5.0, false)]
        [InlineData("*M K D", 1, 0, 1500.0, 5.0, true)]
        [InlineData("*K M D", 1, 1, 1500.0, 0.1, true)]
        public void AStationNudgedWhileTheShipIsOnItsWayToIt_IsDockedWithWhereItIs(
            string stops, int dock, int which, double secondsBefore, double metersPerSecond, bool route)
        {
            LoopFlight f = Fly(stops, route, "method=");
            double docksUT = OfTheSecondShip(f, LoopEventKind.Dock).ElementAt(stops[0] == '*' ? dock - 1 : dock), now = docksUT - secondsBefore;
            NudgeOnTheWay(f, which, now, metersPerSecond);
            var jumps = new ShipJumps(f, now, docksUT + 60.0);
            Assert.True(jumps.Meters < 10.0, jumps.Where);
            AssertLeavesInPlace(f, docksUT);
            Vector3d station = world.StationPos(world.StationPids.OrderBy(pid => pid).ElementAt(dock), docksUT + 1.0);
            Assert.Contains(PushedStationTests.ShipsDrawn(f, docksUT + 1.0).Values, place => (place - station).magnitude < 5.0);
        }

        // catches: a ship that docked with the nudged station where it was and stayed for hours or days, while the station drifted off the place
        // the launch leaves from: 10 s after the undock the ship was 50 to 1,260 km away at once.
        [Theory]
        [InlineData("kerbin-duna-station-and-back", 0, 0, 300.0, 0.1, false)]
        [InlineData("kerbin-duna-station-and-back", 0, 0, 300.0, 2.0, false)]
        [InlineData("kerbin-two-stations-duna-station", 1, 1, 300.0, 5.0, false)]
        [InlineData("mun-station-kerbin-station-duna-station", 0, 1, 300.0, 0.5, true)]
        [InlineData("M K D", 1, 1, 1500.0, 0.1, false)]
        [InlineData("M K D", 1, 1, 1500.0, 5.0, false)]
        public void AStationNudgedBeforeALongStay_IsLeftWithoutAJump(
            string flight, int dock, int which, double secondsBefore, double metersPerSecond, bool route)
        {
            LoopFlight f = flight.Contains("-") ? ForgedFlights.Play(world, flight, route) : Fly(flight, route, "method=");
            double docksUT = OfTheSecondShip(f, LoopEventKind.Dock).ElementAt(dock);
            NudgeOnTheWay(f, which, docksUT - secondsBefore, metersPerSecond);
            AssertLeavesInPlace(f, docksUT);
        }

        private static List<double> OfTheSecondShip(LoopFlight f, LoopEventKind kind)
            => RuleAudit.Run(f, 2, f.NowUT).Of(kind).Where(r => r.Launch == 1).Select(r => r.LiveUT).ToList();

        private void NudgeOnTheWay(LoopFlight f, int which, double now, double metersPerSecond)
        {
            Dictionary<int, Vector3d> BuiltAt(double ut)
            {
                world.ClockUT = ut;
                PushedStationTests.Build(f, ut);
                return PushedStationTests.ShipsDrawn(f, ut);
            }
            undocksUT = OfTheSecondShip(f, LoopEventKind.Undock);
            BuiltAt(now - 1.0);
            Dictionary<int, Vector3d> was = BuiltAt(now);
            world.BurnStation(world.StationPids.OrderBy(pid => pid).ElementAt(which), now, metersPerSecond, 0.0, 0.0);
            Dictionary<int, Vector3d> then = BuiltAt(now);
            Assert.Equal(was.Keys, then.Keys);
            Assert.All(was, ship => Assert.InRange((then[ship.Key] - ship.Value).magnitude, 0.0, 10.0));
        }

        // From the minute after the dock to the minute after the undock that ends the stay, by the launch before the nudge.
        private void AssertLeavesInPlace(LoopFlight f, double docksUT)
        {
            var jumps = new ShipJumps(f, docksUT + 60.0, undocksUT.First(ut => ut > docksUT) + 60.0);
            Assert.True(jumps.Meters < 100.0, jumps.Where);
        }

        // Where in the recorded flight it is.
        private static double ShipAt(LoopFlight f, double ut) => FirstPassLandingTests.ShipsAt(f, ut).Values.First();

        // catches: the ship on its way at the update from 1.0.6 put onto the new times in the middle of its flight.
        [Theory]
        [InlineData("K3 L0 D", 0.05)]
        [InlineData("M0 K3 D", 0.5)]
        public void TheShipUnderWayAtTheUpdate_FinishesAsItStarted(string stops, double part)
        {
            LoopFlight f = Fly(stops, false);
            double onUT = f.Mission.LoopAnchorUT, span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT, bool savedBy106 = true)
            {
                f.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = f.Reload(loadUT, savedByThisBuild: !savedBy106);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            double leftUT = LaunchTable.First(before.Unit.EarlierRun.Unit, 3)[2].UT, updatedUT = leftUT + part * span;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.9 * span; ut += span / 97.0)
                Assert.Equal(ShipAt(before, ut), ShipAt(after, ut), 0);
            AssertMet(At(updatedUT, updatedUT + 2.0 * span, savedBy106: false), 3, 1900.0);
        }
    }
}
