using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A looped flight round the Sun that ends at a moon of its target (OrbitArrivalTurn.MoonArrival.cs), recorded
    /// and made up: at every launch the moon stands where the ship comes to it, nothing waits at the planet's edge,
    /// and a landing comes down on its recorded ground.
    /// </summary>
    [Collection("Sequential")]
    public class FarMoonArrivalTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public FarMoonArrivalTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private T Said<T>(Func<T> build)
        {
            var log = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            T made = build();
            foreach (string s in log.Where(s => s.Contains("landing turn") || s.Contains("ARRIVAL HOLD") || s.Contains("landing place")))
                output.WriteLine(s);
            return made;
        }

        private LoopFlight Looped(string name, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = name;
            f.PutInStore();
            LoopFlight l = Said(() => LoopFlight.FromStore(world, f.Name).Loop());
            foreach (Recording r in l.Committed)
                output.WriteLine(string.Format(IC, "{0} {1:F0}..{2:F0} [{3}] [{4}] {5}", r.RecordingId, r.StartUT, r.EndUT,
                    string.Join(" ", r.OrbitSegments.Select(s => s.bodyName)), string.Join(" ", r.TrackSections.Select(s => s.environment)), r.TerminalStateValue));
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private AuditResult Meets(LoopFlight l, string moon)
        {
            Assert.True(l.Unit.IsReaim);
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            AuditResult audit = Said(() => RuleAudit.Run(l));
            output.WriteLine(audit.Table());
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(moon, plan.ArrivalMoon);
            List<RuleBreak> broken = Situations.Judge(l, audit);
            Assert.True(broken.Count == 0, string.Join("\n", broken));
            return audit;
        }

        [Theory]
        [InlineData("jool-laythe-recorded", "Laythe")]
        [InlineData("jool-vall-recorded", "Vall")]
        [InlineData("jool-tylo-recorded", "Tylo")]
        public void ARecordedFlight_MeetsItsMoonAtEveryLaunch(string fixture, string moon)
            => Meets(Said(() => LoopFlight.Fixture(world, fixture).Loop()), moon);

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        [Theory]
        [InlineData("Jool", 200e6, 0.4, "Laythe", 60e3, false)]
        [InlineData("Jool", 200e6, 2.0, "Tylo", 40e3, false)]
        [InlineData("Jool", 200e6, 0.4, "Laythe", 60e3, true)]
        [InlineData("Jool", 200e6, 0.4, "Vall", 40e3, true)]
        [InlineData("Jool", 200e6, 0.4, "Tylo", 40e3, true)]
        [InlineData("Jool", 0.0, 0.0, "Tylo", 40e3, false)]
        [InlineData("Jool", 0.0, 0.0, "Tylo", 40e3, true)]
        [InlineData("Jool", 0.0, 0.0, "Laythe", 60e3, true)]
        public void AMadeUpFlight_MeetsItsMoonAtEveryLaunch(string planet, double park, double laps, string moon, double height, bool lands)
        {
            var stops = new List<Stop> { Pad };
            if (laps > 0.0) stops.Add(Stop.Orbit(planet, park, laps));
            stops.Add(Stop.Orbit(moon, height, 2));
            if (lands) stops.Add(Stop.Ground(moon));
            LoopFlight l = Looped("to " + moon, stops.ToArray());
            AuditResult audit = Meets(l, moon);
            if (lands)
                Assert.True(audit.Of(LoopEventKind.Landing).Count() == 5 && audit.Worst(LoopEventKind.Landing) < 1.0);
        }
    }
}
