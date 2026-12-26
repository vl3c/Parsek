using System;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops that come home and dock with a depot on the ground, which the loop leaves again after a stay it shortens
    /// (docs/dev/route-and-loop-rules.md, "A flight that comes home"): they are timed like the same flight that only lands.
    /// </summary>
    [Collection("Sequential")]
    public class HomeToADepotTests : IDisposable
    {
        private const int Launches = 5;

        private readonly ITestOutputHelper output;

        public HomeToADepotTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
        }

        private static Stop There(string body, double altitude)
            => altitude > 0.0 ? Stop.Station("There", body, altitude) : Stop.AtBase("There", body);

        private AuditResult Fly(string name, Func<Stop> there, bool depot)
        {
            LoopFlight.ResetProduct();
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin"), there(),
                depot ? Stop.AtBase("Depot", "Kerbin") : Stop.Ground("Kerbin"));
            made.Name = name;
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, Launches);
            output.WriteLine(audit.Table());
            return audit;
        }

        // catches: a loop whose shortened stay at the depot switched its aiming off. To Duna and back it was up to 860 radii off
        // at Duna's edge and jumped on its way down at home; to a Kerbin station and back it left every four days.
        [Theory]
        [InlineData("Kerbin", 200e3)]
        [InlineData("Kerbin", 1000e3)]
        [InlineData("Duna", 0.0)]
        [InlineData("Duna", 200e3)]
        [InlineData("Mun", 50e3)]
        [InlineData("Minmus", 0.0)]
        public void ALoopHomeToADepot_FliesLikeOneThatLandsThere(string body, double altitude)
        {
            string there = string.Format(CultureInfo.InvariantCulture, "{0} {1:F0}", body, altitude);
            AuditResult lands = Fly("lands from " + there, () => There(body, altitude), false), docks = Fly("docks from " + there, () => There(body, altitude), true);
            string said = string.Format(CultureInfo.InvariantCulture, "{0}: gap {1:F0} s, landing only {2:F0} s, jump {3:F1} m, edge {4:F5}\n{5}",
                there, docks.LongestSpacing, lands.LongestSpacing, docks.WorstJump, docks.WorstEdgeFraction, docks.Table());
            Assert.True(docks.Launches.Count == Launches && docks.Rows.All(r => r.Reason == null), said);
            Assert.True(docks.WorstEdgeFraction < Situations.EdgeStepSpheres && docks.WorstJump < 5.0, said);
            Assert.True(docks.Worst(LoopEventKind.Dock) < 5.0 && docks.Worst(LoopEventKind.Landing) < 5.0, said);
            Assert.True(docks.LongestSpacing < Math.Max(21600.0, 1.2 * lands.LongestSpacing), said);
        }

        // catches: launches that wait in low orbit first played the whole stay at the depot, while the next launch was spaced for
        // the short one: every ship vanished at the depot, 3,070 s before its end.
        [Theory]
        [InlineData("Kerbin", 90e3, 150e3)]
        [InlineData("Mun", 30e3, 200e3)]
        public void ALongStayAtTheDepot_IsCutAlsoAfterAWaitInLowOrbit(string body, double lowOrbit, double station)
        {
            LoopFlight.ResetProduct();
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground(body), Stop.Orbit(body, lowOrbit, 3.0),
                Stop.Station("There", body, station, ecc: 0.4), Stop.AtBase("Depot", body, waitSeconds: 3600.0));
            made.Name = "a long stay on " + body;
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, Launches);
            Assert.True(audit.Launches.Count == Launches && audit.Launches.All(l => l.Missing.Count == 0 && l.Waits.Last(w => w.Where == WaitWhere.Docked).Seconds < 30.0), audit.Table());
            Assert.True(audit.Rows.All(r => r.Reason == null) && audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Landing) < 5.0, audit.Table());
        }
    }
}
