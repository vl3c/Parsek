using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of the lanes that fly a loop from before 1.0.6 (duna-park-recorded, seam
    /// <c>olderClock</c>): each flies the run under way at the hand-over, whose clock its pinned instants were
    /// measured on. LH-1 sees that run's launch, saves and loads it in the air, and then flies today's first launch.
    /// </summary>
    [Collection("Sequential")]
    public class LoopHandOverLaneSpecTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Fixture = "duna-park-recorded";
        private const string Tree = "ced7848157674b8ea19311377c0f6fbc";
        private const double SwitchOnUT = 5336112610.6518345;
        private const double HandOverUT = 5336958320.0; // LH-1's: 5.5 s after the older clock's launch
        private readonly List<string> lines = new List<string>();

        public LoopHandOverLaneSpecTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private GhostPlaybackLogic.LoopUnit Unit(double timedFromUT, out Recording transfer)
        {
            lines.Clear();
            return DepartureTurnLaneSyncTests.Unit(Fixture, SwitchOnUT, out transfer, timedFromUT: timedFromUT);
        }

        private static void Steps(string spec, params string[] inOrder)
        {
            int at = 0;
            foreach (string step in inOrder)
            {
                int next = spec.IndexOf(step, at, StringComparison.Ordinal);
                Assert.True(next >= 0, "no step after the last one: " + step);
                at = next + step.Length;
            }
        }

        // The clock may stand anywhere from the end of the 1x stretch to a minute and a half on when the save is loaded.
        [Theory]
        [InlineData(5336958339.5)]
        [InlineData(5336958350.4)]
        [InlineData(5336958430.0)]
        public void LH1_TheOlderRunFliesFromThePad_AcrossALoad_ThenTodaysFirst(double loadedUT)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec("LH-1-reaim-first-launch-on-pad.toml");
            Steps(spec, "olderClock = \"" + HandOverUT.ToString("R", IC) + "\"", "{ cmd = \"TimeJump\", args = { ut = \"5336958200\" }",
                "{ cmd = \"StartLoopPlayback\"", "${slp.relaunchUt+5}", "${slp.relaunchUt+25}",
                "{ cmd = \"SaveGame\", args = { name = \"lh1-climb\" }", "{ cmd = \"LoadGame\", args = { save = \"${runSave}\", name = \"lh1-climb\", playerLoad = \"true\" }",
                "{ cmd = \"StartLoopPlayback\"",
                "${loop1.relaunchUt+140}", "${loop1.relaunchUt+168}", "{ cmd = \"FlushAndQuit\"");
            List<string> required = DepartureTurnLaneSyncTests.Patterns(spec, "required"), forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            using (var stock = new StockReaimBodies())
            {
                // The save made in the air is loaded after the hand-over's date, so the date stays. A date the load
                // had to move would end the run, and the lane forbids that line.
                var mission = new Mission("m", Tree, "Kerbal X #2")
                    { LoopPlayback = true, LoopAnchorUT = SwitchOnUT, LoopTrueWindowsFromUT = HandOverUT };
                MissionTrueWindowsTests.Store(mission);
                lines.Clear();
                MissionStore.RestampLoopsAheadOfClock(loadedUT, false, "test");
                Assert.Equal(HandOverUT, mission.LoopTrueWindowsFromUT);
                Assert.DoesNotContain(lines, l => l.Contains("counts from"));
                MissionStore.RestampLoopsAheadOfClock(HandOverUT - 1.0, false, "test");
                Assert.Contains(lines, l => forbidden.Any(p => Regex.IsMatch(l, p)));

                GhostPlaybackLogic.LoopUnit unit = Unit(HandOverUT, out Recording transfer);
                Assert.Contains(lines, l => Regex.IsMatch(l, Pattern(required, "timing hand-over")));

                double first = MissionsWindowUI.ComputeNextRelaunchUT(unit, HandOverUT - 120.0);
                Assert.InRange(HandOverUT - first, 1.0, 10.0);
                double second = MissionsWindowUI.ComputeNextRelaunchUT(unit, loadedUT);
                string Relaunch(double ut) => "startloopplayback initiated: mission='x' tree=" + Tree + " relaunchUt=" + ut.ToString("F2", IC) + " nowUt=1";
                Assert.Contains(required, p => Regex.IsMatch(Relaunch(first), p));
                Assert.Contains(required, p => Regex.IsMatch(Relaunch(second), p) && !Regex.IsMatch(Relaunch(first), p));
                foreach (double l in new[] { first, second })
                    Assert.Contains(" " + l.ToString("F3", IC), spec);

                // Loop 0 goes live at its launch, on the older clock and its launch advance.
                lines.Clear();
                var built = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } },
                    unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
                GhostPlaybackLogic.LoopUnitSet live = MissionLoopUnitBuilder.ResolveLiveUnits("Flight", built, GhostPlaybackLogic.LoopUnitSet.Empty, first - 15.0);
                Assert.Equal(0, live.Count);
                live = MissionLoopUnitBuilder.ResolveLiveUnits("Flight", built, live, first + 0.02);
                Assert.True(live.IsMember(unit.OwnerIndex));
                Assert.Matches(Pattern(required, "Loop units live at"), lines.Last());
                ParsekLog.ResetRateLimitsForTesting();
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit.At(first + 5.0), first + 5.0, out _, out long cycle));
                Assert.Equal(0, cycle);
                Assert.Matches(Pattern(required, "per-loop launch advance"), lines.Last(l => l.Contains("per-loop launch advance")));

                // Loop 1 is today's first launch, drawn on its recording across the row's start.
                Assert.True(second > unit.EarlierRun.UntilUT);
                foreach (double after in new[] { 162.0, 168.0 })
                {
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, second + after, out double loopUT, out cycle));
                    Assert.Equal(0, cycle);
                    Assert.Matches(Pattern(required, "re-aim ghost drawn"), string.Format(IC,
                        "[Reaim] re-aim ghost drawn on its recorded launch: rec={0} cycle={1} loopUT={2:F2} sinceStart={3:F1}s section=0 body=Kerbin alt=72000",
                        transfer.RecordingId.Replace("-", ""), cycle, loopUT, loopUT - transfer.StartUT));
                    IPlaybackTrajectory flown = ReaimPlaybackResolver.Shared.ResolveForFrame(
                        unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments),
                        transfer, unit.ReaimPlan.Value, unit.ReaimSchedule.Value, cycle, out _);
                    Assert.IsType<ReaimedTrajectory>(flown);
                    Assert.Same(transfer, ReaimedTrajectory.DrawnSourceAt(flown, loopUT));
                }

                // On the older clock alone the second launch is another one, and it is forbidden.
                GhostPlaybackLogic.LoopUnit older = unit.EarlierRun.Unit;
                double olderSecond = MissionsWindowUI.ComputeNextRelaunchUT(older, first + 26.0);
                Assert.Contains(forbidden, p => Regex.IsMatch(Relaunch(olderSecond), p));
                Assert.InRange(second - olderSecond, 8160.0, 8161.5);

                // Saved and loaded while it still waits, no run is under way: today's launch of that window stands
                // near the announced one and takes its place (LH-1 flew this until 2026-12-24, when none did).
                GhostPlaybackLogic.LoopUnit waiting = Unit(5336958200.0, out _);
                Assert.Contains(lines, l => l.Contains("timing hand-over from=5336958200.0 finishes=none "));
                Assert.InRange(MissionsWindowUI.ComputeNextRelaunchUT(waiting, 5336958200.0) - first, 2362.0, 2364.0);
            }
        }

        private static string Pattern(List<string> patterns, string holding) => patterns.Single(p => p.Contains(holding));

        // Every instant these four stop at lies in the run the older clock started, so each pin still reads it.
        [Theory]
        [InlineData("AT-1-duna-atmospheric-descent.toml")]
        [InlineData("TP-4-duna-reaim-landing-map-pictures.toml")]
        [InlineData("TP-9-duna-reaim-skipped-landing-map-pictures.toml")]
        [InlineData("V25M-duna-park-player-loop.toml")]
        public void TheOlderLookLanes_FlyTheRunUnderWay_ToTheirLastStop(string specName)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(specName);
            Assert.Contains("saveTemplate       = \"fixtures/saves/" + Fixture + "\"", spec);
            double handOverUT = double.Parse(Regex.Match(spec, "loop = \"true\", olderClock = \"([0-9.]+)\"").Groups[1].Value, IC);
            using (var stock = new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit(handOverUT, out _);
                Assert.Contains(lines, l => Regex.IsMatch(l, Pattern(DepartureTurnLaneSyncTests.Patterns(spec, "required"), "timing hand-over")));
                foreach (string pin in DepartureTurnLaneSyncTests.Patterns(spec, "required").Where(p =>
                    p.Contains("plan\\.Supported") || p.Contains("ENGAGED re-aim") || p.Contains("PhaseLock SKIPPED")))
                    Assert.True(lines.Any(l => Regex.IsMatch(l, pin)), pin);
                Assert.False(unit.HasDescentTrigger);
                GhostPlaybackLogic.LoopUnit older = unit.EarlierRun.Unit;
                Assert.True(older.HasDescentTrigger);
                Assert.Equal(new[] { 9, 10, 12, 13 }, older.DescentMemberIndices);
                Assert.Equal(5336966486.9446, older.PhaseAnchorUT, 3);
                double launchUT = MissionsWindowUI.ComputeNextRelaunchUT(unit, SwitchOnUT + 1.0);
                Assert.Equal(5336958314.496, launchUT, 3);
                List<double> stops = Regex.Matches(spec, @"\n  \{ cmd = ""(?:TimeJump|WarpToUT)"", +args = \{ ut = ""([0-9.]+)""")
                    .Cast<Match>().Select(m => double.Parse(m.Groups[1].Value, IC)).ToList();
                Assert.NotEmpty(stops);
                foreach (double ut in stops)
                {
                    Assert.InRange(ut, launchUT, unit.EarlierRun.UntilUT - 1.0);
                    Assert.Equal(older.PhaseAnchorUT, unit.At(ut).PhaseAnchorUT);
                }
            }
        }

        // A jump from the older run straight into a new one: both are run 0 of their clocks, so without the
        // stamp the ghost of the finished run would fly on in the new one. A pause between them is no such jump.
        [Fact]
        public void AJumpFromOneRunIntoTheOther_NamesTheMembers()
        {
            using (var stock = new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = Unit(5345000000.0, out _);
                var built = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } },
                    unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
                double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, unit.EarlierRun.UntilUT);
                GhostPlaybackLogic.LoopUnitSet inOld = built.LiveAt(5346000000.0), paused = built.LiveAt(launchUT - 10.0), inNew = built.LiveAt(launchUT + 100.0);
                Assert.Equal(unit.MemberIndices, GhostPlaybackLogic.MembersHandedOver(inOld, inNew));
                Assert.Empty(GhostPlaybackLogic.MembersHandedOver(inOld, paused));
                Assert.Empty(GhostPlaybackLogic.MembersHandedOver(paused, inNew));
                Assert.Empty(GhostPlaybackLogic.MembersHandedOver(inNew, inNew));
                Assert.Empty(GhostPlaybackLogic.MembersHandedOver(inNew, inOld));

                var engine = new GhostPlaybackEngine(null);
                var ghost = new GhostPlaybackState { loopCycleIndex = 0 };
                engine.ghostStates[unit.MemberIndices[0]] = ghost;
                engine.SetLoopUnits(inOld);
                Assert.Equal(0, ghost.loopCycleIndex);
                engine.SetLoopUnits(inNew);
                Assert.True(GhostPlaybackEngine.HasLoopCycleChanged(ghost, 0));
            }
        }
    }
}
