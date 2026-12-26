using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A flight from a station down to a base on a far moon that coasts there on an open path (e over 1), as a
    /// fast flight to a moon near the edge of its planet's space does. Its coast is flown up to 5% longer or shorter like
    /// a closed one (rules file section 7).</summary>
    [Collection("Sequential")]
    public class OpenCoastToAMoonTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public OpenCoastToAMoonTests(ITestOutputHelper output)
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

        private LoopFlight Play(string name, bool route)
        {
            LoopFlight l = ForgedFlights.Play(world, SimulatorGame.Forge(world, SimulatorGame.Trips().First(t => t.Name == name)), route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static OrbitSegment Coast(LoopFlight l, string planet, out Recording ship)
        {
            ship = l.Committed.First(r => r.OrbitSegments.Any(o => o.bodyName == planet && o.eccentricity > 1.0));
            return ship.OrbitSegments.First(o => o.bodyName == planet && o.eccentricity > 1.0);
        }

        // catches: one launch in 15 years (Gilly) or in 463 days (Bop) because the ship's open path to the moon counts as
        // no orbit to be longer on, and a ship that stands still or jumps while its coast is flown longer.
        [Theory]
        [InlineData("Eve station > Gilly base", false, 60.0)]
        [InlineData("Eve station > Gilly base", true, 60.0)]
        [InlineData("Jool station > Bop base", false, 60.0)]
        [InlineData("Jool station > Bop base", true, 60.0)]
        public void AnOpenCoast_IsFlownLonger_SoTheShipLeavesOften(string name, bool route, double hours)
        {
            LoopFlight l = Play(name, route);
            Coast(l, name.StartsWith("Eve", StringComparison.Ordinal) ? "Eve" : "Jool", out _);
            List<LaunchTable.Launch> launches = LaunchTable.First(l.Unit, 13);
            double mean = (launches[12].UT - launches[0].UT) / 12.0 / 3600.0;
            output.WriteLine(string.Format(IC, "every {0:F1} h", mean));
            Assert.InRange(mean, 0.0, hours);
            AuditResult audit = RuleAudit.Run(l, 5);
            List<RuleBreak> broken = Situations.Judge(l, audit)
                .Where(b => b.Rule != LoopRule.Parts && b.Rule != LoopRule.Seen && b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // catches: a map line that ends before the ship it belongs to does, on a coast flown longer than recorded.
        [Fact]
        public void TheMapLineOfAnOpenCoast_LastsAsLongAsTheShipFliesIt()
        {
            LoopFlight l = Play("Eve station > Gilly base", route: false);
            OrbitSegment coast = Coast(l, "Eve", out Recording ship);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            // The first launch on which the coast takes longer than recorded; on others it takes less.
            double launch = double.NaN;
            LoopInsert hold = default;
            foreach (var flown in LaunchTable.First(unit, 12))
            {
                Assert.True(GhostPlaybackLogic.TryGetActiveCoastHolds(unit, flown.UT + 1.0, out IReadOnlyList<LoopInsert> holds));
                foreach (LoopInsert h in holds)
                    if (!h.Circling && h.AtUT > coast.startUT && h.AtUT < coast.endUT)
                        hold = h;
                launch = flown.UT;
                if (hold.Seconds > 20.0)
                    break;
            }
            Assert.True(hold.Seconds > 20.0);
            Assert.True(GhostPlaybackLogic.MemberTakesCoastLead(unit, launch + 1.0, hold.AtUT, ship, 10.0));
            double start = coast.startUT, end = coast.endUT;
            Assert.True(GhostPlaybackLogic.TryWidenCoastHoldBounds(
                l.Committed.IndexOf(ship), coast, launch + 1.0, hold.AtUT, l.Units, ref start, ref end, ship.RecordingId));
            Assert.Equal(coast.startUT, start, 3);
            Assert.Equal(coast.endUT + hold.Seconds, end, 3);
        }
    }
}
