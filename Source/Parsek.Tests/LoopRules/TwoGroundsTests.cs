using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights between the ground of a planet and that of a moon which turns under its ships, with no station in orbit
    /// (docs/dev/route-and-loop-rules.md section 6; todo EVE-TO-GILLY-BASE-SELDOM): each ground is waited for in a low orbit the ship
    /// flew, or met on a coast up to 5% longer or shorter. Played through the product and measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class TwoGroundsTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public TwoGroundsTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            ParsekLog.SuppressLogging = true;
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Trip(string trip, bool route)
            => Played(ForgedFlights.Play(world, SimulatorGame.Forge(world, SimulatorGame.Trips().First(t => t.Name == trip)), route));

        private LoopFlight Flight(bool route, params Stop[] stops)
            => Played(ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), route));

        private static LoopFlight Played(LoopFlight l)
        {
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // Hours between launches on average, over a dozen of them.
        private double MeanHours(LoopFlight l)
        {
            List<LaunchTable.Launch> at = LaunchTable.First(l.Unit, 13);
            double mean = (at[12].UT - at[0].UT) / 12.0 / 3600.0;
            output.WriteLine(string.Format(IC, "every {0:F2} h, a flight of {1:F2} h", mean, l.Unit.SpanEndUT / 3600.0 - l.Unit.SpanStartUT / 3600.0));
            return mean;
        }

        private void AssertFlownClean(LoopFlight l, int launches)
        {
            AuditResult audit = RuleAudit.Run(l, launches);
            output.WriteLine(audit.Table());
            List<RuleBreak> broken = Situations.Judge(l, audit)
                .Where(b => b.Rule != LoopRule.Parts && b.Rule != LoopRule.Seen && b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
            Assert.True(audit.Launches.Count == launches && audit.Rows.All(r => r.Reason == null) && audit.WorstJump < 5.0, audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Landing) < 5.0 && audit.Worst(LoopEventKind.Liftoff) < 5.0, audit.Table());
        }

        // catches: launches only when both grounds and the moon stand as recorded by chance (Eve to Gilly every 827 hours, back every
        // 595, Minmus to Kerbin every 128), a base missed, and a step in the path where a wait in a tilted orbit ends.
        [Theory]
        [InlineData("Eve base > Gilly base", false, 40.0)]
        [InlineData("Eve base > Gilly base", true, 40.0)]
        [InlineData("Gilly base > Eve base", false, 105.0)]
        [InlineData("Gilly base > Eve base", true, 105.0)]
        [InlineData("Minmus base > KSC", false, 62.0)]
        [InlineData("Minmus base > KSC", true, 62.0)]
        public void AShipLeavesOften_AndMeetsBothGrounds(string trip, bool route, double mostHours)
        {
            LoopFlight l = Trip(trip, route);
            var meeting = Assert.IsType<MoonMeeting>(l.Unit.RelaunchSchedule.LadderGrid);
            Assert.False(meeting.MeetsAtTheMoon);
            Assert.InRange(MeanHours(l), 0.0, mostHours);
            AssertFlownClean(l, 5);
        }

        // catches: a flight that goes as often without any wait taken off its recorded path, and one to a moon whose ground
        // always stands as the moon does.
        [Theory]
        [InlineData("KSC > Minmus base")]
        [InlineData("KSC > Mun base")]
        [InlineData("Mun base > KSC")]
        public void AFlightThatWaitsDoNotHelp_KeepsItsLaunches(string trip)
        {
            LoopFlight l = Trip(trip, false);
            Assert.False(l.Unit.RelaunchSchedule.LadderGrid is LowOrbitMeeting, l.Unit.RelaunchSchedule.LadderGrid?.ToString());
        }

        // Other places on the ground than the simulator's, there and back, and a low orbit too steep to wait in without a sharp turn.
        [Theory]
        [InlineData("Eve", 0.0, 60.0, "Gilly", 45.0)]
        [InlineData("Eve", 12.0, 0.0, "Gilly", 200.0)]
        [InlineData("Gilly", 0.0, 90.0, "Eve", 220.0)]
        [InlineData("Minmus", 0.0, 90.0, "Kerbin", 75.0)]
        public void FromOtherPlaces_ItMeetsBothGroundsToo(string from, double lat, double lon, string to, double mostHours)
        {
            LoopFlight l = Flight(false, Stop.AtBase(from + " Base", from, lat, lon), Stop.AtBase(to + " Base", to));
            Assert.InRange(MeanHours(l), 0.0, mostHours);
            AssertFlownClean(l, 4);
        }

        // catches: a stay of days at the last base played in full (owner ruling: a stop on the ground takes 10 seconds), which also
        // makes such a loop launch less often than it did: 400 days docked, every 1,295 hours before.
        [Theory]
        [InlineData("Eve", "Gilly", 30.0, 45.0)]
        [InlineData("Eve", "Gilly", 400.0, 45.0)]
        [InlineData("Gilly", "Eve", 30.0, 220.0)]
        [InlineData("Minmus", "Kerbin", 30.0, 80.0)]
        public void DaysDockedAtTheLastBase_AreLeftOut(string from, string to, double days, double mostHours)
        {
            LoopFlight l = Flight(false, Stop.AtBase(from + " Base", from, 1.0, 5.0), Stop.AtBase(to + " Base", to, waitSeconds: days * 21600.0));
            Assert.IsType<MoonMeeting>(l.Unit.RelaunchSchedule.LadderGrid);
            Assert.True(l.Unit.RelaunchSchedule.CarriesStayCuts);
            Assert.InRange(MeanHours(l), 0.0, mostHours);
            AssertFlownClean(l, 4);
        }

        // catches: docked time a route leaves out before it lifts off, where the launches would then be a second early.
        [Fact]
        public void DockedTimeLeftOutBeforeTheLiftoff_MovesNothingThatIsMet()
        {
            LoopFlight whole = Trip("Eve base > Gilly base", true);
            double[] leaves = LaunchTable.First(whole.Unit, 6).Select(a => a.UT).ToArray();
            whole.Mission.DockedStayCuts = new[] { new GhostPlaybackLogic.LoopCut { StartUT = whole.Unit.SpanStartUT + 0.2, LengthSeconds = 0.5 } };
            whole.Mission.DockedStayLeadCuts = 1;
            whole.Build();
            Assert.IsType<MoonMeeting>(whole.Unit.RelaunchSchedule.LadderGrid);
            Assert.True(whole.Unit.RelaunchSchedule.CarriesStayCuts && !whole.Unit.RelaunchSchedule.RefusesStayCuts);
            Assert.All(leaves.Zip(LaunchTable.First(whole.Unit, 6), (was, now) => now.UT - was), later => Assert.Equal(0.5, later, 3));
        }

        // catches: a launch read again from a save that waits elsewhere, for another time or in another orbit.
        [Theory]
        [InlineData("Eve base > Gilly base")]
        [InlineData("Gilly base > Eve base")]
        public void ALaunchReadAgain_IsTheSame(string trip)
        {
            var grid = (MoonMeeting)Trip(trip, false).Unit.RelaunchSchedule.LadderGrid;
            int read = 0;
            for (long step = 1; step < 4000 && read < 40; step++)
            {
                if (!grid.TryReadLaunch(step, out LowOrbitMeeting.Launch made))
                    continue;
                read++;
                LowOrbitMeeting.Launch again = grid.Restore(made.LeavesAfterSeconds, made.Wait, made.ToWaits(), out string problem);
                Assert.True(again != null, problem);
                Assert.Equal(made.Changes.Select(c => c.AtUT), again.Changes.Select(c => c.AtUT));
                Assert.All(made.Changes.Zip(again.Changes, (a, b) => Math.Abs(a.Seconds - b.Seconds)), off => Assert.True(off < 1e-3));
                Assert.Equal(made.Wait?.Orbit.inclination ?? 0.0, again.Wait?.Orbit.inclination ?? 0.0, 6);
                Assert.Equal(made.OfTheMoon.Value.OffsetSeconds, again.OfTheMoon.Value.OffsetSeconds, 3);
            }
            Assert.True(read >= 40, read.ToString(IC));
        }

        // One launch in ten steps of 100 s, ships of 1,500 s, and none at all.
        [Fact]
        public void TheMeanGap_CountsOneShipAtATime()
        {
            var grid = new EveryHundredSeconds();
            Assert.Equal(2000.0, MissionLoopUnitBuilder.MeanGapSeconds(grid, step => step % 10 == 0 ? step * 100.0 : double.NaN, 1500.0), 6);
            Assert.Equal(1500.0, MissionLoopUnitBuilder.MeanGapSeconds(grid, step => step * 100.0, 1500.0), 6);
            Assert.Equal(75000.0, MissionLoopUnitBuilder.MeanGapSeconds(grid, step => step == 40 || step == 900 ? step * 100.0 : double.NaN, 1500.0), 6);
            Assert.Equal(double.PositiveInfinity, MissionLoopUnitBuilder.MeanGapSeconds(grid, step => double.NaN, 1500.0));
        }

        private sealed class EveryHundredSeconds : ITurnedLaunchGrid
        {
            public double PeriodSeconds => 100.0;
            public double BiasSeconds => 0.0;
            public LoopPathTurn PathTurn => LoopPathTurn.WithGround;
            public double LeftoverOrNaN(double offsetSeconds) => 0.0;
            public bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            {
                leftoverSeconds = missMeters = 0.0;
                return true;
            }
        }
    }
}
