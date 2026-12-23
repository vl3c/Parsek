using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of lane LH-3 (todo REAIM-LAUNCH-BEFORE-LOOP-ANCHOR): its jump, its launch and
    /// every number it pins come from the unit the real builder makes of the lane's fixture, its patterns
    /// are run over the lines the code writes, and the loop as it was timed before the fix fails it.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchAfterSwitchOnLaneSpecTests : IDisposable
    {
        private const string SpecName = "LH-3-reaim-switched-on-after-launch.toml";
        private const string Fixture = "duna-park-recorded";
        private const string Tree = "ced7848157674b8ea19311377c0f6fbc";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public LaunchAfterSwitchOnLaneSpecTests(ITestOutputHelper output)
        {
            this.output = output;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        // The run as the game writes it: switched on, one frame there, the jump to 15 s before the launch
        // the seam names, then 1x to 5 s after it.
        private List<string> Fly(double switchOnUT, bool fix, out GhostPlaybackLogic.LoopUnit unit, out double relaunchUT)
        {
            lines.Clear();
            unit = DepartureTurnLaneSyncTests.Unit(Fixture, switchOnUT, out _, trueWindows: fix);
            var mission = new Mission("m", Tree, "Kerbal X #2");
            MissionStore.SetLoopEnabled(mission, true, switchOnUT);
            Assert.Equal(switchOnUT, mission.LoopAnchorUT);
            Assert.True(mission.LoopFliesTrueWindows);

            relaunchUT = MissionsWindowUI.ComputeNextRelaunchUT(unit, switchOnUT + 0.1);
            lines.Add("[Parsek][INFO][TestCommands] startloopplayback initiated: mission='Kerbal X #2' tree=" + Tree
                + " relaunchUt=" + relaunchUT.ToString("R", IC) + " nowUt=" + switchOnUT.ToString("R", IC));
            int owner = unit.OwnerIndex;
            var built = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { owner, unit } },
                unit.MemberIndices.ToDictionary(i => i, i => owner));
            GhostPlaybackLogic.LoopUnitSet live = GhostPlaybackLogic.LoopUnitSet.Empty; // no loop ran before
            foreach (double ut in new[] { switchOnUT + 0.02, relaunchUT - 15.0, relaunchUT - 0.01, relaunchUT + 0.01, relaunchUT + 5.0 })
            {
                live = MissionLoopUnitBuilder.ResolveLiveUnits("Flight", built, live, ut);
                GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out _, out _);
            }
            return lines.ToList();
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(20.0)]
        public void TheLanesNumbersAndPatterns_AreTheLoopUnits_AndTheOldTimingFailsThem(double sinceJump)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(SpecName);
            Assert.Contains("fixtures/saves/" + Fixture + "\"", spec);
            // The rest of the lane is held by ReaimKeptFirstLegLaneSpecTests.
            List<string> required = DepartureTurnLaneSyncTests.Patterns(spec, "required").Take(ReaimKeptFirstLegLaneSpecTests.SwitchOnPatterns).ToList();
            List<string> forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            Assert.Equal(7, required.Count);
            Assert.Equal(1, Regex.Matches(spec, @"\n  \{ cmd = ""TimeJump"", args = \{ ut = ""[0-9]").Count);
            double jump = double.Parse(Regex.Match(spec, @"\n  \{ cmd = ""TimeJump"", args = \{ ut = ""([0-9.]+)""").Groups[1].Value, IC);
            Assert.True(spec.IndexOf("cmd = \"TimeJump\"", StringComparison.Ordinal) < spec.IndexOf("cmd = \"MissionConfig\"", StringComparison.Ordinal));
            string[] seamOnly = { "enterwatchmode initiated:", "capturescreenshot ok " };

            using (new StockReaimBodies())
            {
                // The launch a loop switched on at the save's own time starts with.
                double gone = GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(
                    DepartureTurnLaneSyncTests.Unit(Fixture, 5336112610.65, out _, trueWindows: true));
                Assert.InRange(jump - gone, 4900.0, 5100.0);

                double switchOn = jump + sinceJump;
                List<string> good = Fly(switchOn, true, out GhostPlaybackLogic.LoopUnit unit, out double launch);
                foreach (string l in good.Where(l => l.Contains("ENGAGED") || l.Contains("live at") || l.Contains("launch advance:") || l.Contains("relaunchUt")))
                    output.WriteLine(l);
                Assert.True(launch > switchOn && unit.PhaseAnchorUT > switchOn);
                Assert.Equal(launch, GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(unit));
                Assert.Equal(unit.ReaimSchedule.Value.SynodicPeriodSeconds, launch - gone, 43200.0);
                foreach (string p in required.Where(p => !seamOnly.Any(p.StartsWith)))
                    Assert.True(good.Any(l => Regex.IsMatch(l, p)), "no line for " + p + "\n" + string.Join("\n", good));
                foreach (string p in forbidden)
                    Assert.False(good.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p);

                // The ship stands at the start of its recording: its pad time is the launch.
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, launch + 5.0, out double loopUT, out long cycle));
                Assert.Equal(0, cycle);
                Assert.Equal(unit.SpanStartUT + 5.0, loopUT, 3);

                // The header's table.
                List<string> bad = Fly(switchOn, false, out GhostPlaybackLogic.LoopUnit old, out double oldRelaunch);
                double Advance(GhostPlaybackLogic.LoopUnit u) => u.PhaseAnchorUT - GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(u);
                output.WriteLine("table " + string.Join(" ", new[] { gone, unit.PhaseAnchorUT, old.PhaseAnchorUT, launch,
                    GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(old), oldRelaunch, Advance(unit), Advance(old),
                    unit.ReaimSchedule.Value.SynodicPeriodSeconds, launch - gone }.Select(v => v.ToString("F3", IC))));
                foreach (double v in new[] { gone, unit.PhaseAnchorUT, old.PhaseAnchorUT, launch, oldRelaunch, Advance(unit), Advance(old),
                    unit.ReaimSchedule.Value.SynodicPeriodSeconds })
                    Assert.Contains(v.ToString("F3", IC), spec);
                Assert.Contains((launch - gone).ToString("N0", IC) + " s later", spec);

                // Before the fix: the copy launched before the switch-on, and the lane says so.
                Assert.True(GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(old) < jump - 5000.0);
                List<string> unmet = required.Where(p => !seamOnly.Any(p.StartsWith) && !bad.Any(l => Regex.IsMatch(l, p))).ToList();
                List<string> hit = forbidden.Where(p => bad.Any(l => Regex.IsMatch(l, p))).ToList();
                output.WriteLine("before the fix, unmet:\n  " + string.Join("\n  ", unmet) + "\nhit:\n  " + string.Join("\n  ", hit));
                Assert.Contains(unmet, p => p.Contains("phaseAnchor="));
                Assert.Contains(unmet, p => p.Contains("relaunchUt="));
                Assert.Contains(hit, p => p.Contains("phaseAnchor="));
                Assert.Contains(hit, p => p.StartsWith("Loop units live", StringComparison.Ordinal));
            }
        }
    }
}
