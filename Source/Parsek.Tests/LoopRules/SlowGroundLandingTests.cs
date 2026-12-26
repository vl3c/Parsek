using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops and supply routes straight down to a planet that turns too slowly to wait for (Moho). The recorded way in stands
    /// over its landing place at every window, so a path from the other side ends in a jump at the edge of the planet's space.
    /// A window takes a path from the right side where one is within the time and price of rule G7.
    /// </summary>
    [Collection("Sequential")]
    public class SlowGroundLandingTests : IDisposable
    {
        private const int Launches = 12;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public SlowGroundLandingTests(ITestOutputHelper output)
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

        // catches: windows flown from the side the landing place is not on (4 of the first 8 jumped, corners up to 149 degrees),
        // a window given up to avoid it, and a landing off its spot.
        [Theory]
        [InlineData("kerbin-moho-direct-landing", false)]
        [InlineData("kerbin-moho-direct-base", false)]
        [InlineData("kerbin-moho-direct-base", true)]
        public void AWindowComesInOnTheSideOfItsLandingPlace(string name, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, Launches);
            output.WriteLine(audit.Table());
            List<AuditRow> into = audit.Of(LoopEventKind.Edge).Where(r => r.Event.Body == "Moho").ToList();
            Assert.Equal(Launches, into.Count);
            List<AuditRow> jump = into.Where(r => r.SphereFraction >= Situations.EdgeStepSpheres).ToList();
            output.WriteLine(jump.Count + " jump: " + string.Join(" ", into.Select(r => r.CornerDeg.ToString("F0"))));
            Assert.InRange(jump.Count, 0, 2);
            Assert.True(into.Except(jump).All(r => r.CornerDeg <= 90.0));
            Assert.InRange(audit.Worst(LoopEventKind.Landing), 0.0, 5.0);
            double a = world.Bodies.OrbitPeriod("Kerbin"), b = world.Bodies.OrbitPeriod("Moho"), window = 1.0 / Math.Abs(1.0 / a - 1.0 / b);
            Assert.InRange((audit.Launches.Last().LaunchUT - audit.Launches[0].LaunchUT) / (Launches - 1.0), 0.95 * window, 1.05 * window);
        }
    }
}
