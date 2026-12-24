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
    /// A looped flight round the Sun that visits several moons of its target (MoonsArrivalAim), recorded and made
    /// up: every launch arrives at a moment when one turn of the way in leads past all of them, so each moon stands
    /// where the ship comes to it, a landing comes down on its recorded ground and nothing waits at the edge.
    /// </summary>
    [Collection("Sequential")]
    public class FarMoonTourTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public FarMoonTourTests(ITestOutputHelper output)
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

        private void Write(string s)
        {
            output.WriteLine(s);
        }

        // edgeWaits: the launches whose path cannot arrive later for the price an arrival may cost, which wait for their
        // moment at the planet's edge, as a flight to one moon does.
        [Theory]
        [InlineData("jool-tour-recorded", 0, "Laythe", "Vall", "Tylo")]
        [InlineData("jool-laythe-bop-recorded", 2, "Laythe", "Bop")]
        public void ARecordedTour_MeetsEveryMoonAtTwentyLaunches(string fixture, int edgeWaits, params string[] moons)
        {
            LoopFlight l = LoopFlight.Fixture(world, fixture).Loop();
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            AuditResult audit = RuleAudit.Run(l, 20);
            foreach (string s in log.Where(s => s.Contains("landing place") || s.Contains("aimed") || s.Contains("way to the moon refused")).Distinct())
                Write(s);
            Write(audit.Table());
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(moons.Last(), plan.ArrivalMoon);
            var aim = Assert.IsType<MoonsArrivalAim>(plan.MoonAim);
            foreach (AuditRow r in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && moons.Contains(r.Event.Body)))
                Assert.True(r.SphereFraction < 0.0001, r.Event.Name + " misses by " + r.MissMeters.ToString("F0", IC) + " m");
            Assert.Equal(edgeWaits, audit.Launches.Count(a => a.Waits.Any(w => w.Where == WaitWhere.Edge && !w.Leaving && w.Seconds > 10.0)));
            double lap = moons.Max(m => world.Bodies.OrbitPeriod(m));
            Assert.All(audit.Launches.SelectMany(a => a.Waits), w => Assert.True(w.Seconds <= lap + 10.0, w.Seconds.ToString("R", IC)));

            // The same numbers give the same answer: the clock and the drawn path ask on their own, and so does a rebuilt unit.
            LoopFlight again = LoopFlight.Fixture(world, fixture).Loop();
            IMoonAim other = again.Unit.ReaimPlan.Value.MoonAim;
            Assert.NotSame(aim, other);
            Assert.Equal(aim.TellsApart, other.TellsApart);
            for (long window = 0; window < 4; window++)
            {
                IReadOnlyList<double> turns = aim.InWindow(window).OnlyTurns;
                Assert.NotEmpty(turns);
                Assert.Equal(turns, other.InWindow(window).OnlyTurns);
                Assert.All(turns, psi => Assert.True(aim.InWindow(window).Meets(psi) && psi != 0.0));
                Assert.Equal(turns.Select(psi => aim.WaitSeconds(window, psi)).OrderBy(w => w), turns.Select(psi => aim.WaitSeconds(window, psi)));
            }
        }

        // catches: a clock that waits another time than the path was made to arrive later by.
        [Fact]
        public void TheClocksTurn_IsTheOneThatWaitsAsLongAsTheMeetingSays()
        {
            var hold = new LandingTurnHold.Terms
            {
                FirstHoldSeconds = 5000.0, CadenceSeconds = 12345.0, TargetDaySeconds = 5000.0, IsMoonOrbit = true,
                WaitSecondsOf = (window, psi) => psi == 0.0 ? 0.0 : 100.0 * window + psi,
            };
            for (long window = 0; window < 20; window++)
                foreach (double psi in new[] { 0.0, 0.01, 40.0 })
                {
                    double wait = LandingTurnHold.TurnedHoldSeconds(
                        hold.HoldSeconds(window), hold.ClockDegrees(window, psi), hold.TargetDaySeconds);
                    Assert.Equal(hold.HoldSeconds(window, psi), wait, 6);
                }
        }

        [Fact]
        public void EachOfSeveralMoons_TurnsByItsOwnAngle()
        {
            var turned = new TurnedBodies("Planet", "Last", 7.0, new[] { new KeyValuePair<string, double>("First", -3.0) });
            Assert.True(turned.Covers("Planet") && turned.Covers("Last") && turned.Covers("First") && !turned.Covers("Third"));
            Assert.Equal(new[] { 10.0, 17.0, 7.0 }, new[] { "Planet", "Last", "First" }.Select(b => turned.DegreesOn(b, 10.0)));
            LaunchSideTurn turn = LaunchSideTurn.AtArrival(10.0, 0.0, turned, b => b == "First" ? 3600.0 : 360.0);
            Assert.Equal(new[] { -10.0, -17.0, -70.0, 0.0 }, new[] { "Planet", "Last", "First", "Third" }.Select(b => turn.ShiftSecondsFor(b)));
            Assert.False(turn.PiecesTurnTheirSamples);
        }
    }
}
