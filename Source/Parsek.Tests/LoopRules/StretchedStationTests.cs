using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights to another planet whose stations go round on stretched orbits (docs/dev/route-and-loop-rules.md, "a stretched station on a flight to
    /// another planet"): the flight is timed to them as to round ones, and the ship slides over to the station before the dock.</summary>
    [Collection("Sequential")]
    public class StretchedStationTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public StretchedStationTests()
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

        // "D0.1": a station (K and the higher L round Kerbin, M round the Mun, D round Duna, E round Eve) on an orbit stretched by 0.1. "m": the ground of the Mun.
        private static Stop StopAt(string at)
        {
            string[] said = at.Substring(1).Split('/');
            double stretch = said[0] != "" ? double.Parse(said[0], CultureInfo.InvariantCulture) : 0.0;
            double tilt = said.Length > 1 ? double.Parse(said[1], CultureInfo.InvariantCulture) : 0.2;
            switch (at[0])
            {
                case 'K': return Stop.Station("K", "Kerbin", 150e3, tilt, stretch);
                case 'L': return Stop.Station("L", "Kerbin", 300e3, tilt, stretch);
                case 'M': return Stop.Station("M", "Mun", 50e3, 0.2, stretch);
                case 'D': return Stop.Station("D", "Duna", 100e3, 0.0, stretch);
                case 'E': return Stop.Station("E", "Eve", 150e3, 0.0, stretch);
                case 'm': return Stop.Ground("Mun");
                default: throw new ArgumentException(at);
            }
        }

        private LoopFlight Fly(string stops, bool route)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT,
                new[] { Stop.Ground("Kerbin", -0.0972, -74.5577) }.Concat(stops.Split(' ').Select(StopAt)).ToArray());
            made.Name = stops;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private static AuditResult AssertMet(LoopFlight f, int launches, double mostDays = 950.0)
        {
            AuditResult audit = RuleAudit.Run(f, launches, f.NowUT);
            Assert.Equal(launches, audit.Launches.Count);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Liftoff, LoopEventKind.Landing, LoopEventKind.Dock, LoopEventKind.Undock })
                Assert.True(!audit.Of(kind).Any() || audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstEdgeFraction < 0.1 && audit.WorstJump < 100.0, audit.Table());
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, mostDays);
            return audit;
        }

        private static Dictionary<int, Vector3d> ShipsDrawn(LoopFlight f, double ut)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(ut));
            var drawn = new Dictionary<int, Vector3d>();
            foreach (ProbeGhost g in new ReplayProbe(f).Flight(ut).Where(g => g.Placed && !drawn.ContainsKey(g.Member)))
                drawn[g.Member] = g.Pos;
            f.SetUnit(built);
            return drawn;
        }

        // How fast a ship comes to the station, in m/s, of the one nearest to it.
        private double ClosingSpeed(LoopFlight f, uint station, double ut)
        {
            Dictionary<int, Vector3d> now = ShipsDrawn(f, ut), then = ShipsDrawn(f, ut + 0.5);
            Vector3d at = world.StationPos(station, ut), later = world.StationPos(station, ut + 0.5);
            int nearest = now.Keys.Where(then.ContainsKey).OrderBy(k => (now[k] - at).magnitude).First();
            return ((then[nearest] - later) - (now[nearest] - at)).magnitude / 0.5;
        }

        // catches: a flight to another planet that left its stretched stations out of its times: it came to the other planet up to 860 of its spheres of
        // influence beside it, or met the station by closing 10 to 300 km in the last minute, at 400 to 4,000 m/s.
        [Theory]
        [InlineData("D0.1", false)]
        [InlineData("D0.2", true)]
        [InlineData("M0.1 D", true)]
        [InlineData("M0.2 m D", false)]
        [InlineData("E0.2", false)]
        // Its last burn before the station is half a minute before the meeting: the slide begins in the recording before that.
        [InlineData("M0.2 D", false)]
        public void ItComesToItsStationsAsToRoundOnes(string stops, bool route)
        {
            LoopFlight f = Fly(stops, route);
            AuditResult audit = AssertMet(f, 4);
            foreach (AuditRow dock in audit.Of(LoopEventKind.Dock))
            {
                uint station = world.StationPids.OrderBy(p => ShipsDrawn(f, dock.LiveUT).Values.Min(x => (x - world.StationPos(p, dock.LiveUT)).magnitude)).First();
                foreach (double before in new[] { 120.0, 60.0, 30.0 })
                    Assert.InRange(ClosingSpeed(f, station, dock.LiveUT - before), 0.0, 50.0);
            }
            Assert.Contains(log, l => l.Contains("way in to the station:") && l.Contains("slides over from"));
        }

        // The flight from a stretched orbit round Kerbin was itself recorded at 80 m/s in the last minute.
        [Fact]
        public void FromAStretchedStationOfKerbin_ItGoesOnToTheNextPlanet() => AssertMet(Fly("K0.06 D0.05", false), 4);

        // catches: the way over to a second station begun while the ship was still on its way from the first (10 to 65 km at once); and the one
        // to a station round Kerbin, on a flight home from the Mun that the launch flies on orbits of its own (up to 112 km). The way back from
        // the first station dropped at the burn to a moon the launch is aimed at (30 to 660 km). And a wait in the low orbit before a station on
        // another tilt (up to 27 km). And two stations that go round in nearly the same time, one on a stretched orbit, that never launched;
        // on planes a little apart too, where steps of the mean time between two meetings passed by every one the path is hardly turned at.
        [Theory]
        [InlineData("K0.02 L0.02 D")]
        [InlineData("K0.1 L0.1 D")]
        [InlineData("M0.02 K0.02 D")]
        [InlineData("M0.15 K0.1 D")]
        [InlineData("K0.04 M D")]
        [InlineData("K0.1 M D")]
        [InlineData("K0.1 M0.1 D")]
        [InlineData("K0.15 L D")]
        [InlineData("K0.2 L0.2 D")]
        [InlineData("K0.15/0 L0.15/0.2 D")]
        [InlineData("K0.2/0 L0.1/3 D")]
        [InlineData("K0.15/0 L0.05/2 D")]
        public void WithTwoStationsNearHome_NothingJumps(string stops)
        {
            // Every window is flown, some 910 days apart. On planes some degrees apart the ship goes up to a year sooner, when it has both stations in
            // place, and waits docked.
            AuditResult audit = AssertMet(Fly(stops, false), 4, 1300.0);
            Assert.InRange(audit.WorstJump, 0.0, 5.0);
        }

        // catches: a ship that swings far past the station's new place and back, 70 km here and 250 km at Eve, since the two places of the station
        // are much farther apart before the meeting than at it.
        [Fact]
        public void ItGoesOverToTheStationWithoutSwingingPastIt()
        {
            LoopFlight f = Fly("D0.05", false);
            AuditRow dock = RuleAudit.Run(f, 3, f.NowUT).Of(LoopEventKind.Dock).Last();
            ReplayProbe drawn = new ReplayProbe(f), alone = new ReplayProbe(f) { OnItsOwnPath = true };
            double farthest = 0.0, fastest = 0.0;
            Vector3d last = default(Vector3d);
            for (double ut = dock.LiveUT - 3000.0; ut <= dock.LiveUT - 150.0; ut += 10.0)
            {
                ProbeGhost ship = drawn.Flight(ut).First(g => g.Placed);
                Vector3d aside = ship.Pos - alone.Flight(ut).First(g => g.Placed && g.Member == ship.Member).Pos;
                farthest = Math.Max(farthest, aside.magnitude);
                fastest = ut > dock.LiveUT - 3000.0 ? Math.Max(fastest, (aside - last).magnitude / 10.0) : 0.0;
                last = aside;
            }
            Assert.InRange(farthest, 10e3, 55e3);
            // 40 km higher all round the planet, which turns with the ship: some 120 m/s at its lowest.
            Assert.InRange(fastest, 10.0, 150.0);
        }

        // catches: the ship drawn elsewhere at once when its station is pushed while it slides, or after a load then.
        [Theory]
        [InlineData("D0.1", 200.0)]
        [InlineData("D0.1", 30.0)]
        [InlineData("M0.2 D", 250.0)]
        public void AStationPushedDuringTheSlide_MovesNoShipAtOnce(string stops, double beforeTheDock)
        {
            LoopFlight f = Fly(stops, false);
            AuditRow dock = RuleAudit.Run(f, 2, f.NowUT).Of(LoopEventKind.Dock).First();
            uint pid = world.StationPids.OrderBy(p => ShipsDrawn(f, dock.LiveUT).Values.Min(x => (x - world.StationPos(p, dock.LiveUT)).magnitude)).First();
            double now = world.ClockUT = dock.LiveUT - beforeTheDock;
            f.BuildAgain(now);
            Dictionary<int, Vector3d> was = ShipsDrawn(f, now);
            world.BurnStation(pid, now, 5.0, 0.0, 0.0);
            f.BuildAgain(now);
            foreach (KeyValuePair<int, Vector3d> ship in ShipsDrawn(f, now))
                Assert.InRange((ship.Value - was[ship.Key]).magnitude, 0.0, 100.0);
            Assert.InRange(new ShipJumps(f, now, dock.LiveUT + 60.0).Meters, 0.0, 100.0);
            double saved = world.ClockUT = dock.LiveUT - 0.5 * beforeTheDock;
            was = ShipsDrawn(f, saved);
            LoopFlight again = f.Reload(saved);
            foreach (KeyValuePair<int, Vector3d> ship in ShipsDrawn(again, saved))
                Assert.InRange((ship.Value - was[ship.Key]).magnitude, 0.0, 100.0);
        }

        // catches: a ship that waits in a low orbit for its station taken into the air or the ground on the way over to it, once a lap, as the
        // station is much lower now than it was at the recorded dock.
        [Theory]
        [InlineData("Eve", 100e3, 90e3, 150e3, 0.1)]
        // Docked with at the highest place of its orbit.
        [InlineData("Duna", 60e3, 50e3, 500e3, -0.25)]
        public void FromALowWaitingOrbit_ItStaysAboveTheAirOnTheWayOver(string body, double waits, double air, double station, double stretch)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577),
                Stop.Orbit(body, waits, 1.5), Stop.Station("S", body, station, 0.0, stretch));
            made.Name = "low";
            LoopFlight f = ForgedFlights.Play(world, made, false);
            double lowest = double.PositiveInfinity;
            foreach (AuditRow dock in RuleAudit.Run(f, 2, f.NowUT).Of(LoopEventKind.Dock))
                for (double ut = dock.LiveUT - 7000.0; ut < dock.LiveUT; ut += 10.0)
                    foreach (Vector3d p in ShipsDrawn(f, ut).Values)
                        lowest = Math.Min(lowest, (p - world.BodyPos(body, ut)).magnitude - world.Row(body).Radius);
            Assert.InRange(lowest, air, waits + 1e3);
        }

        private static double WhereInTheFlight(LoopFlight f, double ut) => FirstPassLandingTests.ShipsAt(f, ut).Values.DefaultIfEmpty(-1.0).First();

        // catches: a loop that ran at the update taken to today's timing in flight.
        [Theory]
        [InlineData("D0.1", 0.03)]
        [InlineData("D0.1", 0.7)]
        [InlineData("E0.1", 0.4)]
        public void ALoopThatRanBefore_FinishesItsShipAsItLeft(string stops, double part)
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
                Assert.Equal(WhereInTheFlight(before, ut), WhereInTheFlight(after, ut), 0);
            AssertMet(At(updatedUT, updatedUT + 2.0 * span, savedBy106: false), 3);
        }
    }
}
