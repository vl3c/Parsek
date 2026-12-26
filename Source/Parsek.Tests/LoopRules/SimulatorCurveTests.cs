using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Whether the page draws a ship of today's game where the game has it: the curve through the points of a trip's <c>way</c> against
    /// the game's own replay, at many instants of every part of the first launch.
    /// </summary>
    [Collection("Sequential")]
    public class SimulatorCurveTests
    {
        // Of the ship's distance from the body, and in metres for what is close to it.
        private const double Share = 0.0075, Meters = 500.0;

        // catches: a part drawn standing still where the ship flies on (Pol station to Vall station), a bend between two points that is
        // drawn past, and a ship drawn where the game shows none (the docks at the Duna station).
        [Theory]
        [InlineData("Pol station > Vall station", true)]
        [InlineData("Pol station > Vall station", false)]
        [InlineData("Bop base > Duna station", true)]
        [InlineData("KSC > Mun base", false)]
        [InlineData("Eve station > Minmus base", true)]
        [InlineData("Eeloo station > Dres base", false)]
        public void ThePage_DrawsTheShipWhereTheGameHasIt(string trip, bool route)
        {
            List<SimulatorGame.CurveOff> all = SimulatorGame.CurveOffs(SimulatorGame.Trips().Single(e => e.Name == trip), route, 40);
            Assert.NotEmpty(all);
            Assert.True(all.TrueForAll(o => o.Meters >= 0.0 && o.Meters <= Share * o.Radius + Meters), string.Join("\n", all
                .Where(o => !(o.Meters >= 0.0 && o.Meters <= Share * o.Radius + Meters)).Take(20)
                .Select(o => o.Kind + " " + o.Body + " at " + o.At + ": " + (o.Meters == -1.0 ? "not drawn on the page" : o.Meters == -2.0 ? "not drawn in the game" : o.Meters / 1e3 + " km off"))));
        }

        // catches: a curve that is drawn on over the time the ship is out of sight, or that ends before it.
        [Theory]
        [InlineData(0.0, true, 100.0)]
        [InlineData(200.0, true, 200.0)]
        [InlineData(399.0, true, 200.0)]
        [InlineData(500.0, false, 0.0)]
        [InlineData(600.0, true, 300.0)]
        [InlineData(1000.0, true, 300.0)]
        public void TheCurve_StopsWhereTheShipIsNotDrawn(double share, bool drawn, double km)
        {
            Assert.Equal(drawn, SimulatorGame.Curve(new[] { 0.0, 100, 0, 200, 200, 0, 390, 200, 0, 400, -1, 0, 600, 300, 0, 1000, 300, 0 }, share, out double r, out _));
            Assert.Equal(km * 1e3, r, 0);
        }

        // catches: a way that ends out of sight and goes on to its end on the page.
        [Fact]
        public void ACurveThatEndsOutOfSight_StaysOut()
            => Assert.False(SimulatorGame.Curve(new[] { 0.0, 100, 0, 200, 200, 0, 400, -1, 0 }, 700.0, out _, out _));
    }
}
