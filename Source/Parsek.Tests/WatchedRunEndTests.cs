using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A route with back-to-back launches whose next launch is held: its unit leaves the published set in the frame the run
    /// ends, and the watch was cut there with no hold at the end and no countdown (Minmus station to Kerbin station, launch
    /// 58 due at the end of run 57). <see cref="WatchedRunEnd"/> keeps it, standing behind the ended launch.
    /// </summary>
    [Collection("Sequential")]
    public class WatchedRunEndTests : IDisposable
    {
        // Two rows of 100 s launched back to back from UT 1000: run 5 ends at 2200, where launch 6 is due.
        private const double RunEnd = 2200.0;
        private const long Run = 5;
        private const double Frame = 0.02;

        private readonly List<string> logLines = new List<string>();
        private readonly Mission route = new Mission("route", "tr", "route") { LoopPlayback = true };
        private readonly GhostPlaybackLogic.LoopUnitSet built = Built(200.0);
        private readonly WatchedRunEnd end = new WatchedRunEnd();
        private GhostPlaybackLogic.LoopUnitSet published;

        public WatchedRunEndTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GhostPlaybackLogic.LoopUnitSet Built(double cadence, params int[] moreRows)
        {
            int[] rows = new[] { 0, 1 }.Concat(moreRows).ToArray();
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit>
                {
                    [0] = new GhostPlaybackLogic.LoopUnit(0, rows, 100, 300, cadence, 1000),
                },
                rows.ToDictionary(i => i, i => 0), new Dictionary<string, int> { ["route"] = 0 });
        }

        // One frame of the flight scene (ParsekFlightPlaybackHost.DriveMissionLoopUnits).
        private GhostPlaybackLogic.LoopUnitSet Step(
            double ut, int watchedRow, long watchedLaunch, GhostPlaybackLogic.LoopUnitSet from = null)
        {
            from = from ?? built;
            var missions = new[] { route };
            GhostPlaybackLogic.LoopUnitSet live = MissionLoopUnitBuilder.ResolveLiveUnits(
                "Flight", from, end.Live ?? published, ut, null, missions);
            return published = end.Publish(from, live, published, MissionLoopUnitBuilder.WaitingOwners(from, missions, ut), watchedRow, watchedLaunch, ut);
        }

        private void FlyToTheHeldLaunch()
        {
            Assert.Same(built, Step(RunEnd - Frame, 1, Run));
            route.WaitsForLaunch = true;
        }

        [Fact]
        public void HeldLaunchAtTheEndOfTheRun_KeepsTheUnitInItsWait()
        {
            FlyToTheHeldLaunch();
            GhostPlaybackLogic.LoopUnitSet held = Step(RunEnd + Frame, 1, Run);

            Assert.True(end.IsKept);
            Assert.True(held.TryGetUnitForMember(1, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(new[] { 0, 1 }, unit.MemberIndices);
            // However long it stands: the ended run's own wait, and no ship of the launch that did not leave.
            foreach (double ut in new[] { RunEnd + Frame, RunEnd + 8.0, RunEnd + 5000.0 })
            {
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double loopUT, out long launch, out bool waits));
                Assert.Equal((300.0, Run, true), (loopUT, launch, waits));
                Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail,
                    GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, ut, 100, 200, out _, out _, out _));
                Assert.True(unit.Launches.TryGetActive(ut, out long active));
                Assert.Equal(Run, active);
            }
            Assert.Contains(logLines, l => l.Contains("[CameraFollow]") && l.Contains("ended run kept for the watch: owner=#0 launch=5"));
        }

        // The step every end of a run goes through: the hold is asked for, and the countdown sees no ship now or after it.
        [Fact]
        public void TheWatchGetsItsEnd()
        {
            FlyToTheHeldLaunch();
            var engine = new GhostPlaybackEngine(positioner: null);
            engine.SetLoopUnits(Step(RunEnd + Frame, 1, Run));
            Assert.True(engine.IsLoopUnitMember(1));
            published.TryGetUnitForMember(1, out GhostPlaybackLogic.LoopUnit unit);
            var rows = new List<IPlaybackTrajectory>
            {
                new MockTrajectory().WithTimeRange(100, 200), new MockTrajectory().WithTimeRange(200, 300),
            };
            GhostPlaybackLogic.UnitMemberRenderDecision decision = GhostPlaybackLogic.DecideUnitMemberRenderAt(
                unit, RunEnd + Frame, 200, 300, out double loopUT, out long launch, out _);
            Assert.Equal(WatchedLineEndStep.AskHold, engine.DecideWatchedLineEndStep(
                1, rows[1], new FrameContext { currentUT = RunEnd + Frame, protectedIndex = 1, protectedLoopCycleIndex = Run },
                unit, decision, loopUT, 300, false, launch, rows));
            foreach (double ut in new[] { RunEnd + Frame, RunEnd + 3.0 })
            {
                Assert.True(engine.TryReadUnitMemberFlight(0, ut, 100, 200, out long cycle, out bool flies));
                Assert.Equal((Run, false), (cycle, flies));
            }
            Assert.True(WatchEndCountdown.CountsAtLoopEnd(true, false, false, Run, Run));
        }

        [Fact]
        public void TheSetStaysTheSameOne_ThroughTheHoldAndTheCountdown()
        {
            FlyToTheHeldLaunch();
            GhostPlaybackLogic.LoopUnitSet held = Step(RunEnd + Frame, 1, Run);
            Assert.True(held.IsMember(1));
            int lines = logLines.Count;
            // On the hold, and after it until the watch ends: no launch is watched any more.
            Assert.Same(held, Step(RunEnd + 2.0, 1, Run));
            Assert.Same(held, Step(RunEnd + 9.0, 1, -1));
            // On another row of the run too (the hold goes back to the first one).
            Assert.Same(held, Step(RunEnd + 9.1, 0, -1));
            Assert.Equal(lines, logLines.Count);
        }

        [Fact]
        public void TheWatchLeaves_LetsItGo()
        {
            FlyToTheHeldLaunch();
            Step(RunEnd + Frame, 1, Run);
            Assert.False(Step(RunEnd + 8.0, -1, -1).IsMember(1));
            Assert.False(end.IsKept);
            Assert.Contains(logLines, l => l.Contains("ended run let go: owner=#0 launch=5") && l.Contains("the watch left it"));
            // Nobody watches: a held launch takes the unit at once, as in every other scene.
            Assert.False(Step(RunEnd + 9.0, -1, -1).IsMember(1));
        }

        [Fact]
        public void TheLaunchLeavesDuringTheHold_FliesTheRealUnit()
        {
            FlyToTheHeldLaunch();
            Step(RunEnd + Frame, 1, Run);
            route.WaitsForLaunch = false;
            GhostPlaybackLogic.LoopUnitSet flying = Step(RunEnd + 2.0, 1, Run);
            Assert.Same(built, flying);
            flying.TryGetUnitForMember(1, out GhostPlaybackLogic.LoopUnit unit);
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, RunEnd + 2.0, out _, out long launch));
            Assert.Equal(Run + 1, launch);
            Assert.Contains(logLines, l => l.Contains("ended run let go") && l.Contains("a launch left"));
        }

        [Fact]
        public void PausedStoppedOrDeleted_EndsAtOnce()
        {
            // At the end of the run, and in the middle of the hold: its mission has no unit any more.
            Assert.Same(built, Step(RunEnd - Frame, 1, Run));
            Assert.False(Step(RunEnd + Frame, 1, Run, GhostPlaybackLogic.LoopUnitSet.Empty).IsMember(1));
            Assert.False(end.IsKept);

            published = null;
            Step(RunEnd - Frame, 1, Run);
            route.WaitsForLaunch = true;
            Assert.True(Step(RunEnd + Frame, 1, Run).IsMember(1));
            Assert.False(Step(RunEnd + 1.0, 1, Run, GhostPlaybackLogic.LoopUnitSet.Empty).IsMember(1));
            Assert.False(end.IsKept);
        }

        [Fact]
        public void ARunThatIsNotOver_EndsAtOnce()
        {
            Step(RunEnd - 50.0, 1, Run);
            route.WaitsForLaunch = true;
            Assert.False(Step(RunEnd - 49.0, 1, Run).IsMember(1));
            Assert.False(end.IsKept);
        }

        [Fact]
        public void AHeldLaunchInTheHoldOfALongerWait_KeepsTheHold()
        {
            // 2 s between the end of a run and the next launch: the watch holds at the end when that one is held.
            GhostPlaybackLogic.LoopUnitSet spaced = Built(202.0);
            double ended = 1000.0 + 5 * 202.0 + 200.0;
            Step(ended + 1.0, 1, Run, spaced);
            route.WaitsForLaunch = true;
            GhostPlaybackLogic.LoopUnitSet held = Step(ended + 2.1, 1, Run, spaced);
            Assert.True(held.TryGetUnitForMember(1, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(Run, unit.Launches.EndedLaunch);
        }

        [Fact]
        public void AnotherCommittedList_LetsItGo()
        {
            FlyToTheHeldLaunch();
            Step(RunEnd + Frame, 1, Run);
            Assert.False(Step(RunEnd + 1.0, 1, Run, Built(200.0, 2)).IsMember(1));
            Assert.Contains(logLines, l => l.Contains("ended run let go"));
        }

        [Fact]
        public void EveryQuestionAboutTheLaunches_IsAnsweredForTheEndedRun()
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            string[] asked = typeof(LaunchTimings).GetMethods(all).Where(m => m.IsVirtual).Select(m => m.ToString()).ToArray();
            string[] answered = typeof(EndedRunLaunches).GetMethods(all).Select(m => m.ToString()).ToArray();
            Assert.True(asked.Length > 30);
            Assert.Empty(asked.Except(answered));
        }

        [Fact]
        public void TheEndedLaunch_TurnsWithItsBodyAsInAnyWait()
        {
            var of = new Recorded();
            EndedRunLaunches after = EndedRunLaunches.TryCreate(of, 5);
            Assert.NotNull(after);
            // 100 s after the end, at the end of the recording: 100 s of turn more than at the end, all of launch 5.
            double atEnd = after.PlanetTurnSeconds(RunEnd - 1.0, 299.0, false), later = after.PlanetTurnSeconds(RunEnd + 100.0, 300.0, false);
            Assert.Equal(0.0, atEnd, 6);
            Assert.Equal(100.0, later, 6);
            Assert.True(of.AskedUT < RunEnd);
            after.SetStayedHome(new[] { RunEnd }, 1.0);
            Assert.True(after.StayedHome(6));
            Assert.False(after.StayedHome(5));
            Assert.True(of.StayedHome(6));
            Assert.Null(EndedRunLaunches.TryCreate(of, -1));
            Assert.Null(EndedRunLaunches.TryCreate(null, 5));
        }

        private sealed class Recorded : LaunchTimings
        {
            internal double AskedUT;
            internal override bool TryGetActive(double ut, out long launch)
            {
                launch = (long)Math.Floor((ut - 1000.0) / 200.0);
                return launch >= 0;
            }
            internal override double LaunchUT(long launch) => 1000.0 + 200.0 * launch;
            internal override double NextLaunchUT(double nowUT) => double.NaN;
            internal override double EndUT(long launch) => LaunchUT(launch) + 200.0;
            internal override bool TryGetGaps(out double typicalSeconds, out double longestSeconds)
            {
                typicalSeconds = longestSeconds = 200.0;
                return true;
            }
            internal override double PlanetTurnSeconds(double ut, double loopUT, bool onStationClock, int member = -1)
            {
                AskedUT = ut;
                TryGetActive(ut, out long launch);
                return ut - LaunchUT(launch) - (loopUT - 100.0);
            }
        }

        [Theory]
        [InlineData(4L, false, 4L)]     // on a launch
        [InlineData(-2L, true, 7L)]     // in the hold at the end of launch 7
        [InlineData(-2L, false, -1L)]   // in the hold at an explosion
        [InlineData(-1L, true, -1L)]    // on none
        public void TheWatchNamesTheLaunchItHoldsAtTheEndOf(long watched, bool lineEndHold, long want)
        {
            var watch = new WatchModeController((ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight)));
            void Set(string field, object value) => typeof(WatchModeController)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(watch, value);
            Set("watchedOverlapCycleIndex", watched);
            Set("lineEndHold", lineEndHold);
            Set("lineEndHoldCycle", 7L);
            Assert.Equal(want, watch.WatchedLaunch);
        }

        // The scene asks for the watched row before the engine gets the set, and the watch names the launch it holds at too.
        [Fact]
        public void TheFlightSceneKeepsItBeforeTheWatchCheck()
        {
            string source = SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers", "ParsekFlightPlaybackHost.cs")));
            int from = source.IndexOf("private void DriveMissionLoopUnits(", StringComparison.Ordinal);
            string drive = source.Substring(from, source.IndexOf("BuildGhostRecordingAnchorCandidatesForRecorder(", from, StringComparison.Ordinal) - from);
            int resolve = drive.IndexOf("MissionLoopUnitBuilder.ResolveLiveUnits(", StringComparison.Ordinal);
            int keep = drive.IndexOf("host.Lane.cachedLoopUnits = watchedRunEnd.Publish(", StringComparison.Ordinal);
            int set = drive.IndexOf("host.engine.SetLoopUnits(host.Lane.cachedLoopUnits);", StringComparison.Ordinal);
            int exit = drive.IndexOf("ShouldExitWatchForLeftLoopUnit(", StringComparison.Ordinal);
            Assert.True(resolve >= 0 && resolve < keep && keep < set && set < exit);
            Assert.Contains("host.watchMode.WatchedLaunch", drive);
        }
    }
}
