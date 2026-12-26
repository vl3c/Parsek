using System;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops from home to a station or a base at a moon of another planet and home again, and from such a base to home and back:
    /// every launch aims both its way to the moon and its way back from it (docs/dev/route-and-loop-rules.md, "A flight that comes
    /// home").
    /// </summary>
    [Collection("Sequential")]
    public class FarMoonThereAndBackTests : IDisposable
    {
        private const double KerbinDay = 21600.0;

        private readonly ITestOutputHelper output;

        public FarMoonThereAndBackTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
        }

        // A station without a tilt asked for stands in the plane the ship comes in on.
        private static Stop There(string body, double altitude, double tilt = double.NaN)
            => altitude > 0.0 ? Stop.Station("There", body, altitude, tilt) : Stop.AtBase("There", body);

        private void MeetsEverything(int launches, double longestDays, params Stop[] stops)
        {
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            made.Name = "there and back";
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, launches);
            string said = audit.Table();
            output.WriteLine(said);
            Assert.True(audit.Rows.All(r => r.Reason == null), said);
            Assert.True(audit.WorstEdgeFraction < 1e-4 && audit.WorstJump < 100.0, said);
            Assert.True(audit.Rows.All(r => r.Event.Kind != LoopEventKind.Edge || r.CornerDeg < 40.0), said);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0, said);
            Assert.True(audit.LongestSpacing < longestDays * KerbinDay, said);
        }

        // catches: the way to the moon and the way back turned with the moon but not aimed: the ship jumped by up to 1.8 Mm where it
        // came in at the moon and docked up to 1,400 km from the station.
        [Theory]
        [InlineData("Ike", 100e3, 2000.0)]
        [InlineData("Gilly", 25e3, 3600.0)]
        [InlineData("Laythe", 200e3, 3900.0)]
        [InlineData("Tylo", 200e3, 3900.0)]
        [InlineData("Pol", 50e3, 3900.0)]
        [InlineData("Ike", 0.0, 2000.0)]
        [InlineData("Pol", 0.0, 6000.0)]
        public void FromHome_AndHomeAgain(string body, double altitude, double longestDays)
        {
            MeetsEverything(3, longestDays, Stop.Ground("Kerbin"), There(body, altitude), Stop.Ground("Kerbin"));
        }

        // catches: a station whose orbit is tilted more than some half a degree refused, for the moon comes back into place about
        // Duna's pole and the station about its own axis.
        [Theory]
        [InlineData("Ike", 100e3, 3.0, 3000.0)]
        [InlineData("Ike", 100e3, 30.0, 4000.0)]
        [InlineData("Vall", 100e3, 10.0, 3900.0)]
        public void FromHome_ToATiltedStation_AndHomeAgain(string body, double altitude, double tilt, double longestDays)
        {
            MeetsEverything(3, longestDays, Stop.Ground("Kerbin"), There(body, altitude, tilt), Stop.Ground("Kerbin"));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(100e3)]
        public void FromIke_AndBackToIt(double altitude)
        {
            Stop start = altitude > 0.0 ? There("Ike", altitude) : Stop.Ground("Ike");
            MeetsEverything(3, 5000.0, start, Stop.Ground("Kerbin"), There("Ike", altitude));
        }
    }
}
