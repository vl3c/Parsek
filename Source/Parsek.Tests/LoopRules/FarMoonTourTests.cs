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
        // moment at the planet's edge, as a flight to one moon does. edgeJumps: the windows whose path comes in from another
        // side than the turned way in, so the icon jumps to it at the edge (route-and-loop-rules.md section 7).
        // Ten launches a case: each is searched for, and twenty take over ten seconds on GitHub's runners.
        [Theory]
        [InlineData("jool-tour-recorded", 0, 0, 6, "Laythe", "Vall", "Tylo")]
        [InlineData("jool-tour-recorded", 10, 0, 5, "Laythe", "Vall", "Tylo")]
        [InlineData("jool-laythe-bop-recorded", 0, 0, 3, "Laythe", "Bop")]
        [InlineData("jool-laythe-bop-recorded", 10, 0, 4, "Laythe", "Bop")]
        public void ARecordedTour_MeetsEveryMoonAtTwentyLaunches(string fixture, int skipped, int edgeWaits, int edgeJumps, params string[] moons)
        {
            LoopFlight l = LoopFlight.Fixture(world, fixture).Loop();
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            AuditResult audit = RuleAudit.Run(l, 10, skipped == 0 ? double.NegativeInfinity : LaunchTable.First(l.Unit, skipped).Last().UT + 1.0);
            foreach (string s in log.Where(s => s.Contains("landing place") || s.Contains("aimed") || s.Contains("way to the moon refused")).Distinct())
                Write(s);
            Write(audit.Table());
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(moons.Last(), plan.ArrivalMoon);
            var aim = Assert.IsType<MoonsArrivalAim>(plan.MoonAim);
            foreach (AuditRow r in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && moons.Contains(r.Event.Body)))
                Assert.True(r.SphereFraction < 0.0001, r.Event.Name + " misses by " + r.MissMeters.ToString("F0", IC) + " m");
            // catches: a launch that finds no hour, where the best arrival changes with the hour, left with a jump at Kerbin's edge.
            foreach (AuditRow r in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && r.Event.Body == "Kerbin"))
                Assert.True(r.SphereFraction < 0.0001, r.Event.Name + " misses by " + r.MissMeters.ToString("F0", IC) + " m");
            Assert.Equal((edgeWaits, edgeJumps), (audit.Launches.Count(a => a.Waits.Any(w => w.Where == WaitWhere.Edge && !w.Leaving && w.Seconds > 10.0)), log.Where(line => line.Contains("way=turned-way-in-edge-jump"))
                .Select(line => line.Substring(line.IndexOf("window=", StringComparison.Ordinal)).Split(' ')[0]).Distinct().Count()));
            double lap = moons.Max(m => world.Bodies.OrbitPeriod(m));
            // A window's own path between the planets may take longer than the recorded one (rule G7), by so much more.
            WindowPaths paths = l.Unit.ReaimSchedule.Value.Paths;
            Assert.All(audit.Launches.SelectMany(a => a.Waits), w => Assert.True(
                w.Seconds - (w.Where == WaitWhere.FlyingOn ? Math.Max(0.0, paths.FlightTimeChangeSeconds(w.Launch)) : 0.0) <= lap + 10.0,
                w.Seconds.ToString("R", IC)));
        }

        // The same numbers give the same answer: the clock and the drawn path ask on their own, and so does a rebuilt unit.
        [Theory]
        [InlineData("jool-tour-recorded")]
        [InlineData("jool-laythe-bop-recorded")]
        public void ARebuiltTour_IsAimedTheSame(string fixture)
        {
            ReaimMissionPlan plan = LoopFlight.Fixture(world, fixture).Loop().Unit.ReaimPlan.Value;
            var aim = Assert.IsType<MoonsArrivalAim>(plan.MoonAim);
            for (long window = 0; window < 4; window++)
                Assert.NotNull(plan.MoonAimIn(window));
            MoonsArrivalAim.ForgetSearchesForTesting();
            LoopFlight again = LoopFlight.Fixture(world, fixture).Loop();
            ReaimMissionPlan otherPlan = again.Unit.ReaimPlan.Value;
            IMoonAim other = otherPlan.MoonAim;
            Assert.NotSame(aim, other);
            Assert.Equal(aim.TellsApart, other.TellsApart);
            for (long window = 0; window < 4; window++)
            {
                IReadOnlyList<double> turns = plan.MoonAimIn(window).OnlyTurns;
                Assert.NotEmpty(turns);
                Assert.Equal(turns, otherPlan.MoonAimIn(window).OnlyTurns);
                Assert.All(turns, psi => Assert.True(plan.MoonAimIn(window).Meets(psi) && psi != 0.0));
                Assert.Equal(turns.Select(psi => aim.WaitSeconds(plan.LandingHold.ArrivalShiftSeconds(window), psi)).OrderBy(w => w), turns.Select(psi => aim.WaitSeconds(plan.LandingHold.ArrivalShiftSeconds(window), psi)));
            }
        }

        // A build after a build finds the arrivals it has searched already, and only those.
        [Fact]
        public void TheNextBuild_SearchesNoWindowAgain()
        {
            MoonsArrivalAim.ForgetSearchesForTesting();
            for (int build = 0, first = 0; build < 2; build++)
            {
                ReaimMissionPlan plan = LoopFlight.Fixture(world, "jool-tour-recorded").Loop().Unit.ReaimPlan.Value;
                for (long window = 0; window < 3; window++)
                    Assert.NotEmpty(plan.MoonAimIn(window).OnlyTurns);
                Assert.True(MoonsArrivalAim.SearchesKeptForTesting >= 3);
                if (build == 0)
                    first = MoonsArrivalAim.SearchesKeptForTesting;
                Assert.Equal(first, MoonsArrivalAim.SearchesKeptForTesting);
            }
        }

        // catches: an arrival found among other moons, or for another coast, taken for this one's.
        [Fact]
        public void ASearch_IsToldApartByTheMoonAndTheCoast()
        {
            string Of(double[] numbers) => string.Join(" ", numbers.Select(n => n.ToString("R", IC)));
            string Coast(double edgeSpeed = 200.0, double joint = 1000.0, bool arrives = true, double burn = 100.0) => Of(new MoonBend(
                1, arrives, 5000.0, joint, 3.5e12, new Vector3d(1e7, 0, 0), new Vector3d(0, 900, 0), new Vector3d(1e6, 0, 0),
                new Vector3d(-edgeSpeed, 0, 0)) { Limit = new MoonBend.Limits(burn) }.Numbers());
            string Moon(double round = 0.0, double spin = 1e-5, bool touched = true)
            {
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                    new Vector3d(1.2e7, round, 0), new Vector3d(0, 540, 0), 3.5e12, 0.0, out BallisticExtrapolator.TwoBodyOrbit orbit));
                return Of(new MoonTour.VisitedMoon { Orbit = orbit, SpinRate = spin, Touched = touched }.Numbers());
            }
            Assert.Equal(Coast(), Coast());
            Assert.Equal(Moon(), Moon());
            Assert.Equal(9, new[]
            {
                Coast(), Coast(edgeSpeed: 201.0), Coast(joint: 1001.0), Coast(arrives: false), Coast(burn: 101.0),
                Moon(), Moon(round: 1.0), Moon(spin: 2e-5), Moon(touched: false),
            }.Distinct().Count());
        }

        // catches: a clock that waits another time than the path was made to arrive later by.
        [Fact]
        public void TheClocksTurn_IsTheOneThatWaitsAsLongAsTheMeetingSays()
        {
            var hold = new LandingTurnHold.Terms
            {
                FirstHoldSeconds = 5000.0, CadenceSeconds = 12345.0, TargetDaySeconds = 5000.0, IsMoonOrbit = true,
                WaitSecondsOf = (shift, psi) => psi == 0.0 ? 0.0 : shift / 123.45 + psi,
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
            var turned = new TurnedBodies("Planet", "Last", 7.0, otherMoons: new[] { new KeyValuePair<string, double>("First", -3.0) });
            Assert.True(turned.Covers("Planet") && turned.Covers("Last") && turned.Covers("First") && !turned.Covers("Third"));
            Assert.Equal(new[] { 10.0, 17.0, 7.0 }, new[] { "Planet", "Last", "First" }.Select(b => turned.DegreesOn(b, 10.0)));
            LaunchSideTurn turn = LaunchSideTurn.AtArrival(10.0, 0.0, turned, b => b == "First" ? 3600.0 : 360.0);
            Assert.Equal(new[] { -10.0, -17.0, -70.0, 0.0 }, new[] { "Planet", "Last", "First", "Third" }.Select(b => turn.ShiftSecondsFor(b)));
            Assert.False(turn.PiecesTurnTheirSamples);
        }
    }
}
