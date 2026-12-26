using System;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights to a moon of another planet that must wait until the moon, its ground or a station stands as recorded, on every
    /// ship that is under way at once: none jumps as it enters the planet's space (docs/dev/route-and-loop-rules.md section 8).
    /// </summary>
    [Collection("Sequential")]
    public class LateArrivalTests : IDisposable
    {
        private const int Launches = 3;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public LateArrivalTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        // catches: a window that first took a path arriving days later and then had to look for another one, which kept that
        // path but not its clock: the ship was drawn up to 36 radii off (Eeloo station, Dres base). And a flight longer than
        // four windows left without the spare time to wait for the moon, whose every launch ended at the planet's middle,
        // one radius off (Eeloo base).
        [Theory]
        [InlineData("Eeloo station > Minmus base", false)]
        [InlineData("Eeloo station > Minmus station", true)]
        [InlineData("Dres base > Gilly base", true)]
        [InlineData("Eeloo base > Gilly base", true)]
        [InlineData("Eeloo base > Gilly base", false)]
        [InlineData("Vall station > Minmus base", true)]
        public void NoShipJumpsAsItArrives(string trip, bool route)
        {
            Stop[] stops = SimulatorGame.Trips().First(t => t.Name == trip).Stops();
            string planet = world.ParentOf(stops[stops.Length - 1].Body);
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            made.Name = trip;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            for (int ship = 0; ship < f.Ships; ship++)
            {
                AuditResult audit = RuleAudit.Run(ship == 0 ? f : f.FurtherShip(ship), Launches);
                string said = string.Format(CultureInfo.InvariantCulture, "{0} route={1} ship={2} edge {3:F5}\n{4}", trip, route, ship, audit.WorstEdgeFraction, audit.Table());
                output.WriteLine(said);
                AuditRow[] arrivals = audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && r.Event.Entering && r.Event.Body == planet).ToArray();
                Assert.True(arrivals.Length == Launches && arrivals.All(r => r.Reason == null && r.SphereFraction < Situations.EdgeStepSpheres), said);
                Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0, said);
            }
        }
    }
}
