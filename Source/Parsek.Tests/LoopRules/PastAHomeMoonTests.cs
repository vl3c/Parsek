using System;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that pass the Mun or Minmus, or stop there, on the way to another planet
    /// (docs/dev/route-and-loop-rules.md section 12, "no jump"): the coasts to and from that moon, and the one to the moon the
    /// flight ends at, go to where each of them is.</summary>
    [Collection("Sequential")]
    public class PastAHomeMoonTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;

        public PastAHomeMoonTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // "pad", "f:Mun" (passes it), "g:Gilly" (its ground), "o:Ike:20" (three laps of an orbit there), or a station "K:Kerbin:150": its name, its body and its height in km.
        private static Stop StopAt(string at)
        {
            string[] said = at.Split(':');
            double Height() => double.Parse(said[2], CultureInfo.InvariantCulture) * 1e3;
            return at == "pad" ? Stop.Ground("Kerbin", -0.0972, -74.5577) : said[0] == "f" ? Stop.FlyBy(said[1], 20e3) : said[0] == "g" ? Stop.Ground(said[1])
                : said[0] == "o" ? Stop.Orbit(said[1], Height(), 3) : Stop.Station(said[0], said[1], Height(), 0.0);
        }

        private LoopFlight Fly(string stops, bool route = false)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops.Split(' ').Select(StopAt).ToArray());
            made.Name = stops;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: a step at the edge. Of 9.9 times the size of the Mun's space on the way to Gilly, which was timed for the planets alone; of 105
        // to 277 times Gilly's where its way in leads past it, after a stop near home; of 0.1 to 0.5 of the Mun's space and 3 times Minmus' after a
        // station or an orbit round Kerbin; of 0.18 of Ike's at the end. And a flight that leaves so much more seldom for it.
        [Theory]
        [InlineData("pad f:Mun g:Gilly", false, 6, 800.0)]
        [InlineData("pad f:Mun o:Gilly:10", false, 4, 800.0)]
        [InlineData("pad f:Mun S:Gilly:10", true, 4, 800.0)]
        [InlineData("pad f:Mun o:Eve:200 g:Gilly", false, 4, 800.0)]
        [InlineData("pad o:Minmus:20 o:Gilly:10", false, 4, 1900.0)]
        [InlineData("pad g:Minmus g:Gilly", false, 6, 1450.0)]
        [InlineData("pad M:Mun:20 g:Gilly", false, 6, 1750.0)]
        [InlineData("pad g:Minmus o:Gilly:10", false, 17, 1450.0)]
        [InlineData("pad M:Mun:20 g:Pol", false, 4, 2350.0)]
        [InlineData("K:Kerbin:150 f:Mun o:Duna:100", false, 4, 950.0)]
        [InlineData("pad K:Kerbin:150 f:Mun g:Duna", false, 4, 950.0)]
        [InlineData("pad K:Kerbin:150 f:Minmus o:Duna:100", false, 4, 960.0)]
        [InlineData("o:Kerbin:100 f:Minmus o:Duna:100", false, 4, 960.0)]
        [InlineData("pad f:Mun o:Ike:20", false, 4, 950.0)]
        [InlineData("pad f:Mun I:Ike:20 g:Duna", true, 4, 950.0)]
        public void NoLaunchStepsAtAnEdge(string stops, bool route, int launches, double mostDays)
        {
            AuditResult audit = RuleAudit.Run(Fly(stops, route), launches);
            Assert.Equal(launches, audit.Launches.Count);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Liftoff, LoopEventKind.Landing, LoopEventKind.Dock, LoopEventKind.Undock })
                Assert.True(!audit.Of(kind).Any() || audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstEdgeFraction < 0.01 && audit.WorstJump < 100.0, audit.Table());
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, mostDays);
        }

        // catches: a loop that left only every 2,000 to 6,900 days once a second ship parted after the Mun: that ship's way begins past it, and
        // no other way in to the last moon was looked for.
        [Theory]
        [InlineData("pad f:Mun g:Gilly", "Kerbin", 800.0)]
        [InlineData("pad f:Mun o:Eve:200 g:Gilly", "Sun", 700.0)]
        public void WithAShipLetGoAfterTheMun_ItLeavesAsOften(string stops, string inSpaceOf, double meanDays)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops.Split(' ').Select(StopAt).ToArray());
            made.Name = stops;
            var coast = made.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == inSpaceOf).OrderByDescending(p => p.EndUT - p.StartUT).First();
            LandingCompanionTests.LetGo(made, 0.5 * (coast.StartUT + coast.EndUT));
            LoopFlight f = ForgedFlights.Play(world, made, route: false);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, 8);
            Assert.Equal(8, audit.Launches.Count);
            Assert.True(audit.WorstEdgeFraction < 0.01 && audit.WorstJump < 100.0, audit.Table());
            Assert.InRange((audit.Launches[7].LaunchUT - audit.Launches[0].LaunchUT) / 7.0 / DaySeconds, 0.0, meanDays);
        }

        // catches: the flown flight past the Mun to Gilly stepped 8.6 spheres behind the Mun and waited four days at Eve's edge.
        [Fact]
        public void TheFlownFlightToGilly_MeetsTheMunEveAndGilly()
        {
            AuditResult audit = RuleAudit.Run(LoopFlight.Fixture(world, "eve-gilly-recorded").Loop(), 12);
            Assert.Equal(12, audit.Launches.Count);
            Assert.True(audit.WorstEdgeFraction < 0.01 && audit.WorstJump < 100.0, audit.Table());
            Assert.DoesNotContain(audit.Launches, l => l.Waits.Any(w => w.Where == WaitWhere.Edge && w.Seconds > 10.0));
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, 850.0);
        }

        // catches: the ship on its way at the update from 1.0.6 put onto the new times in the middle of its flight.
        [Theory]
        [InlineData("pad f:Mun g:Gilly", 0.03)]
        [InlineData("pad f:Mun g:Gilly", 0.6)]
        [InlineData("pad f:Mun o:Ike:20", 0.5)]
        [InlineData("K:Kerbin:150 f:Mun o:Duna:100", 0.01)]
        [InlineData("pad o:Kerbin:120 f:Minmus o:Duna:100", 0.4)]
        public void TheShipUnderWayAtTheUpdate_FinishesAsItStarted(string stops, double part)
        {
            LoopFlight f = Fly(stops);
            double onUT = f.Mission.LoopAnchorUT, span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT, bool savedBy106 = true)
            {
                f.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = f.Reload(loadUT, savedByThisBuild: !savedBy106);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            double leftUT = LaunchTable.First(before.Unit.EarlierRun?.Unit ?? before.Unit, 3)[2].UT, updatedUT = leftUT + part * span;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.9 * span; ut += span / 97.0)
                Assert.Equal(FirstPassLandingTests.ShipsAt(before, ut).Values.First(), FirstPassLandingTests.ShipsAt(after, ut).Values.First(), 0);
            AuditResult audit = RuleAudit.Run(At(updatedUT, updatedUT + 2.0 * span, savedBy106: false), 6);
            AuditLaunch[] now = audit.Launches.Where(l => l.LaunchUT > leftUT + 1.0).ToArray();
            Assert.True(now.Length >= 2, audit.Table());
            foreach (AuditLaunch launch in now)
                Assert.True(audit.Of(LoopEventKind.Edge).Where(r => r.Launch == launch.Cycle).Max(r => r.SphereFraction) < 0.01, audit.Table());
        }
    }
}
