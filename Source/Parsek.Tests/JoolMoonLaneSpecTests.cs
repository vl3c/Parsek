using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The jumps of the lanes that watch a looped flight arrive at a moon of Jool (V16M, V28M, V29M, V30M) stand at the
    /// launches the planner makes of their fixtures: 180 s and 60 s before the moon's gravity begins, 140 s after, and in the
    /// captured orbit behind the last recorded orbit segment. harness/missions/lib/test_jool_moon_orbits.py derives the same
    /// numbers from the recordings' bytes; how many launches the planner lets pass is known only here.
    /// </summary>
    [Collection("Sequential")]
    public class JoolMoonLaneSpecTests : IDisposable
    {
        private readonly List<string> lines = new List<string>();
        private readonly LoopWorld world;

        public JoolMoonLaneSpecTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // catches: a planner change that moves a launch of these lanes and leaves their jumps at a ship that is not there, or
        // still on its way; and jumps that were read off anything but the planner.
        [Theory]
        [InlineData("V16M-laythe-player-loop.toml", "laythe-orbit-recorded", "Laythe", 0)]
        [InlineData("V28M-tylo-player-loop.toml", "tylo-orbit-recorded", "Tylo", 0)]
        [InlineData("V29M-bop-player-loop.toml", "bop-orbit-recorded", "Bop", 0)]
        [InlineData("V30M-pol-player-loop.toml", "pol-orbit-recorded", "Pol", 79)]
        public void TheLanesJumps_StandAtThePlannersLaunches(string specName, string fixture, string moon, int outOfReach)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(specName);
            Assert.Contains("fixtures/saves/" + fixture + "\"", spec);
            double[] jumps = Regex.Matches(spec, @"\n  \{ cmd = ""TimeJump"", args = \{ ut = ""([0-9.]+)""").Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();

            LoopFlight l = LoopFlight.Fixture(world, fixture);
            Recording rec = l.Committed.Single();
            // The lanes switch the loop on 1 to 2 s after the save's own clock, which is 2.4 s after the recording's end.
            l.NowUT = rec.EndUT + 4.0;
            l.Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            double seam = rec.OrbitSegments.First(s => s.bodyName == moon).startUT;
            double lastEnd = rec.OrbitSegments.Where(s => s.bodyName == moon).Max(s => s.endUT);
            double[] at = { seam - 180.0, seam - 60.0, seam + 140.0 };

            double launch = l.NowUT;
            for (int i = 0; i < jumps.Length; i++)
            {
                if (i % 4 == 0)
                    launch = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, launch + (i > 0 ? 1.0 : 0.0));
                double recordedUT = jumps[i] - launch + l.Unit.SpanStartUT;
                if (i % 4 < at.Length)
                    Assert.InRange(recordedUT, at[i % 4] - 0.6, at[i % 4] + 0.6);
                else
                    Assert.InRange(recordedUT, lastEnd + 60.0, rec.EndUT - 60.0);
            }

            // One launch every 1/360 of the moon's lap, from the recorded start on.
            double step = world.Bodies.OrbitPeriod(moon) / 360.0, first = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, l.NowUT);
            double next = Math.Ceiling((l.NowUT - rec.StartUT) / step);
            Assert.Equal(next + outOfReach, (first - l.Unit.SpanStartUT) / step, 3);
            // Those before it can not be aimed at the moon.
            var grid = Assert.IsType<MoonTurn>(l.Unit.RelaunchSchedule.LadderGrid);
            for (int i = 0; i <= outOfReach; i++)
                Assert.Equal(i < outOfReach, double.IsNaN(grid.LeftoverOrNaN((next + i) * step)));

            foreach (string pattern in DepartureTurnLaneSyncTests.Patterns(spec, "required").Where(
                p => p.StartsWith("Launch plan:", StringComparison.Ordinal) || p.StartsWith("MissionLoopUnit:", StringComparison.Ordinal)
                    || p.StartsWith("PhaseLock APPLIED:", StringComparison.Ordinal)))
                Assert.True(lines.Any(x => Regex.IsMatch(x, pattern)), pattern);
        }
    }
}
