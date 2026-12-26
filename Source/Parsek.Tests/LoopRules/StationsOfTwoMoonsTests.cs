using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights between the stations of two moons (docs/dev/route-and-loop-rules.md section 7; todo STATIONS-OF-TWO-MOONS-SELDOM):
    /// a ship leaves whenever the turned parts and the bent coasts fit, not only as a station passes the path as recorded.
    /// On the simulator's own examples, played through the product and measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class StationsOfTwoMoonsTests : IDisposable
    {
        private const double Day = 21600.0;
        private readonly List<string> log = new List<string>();

        public StationsOfTwoMoonsTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // catches: launches only at the steps of one station's lap, of which few fit (Hale to Ovok: every 189 days on average), a
        // small step that docks beside a station, and small steps for a flight that launches often without them.
        [Theory]
        [InlineData("Hale station to Ovok station", false, true, 60.0)]
        [InlineData("Hale station to Ovok station", true, true, 60.0)]
        [InlineData("Mun station to Minmus station", true, false, 30.0)]
        public void AShipLeaves_WheneverBothStationsFit(string name, bool route, bool smallSteps, double mostDays)
        {
            SimulatorGame.Example e = SimulatorGame.Examples().First(x => x.Name == name);
            using (LoopWorld world = e.OuterPlanets ? OuterPlanetsTable.World() : LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, SimulatorGame.Forge(world, e), route);
                Assert.True(f.Refusal == null, f.Refusal);
                Assert.Equal(smallSteps, log.Any(l => l.Contains(" smallSteps ")));
                AuditResult audit = RuleAudit.Run(f, 8);
                Assert.Equal(8, audit.Launches.Count);
                foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Dock })
                    Assert.True(audit.Worst(kind) < 50.0, kind + "\n" + audit.Table());
                Assert.True(audit.WorstJump < 50.0, audit.Table());
                List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 13);
                double days = (at[12].UT - at[0].UT) / 12.0 / Day;
                Assert.True(days < mostDays, "a launch every " + days.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " days");
            }
        }
    }
}
