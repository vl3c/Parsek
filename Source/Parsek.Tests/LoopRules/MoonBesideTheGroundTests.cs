using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight past planets that passes a moon and touches the ground of its planet, where the moon goes round with that ground
    /// (Ike at Duna): the days suit the ground, the coasts to and from the moon make up for the rest
    /// (<see cref="Reaim.TourPlan.MoonBesideTheGround"/>). And one that only passes such a moon, whose stretched orbit the turn of
    /// the way alone does not make up for (<see cref="Reaim.TourPlan.MoonOnlyPassed"/>). And one that passes the Mun after a launch
    /// with no orbit to wait in (<see cref="Reaim.TourPlan.MoonPastTheLaunchSite"/>). Rules file: no step at a moon.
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
                case "only-past-ike":
                case "past-ike-to-dres": return new[] { Pad, Stop.FlyBy("Ike", 20e3), Stop.Orbit("Dres", 50e3) };
                // The lowest point of the orbit before the burn is in the air: no orbit to go on in.
                case "past-the-mun-out-of-the-air": return new[] { Pad, Stop.Orbit("Kerbin", 59e3, 0.7, inc: 12), Stop.FlyBy("Mun", 20e3), Stop.Orbit("Duna", 80e3, 2) };
                case "past-minmus-out-of-the-air": return new[] { Pad, Stop.Orbit("Kerbin", 59e3, 0.7, inc: 12), Stop.FlyBy("Minmus", 20e3), Stop.Orbit("Duna", 80e3, 2) };
                default: return new[] { Pad, Stop.FlyBy("Eve", 120e3), Stop.FlyBy("Ike", 60e3), Stop.Ground("Duna") };
            }
        }

        private LoopFlight Loop(string name, double notBeforeUT)
        {
            ForgedFlight f = FlightForge.Forge(world, notBeforeUT, false, Stops(name));
            f.Name = name;
            if (name == "only-past-ike")
                EndOnTheWayFrom(f, "Duna", 2e6);
            f.PutInStore();
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = LoopFlight.FromStore(world, name).Loop();
            Assert.Null(l.Refusal);
            return l;
        }

        // The shape of the owner's Duna fly-by: the flight is over while the ship goes round the Sun.
        private static void EndOnTheWayFrom(ForgedFlight f, string planet, double afterSeconds)
        {
            Recording ship = f.Committed.Single(r => r.OrbitSegments.Any(s => s.bodyName == planet));
            double endUT = ship.OrbitSegments.Where(s => s.bodyName == planet).Max(s => s.endUT) + afterSeconds;
            ship.OrbitSegments.RemoveAll(s => s.startUT >= endUT);
            OrbitSegment last = ship.OrbitSegments[ship.OrbitSegments.Count - 1];
            last.endUT = ship.ExplicitEndUT = endUT;
            ship.OrbitSegments[ship.OrbitSegments.Count - 1] = last;
            ship.TrackSections.RemoveAll(s => s.startUT >= endUT);
            for (int i = 0; i < ship.TrackSections.Count; i++)
                if (ship.TrackSections[i].endUT > endUT)
                {
                    TrackSection cut = ship.TrackSections[i];
                    cut.endUT = endUT;
                    ship.TrackSections[i] = cut;
                }
            ship.Points.RemoveAll(p => p.ut > endUT);
            Assert.Equal(endUT, ship.EndUT);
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

        // catches: a launch that is turned to the moon's side of the planet and comes to its edge up to 0.18 of its space off,
        // because the moon is further out or in at that place of its lap.
        [Theory]
        [InlineData("only-past-ike")]
        [InlineData("past-ike-to-dres")]
        public void AFlightThatOnlyPassesTheMoon_MeetsItAtEveryLaunch(string name)
        {
            AuditResult audit = RuleAudit.Run(Loop(name, 1e5), 3);
            Assert.Contains(log, x => x.Contains(" tour=") && x.Contains("moonOnlyPassed=aimed "));
            Assert.True(audit.Launches.Count == 3 && audit.WorstEdgeFraction < 0.001 && audit.WorstJump < 200.0, audit.Table());
        }

        // catches: a launch on the day of its site that comes to the Mun's edge up to 7 degrees of its lap off; one whose time moved to
        // meet it, or that no longer starts over its site.
        [Fact]
        public void ALaunchWithNoOrbitToWaitIn_MeetsTheMunAndLeavesWhenItDid()
        {
            LoopFlight l = Loop("past-the-mun-out-of-the-air", 1e5);
            AuditResult audit = RuleAudit.Run(l, 3);
            Assert.Contains(log, x => x.Contains(" tour=") && x.Contains("moonPastTheLaunchSite=aimed "));
            Assert.True(audit.Launches.Count == 3 && audit.WorstEdgeFraction < 0.001 && audit.WorstJump < 200.0, audit.Table());

            List<double> now = LaunchTable.First(l.Unit, 3).ConvertAll(x => x.UT);
            l.Mission.LoopRules107FromUT = l.NowUT + 40.0 * Situations.YearSeconds;
            Assert.Equal(LaunchTable.First(l.Build().Unit, 3).ConvertAll(x => x.UT), now);
        }

        // Minmus goes round on a tilted orbit, so how far it is off in its lap and how far it is off in space name different days.
        // catches: a launch that leaves on another day since its ship is aimed at the moon.
        [Theory]
        [InlineData(1e5)]
        [InlineData(7.01e7)]
        [InlineData(8.01e7)]
        [InlineData(1.301e8)]
        public void ALaunchPastATiltedMoon_LeavesWhenItDid(double notBeforeUT)
        {
            LoopFlight l = Loop("past-minmus-out-of-the-air", notBeforeUT);
            Assert.Contains(log, x => x.Contains(" tour=") && x.Contains("moonPastTheLaunchSite=aimed "));
            List<double> now = LaunchTable.First(l.Unit, 3).ConvertAll(x => x.UT);
            l.Mission.LoopRules107FromUT = l.NowUT + 40.0 * Situations.YearSeconds;
            Assert.Equal(LaunchTable.First(l.Build().Unit, 3).ConvertAll(x => x.UT), now);
        }

        // catches: a loop that ran at the update and whose launches of then are flown on the new coasts; one that stays on the old
        // ones after them; a case in which the old launches met the moon too, which would prove nothing above.
        [Theory]
        [InlineData("past-ike-and-back")]
        [InlineData("only-past-ike")]
        [InlineData("past-the-mun-out-of-the-air")]
        public void ALoopThatRan_FinishesItsRunAsItWas(string name)
        {
            LoopFlight l = Loop(name, 1e5);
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
