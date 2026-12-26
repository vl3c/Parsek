using System;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Windows whose way round the Sun goes next to half way round: the plane through both ends stands steeply there, and the ship
    /// still leaves in its direction (docs/dev/route-and-loop-rules.md section 8).
    /// </summary>
    [Collection("Sequential")]
    public class SteepWindowTests : IDisposable
    {
        private const int Launches = 2;

        private readonly ITestOutputHelper output;

        public SteepWindowTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
        }

        // catches: a path standing 90.6 degrees off the reference plane taken for one flown backwards, where the moon's planet goes
        // round tilted: that window flew for another time than its launch was turned for, and the ship left as recorded.
        [Theory]
        [InlineData("Mun base > Laythe station", "Kerbin")]
        [InlineData("Bop station > Dres station", "Jool")]
        [InlineData("Bop base > Dres station", "Jool")]
        public void EveryShipLeavesTheMoonsPlanetInItsDirection(string trip, string planet)
        {
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight made = SimulatorGame.Forge(world, SimulatorGame.Trips().Single(t => t.Name == trip));
            made.Name = trip;
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            for (int ship = 0; ship < f.Ships; ship++)
            {
                AuditResult audit = RuleAudit.Run(ship == 0 ? f : f.FurtherShip(ship), Launches);
                string said = string.Format(CultureInfo.InvariantCulture, "{0} ship={1}\n{2}", trip, ship, audit.Table());
                output.WriteLine(said);
                AuditRow[] leaves = audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && !r.Event.Entering && r.Event.Body == planet).ToArray();
                Assert.True(leaves.Length == Launches && leaves.All(r => r.Reason == null && r.SphereFraction < Situations.EdgeStepSpheres && r.CornerDeg < 60.0), said);
            }
        }
    }
}
