using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight past planets that passes a moon and touches the ground of its planet, where the moon goes round with that ground
    /// (Ike at Duna): the days suit the ground, the coasts to and from the moon make up for the rest
    /// (<see cref="Reaim.TourPlan.MoonBesideTheGround"/>). Rules file: no step at a moon.
    /// </summary>
    [Collection("Sequential")]
    public class MoonBesideTheGroundTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public MoonBesideTheGroundTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static Stop[] Stops(string name)
        {
            switch (name)
            {
                case "past-ike-and-back": return new[] { Pad, Stop.FlyBy("Ike", 20e3), Stop.Ground("Duna"), Stop.Ground("Kerbin") };
                case "past-eve-and-ike": return new[] { Pad, Stop.FlyBy("Eve", 120e3), Stop.FlyBy("Ike", 20e3), Stop.Ground("Duna") };
                default: return new[] { Pad, Stop.FlyBy("Eve", 120e3), Stop.FlyBy("Ike", 60e3), Stop.Ground("Duna") };
            }
        }

        private LoopFlight Loop(string name, double notBeforeUT)
        {
            ForgedFlight f = FlightForge.Forge(world, notBeforeUT, false, Stops(name));
            f.Name = name;
            f.PutInStore();
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = LoopFlight.FromStore(world, name).Loop();
            Assert.Null(l.Refusal);
            return l;
        }

        private static double EdgeOf(AuditResult audit, AuditLaunch launch)
            => audit.Of(LoopEventKind.Edge).Where(r => r.Launch == launch.Cycle).Max(r => r.SphereFraction);

        // catches: a launch that comes to the moon's edge where the moon is not, or that lands off the spot to meet it.
        [Theory]
        [InlineData("past-ike-and-back", 1e5)]
        [InlineData("past-eve-and-ike", 1e5)]
        [InlineData("past-eve-and-far-past-ike", 3e7)]
        public void EveryLaunchMeetsTheMoon_AndLandsOnItsSpot(string name, double notBeforeUT)
        {
            AuditResult audit = RuleAudit.Run(Loop(name, notBeforeUT), 3);
            Assert.Contains(log, x => x.Contains(" tour=") && x.Contains("moonBesideTheGround=aimed "));
            Assert.True(audit.Launches.Count == 3 && audit.WorstEdgeFraction < 0.001 && audit.WorstJump < 200.0
                && audit.Worst(LoopEventKind.Landing) < 5.0, audit.Table());
        }

        // catches: a loop that ran at the update and whose launches of then are flown on the new coasts; one that stays on the old
        // ones after them; a case in which the old launches met the moon too, which would prove nothing above.
        [Fact]
        public void ALoopThatRan_FinishesItsRunAsItWas()
        {
            LoopFlight l = Loop("past-ike-and-back", 1e5);
            l.Mission.LoopRules107FromUT = l.NowUT + 40.0 * Situations.YearSeconds;
            List<LaunchTable.Launch> old = LaunchTable.First(l.Build().Unit, 2);
            double loadUT = old[1].UT + 0.1 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            Assert.True(loadUT < l.Mission.LoopRules107FromUT);
            l.Mission.LoopRules107FromUT = loadUT;
            l = l.Reload(loadUT);

            AuditResult audit = RuleAudit.Run(l, 4);
            Assert.Equal(old.Select(x => x.UT), audit.Launches.Take(2).Select(x => x.LaunchUT));
            Assert.True(EdgeOf(audit, audit.Launches[1]) > 0.01, audit.Table());
            Assert.True(audit.Launches.Skip(2).All(x => EdgeOf(audit, x) < 0.001), audit.Table());
        }
    }
}
