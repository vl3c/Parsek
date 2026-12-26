using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights from a moon straight to a station round its planet, with no orbit before the dock (docs/dev/route-and-loop-rules.md
    /// section 6; todo MOON-TO-PLANET-STATION-ONCE-A-LAP): the ship leaves wherever the moon stands, and docks where its turned way
    /// crosses the station's orbit. On made-up flights, played through the product and measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class MoonToPlanetStationTests : IDisposable
    {
        private const double Day = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public MoonToPlanetStationTests()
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

        private LoopFlight Play(bool route, params Stop[] stops)
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private static double MeanDays(LoopFlight f)
        {
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 13);
            return (at[12].UT - at[0].UT) / 12.0 / Day;
        }

        private static void AssertInPlace(AuditResult audit, int launches)
        {
            Assert.Equal(launches, audit.Launches.Count);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Dock, LoopEventKind.Liftoff })
                Assert.True(audit.Worst(kind) < 50.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 50.0, audit.Table());
            Assert.All(audit.Launches, l => Assert.True(l.Missing.Count == 0 && l.Unplaced.Count == 0 && !l.OutOfOrder, audit.Table()));
        }

        // catches: a loop or route that waits until the moon stands about where it stood in the recording (once per lap of it:
        // every 6.4 days from the Mun, every 50 from Minmus), and one that flies more often but docks beside its station.
        [Theory]
        [InlineData("Mun", false, 0.0, 2.1)]
        [InlineData("Mun", true, 0.0, 2.1)]
        [InlineData("Mun", false, double.NaN, 2.1)]
        [InlineData("Mun", false, 5.0, 2.1)]
        [InlineData("Mun", true, 10.0, 4.0)]
        [InlineData("Minmus", false, 0.0, 15.0)]
        [InlineData("Minmus", false, 20.0, 15.0)]
        [InlineData("Minmus", false, double.NaN, 16.0)]
        [InlineData("Minmus", true, double.NaN, 16.0)]
        public void AShipLeaves_WhereverTheMoonStands(string moon, bool route, double stationTilt, double mostDays)
        {
            LoopFlight f = Play(route, moon == "Mun" ? Stop.Station("M", "Mun", 20e3) : Stop.AtBase("M", "Minmus", 0.0, 10.0),
                Stop.Station("K", "Kerbin", 150e3, stationTilt));
            Assert.Contains(log, l => l.Contains("method=moon-station"));
            AssertInPlace(RuleAudit.Run(f, 8), 8);
            double days = MeanDays(f);
            Assert.True(days < mostDays, "a launch every " + days.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " days");
        }

        // catches: a pass that counts only when the station is there within the second or two it may be late by, on a coast
        // that is made to last until the pass anyway. A moon on a stretched orbit runs up to half a minute ahead of its mean
        // turn or behind it, and the pass with it: Ike station to Duna station every 56 hours, the far moons of Jool up to 60 days.
        [Theory]
        [InlineData("Ike station > Duna station", false, 8.0)]
        [InlineData("Ike station > Duna station", true, 8.0)]
        [InlineData("Pol station > Jool station", false, 60.0)]
        [InlineData("Bop base > Jool station", false, 60.0)]
        [InlineData("Gilly station > Eve station", true, 60.0)]
        [InlineData("Mun station > Kerbin station", false, 12.0)]
        public void AShipFromAMoonOnAStretchedOrbit_LeavesForEveryPassItsCoastReaches(string name, bool route, double mostHours)
        {
            LoopFlight f = ForgedFlights.Play(world, SimulatorGame.Forge(world, SimulatorGame.Trips().First(t => t.Name == name)), route);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, 8);
            AssertInPlace(audit, 8);
            Assert.True(audit.WorstEdgeFraction < 1e-3, audit.Table());
            double hours = MeanDays(f) * Day / 3600.0;
            Assert.True(hours < mostHours, "a launch every " + hours.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " hours");
        }

        // catches: a high station met where it stands so far beside the turned path, or goes off so far from it while the ship is
        // docked, that the ship cannot be handed back to its own path as it leaves: it jumped 56 and 76 km ten seconds after the undock.
        [Theory]
        [InlineData("Minmus", 0.0, 55.0)]
        [InlineData("Mun", 2.0, 7.5)]
        public void AShipThatLeavesTheHighStationAgain_IsOnItsOwnPath(string moon, double stationTilt, double mostDays)
        {
            LoopFlight f = Play(false, Stop.Station("A", "Kerbin", 150e3), Stop.Station("M", moon, 50e3), Stop.Station("C", "Kerbin", 500e3, stationTilt));
            Assert.Contains(log, l => l.Contains("home=[station on the path turned with the moon"));
            AuditResult audit = RuleAudit.Run(f, 6);
            AssertInPlace(audit, 6);
            Assert.True(audit.LongestSpacing < mostDays * Day, audit.Table());
        }

        // catches: a flight that comes to the moon from an orbit round the planet, whose way out is aimed at the moon and then
        // drawn turned into the orbit of the tilted station it ends at, hundreds of km beside the moon.
        [Theory]
        [InlineData(true, 0.0)]
        [InlineData(true, 5.0)]
        [InlineData(true, 10.0)]
        [InlineData(false, 5.0)]
        [InlineData(false, 10.0)]
        public void AShipThatCameFromAnOrbitRoundThePlanet_StillMeetsTheMoon(bool lands, double stationTilt)
        {
            LoopFlight f = Play(false, Stop.Orbit("Kerbin", 100e3, 3), lands ? Stop.Ground("Mun") : Stop.Orbit("Mun", 30e3, 2),
                Stop.Station("K", "Kerbin", 150e3, stationTilt));
            AuditResult audit = RuleAudit.Run(f, 8);
            Assert.True(audit.WorstEdgeFraction < 1e-3 && audit.WorstJump < 50.0,
                string.Join("\n", log.Where(l => l.Contains("to its station: ") || l.Contains("Launch plan")).Distinct().Take(3)) + "\n" + audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Dock) < 50.0, audit.Table());
        }
    }
}
