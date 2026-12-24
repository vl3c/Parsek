using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights past other planets that dock with a station at the end or on the way: every launch finds the station where the
    /// flight had it, exactly, as it finds the ground of a landing.
    /// </summary>
    [Collection("Sequential")]
    public class TourDockTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public TourDockTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // catches: a flight past Eve to a station round Duna timed by its first part alone, its dock hundreds of km off.
        [Theory]
        [InlineData("kerbin-past-eve-duna-station", false)]
        [InlineData("kerbin-past-eve-duna-station", true)]
        public void PastEveToAStation_DocksAtEveryLaunch(string flight, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, flight, route);
            AuditResult audit = RuleAudit.Run(f, 2);
            foreach (string said in log.Where(l => l.Contains("tour") || l.Contains("launch worked out") || l.Contains("MissionLoopUnit")).Distinct().Take(25))
                output.WriteLine(said);
            output.WriteLine(audit.Table());
            Assert.True(f.Unit.DrawsEachLaunch, "is not aimed as a whole");
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.InRange(audit.WorstJump, 0.0, Situations.JumpMeters);
        }
    }
}
