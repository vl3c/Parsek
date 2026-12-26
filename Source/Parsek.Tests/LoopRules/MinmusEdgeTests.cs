using System;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights from a base on Minmus or a station round it to another planet, every ship under way: none steps aside at the edge of
    /// Minmus' space or of Kerbin's (docs/dev/route-and-loop-rules.md sections 10 and 16).
    /// </summary>
    [Collection("Sequential")]
    public class MinmusEdgeTests : IDisposable
    {
        private const int Launches = 3;

        private readonly ITestOutputHelper output;

        public MinmusEdgeTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
        }

        // catches: what was flown at Minmus turned about its pole and the path past it about its tilted orbit: up to 220 km between
        // the two at the edge, and on one trip (the station to a Dres base) a launch that jumped by Kerbin's whole space.
        [Theory]
        [InlineData("Minmus base > Eve base", false)]
        [InlineData("Minmus base > Duna station", true)]
        [InlineData("Minmus station > Gilly station", false)]
        [InlineData("Minmus station > Dres base", false)]
        [InlineData("Minmus station > Dres station", true)]
        [InlineData("Minmus base > Bop base", false)]
        public void NoShipStepsAsItLeaves(string trip, bool route)
        {
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight made = SimulatorGame.Forge(world, SimulatorGame.Trips().Single(t => t.Name == trip));
            made.Name = trip;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            for (int ship = 0; ship < f.Ships; ship++)
            {
                AuditResult audit = RuleAudit.Run(ship == 0 ? f : f.FurtherShip(ship), Launches);
                string said = string.Format(CultureInfo.InvariantCulture, "{0} route={1} ship={2}\n{3}", trip, route, ship, audit.Table());
                output.WriteLine(said);
                AuditRow[] leaves = audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && !r.Event.Entering && r.Event.Body != "Sun").ToArray();
                Assert.True(leaves.Length == 2 * Launches && leaves.All(r => r.Reason == null && r.SphereFraction < 1e-4 && r.CornerDeg < 40.0), said);
                Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0, said);
            }
        }

        // catches: the one launch in twelve whose way to Jool is one steep arc: laid flat, it led to Jool's centre, and the ship was
        // in no place when it should have docked.
        [Theory]
        [InlineData("Minmus station > Jool station", false)]
        [InlineData("Minmus base > Jool station", true)]
        public void TheLaunchOnASteepArc_MeetsItsStation(string trip, bool route)
        {
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight made = SimulatorGame.Forge(world, SimulatorGame.Trips().Single(t => t.Name == trip));
            made.Name = trip;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, 1, 4.2e8);
            string said = audit.Table();
            output.WriteLine(said);
            Assert.True(audit.Rows.All(r => r.Reason == null) && audit.Launches.Count == 1 && audit.WorstEdgeFraction < 1e-4, said);
            Assert.True(audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge).All(r => r.CornerDeg < 40.0), said);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0, said);
        }
    }
}
