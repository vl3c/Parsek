using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    // Every launch under way is drawn: one that has no copy (high warp took it, or the save loaded, the scene
    // was entered or the time jumped while it flew) gets one again, up to the copy cap.
    public partial class LoopFallEndTests
    {
        private static bool NonUniformFrame(
            GhostPlaybackEngine engine, ZoneProbe probe, GhostPlaybackLogic.LoopUnit unit, MockTrajectory traj,
            double now, bool suppress = false)
        {
            var decision = GhostPlaybackLogic.DecideUnitMemberRenderAt(
                unit, now, CoreStart, CoreEnd, out double ut, out long cycle, out _);
            engine.ghostStates.TryGetValue(CoreIndex, out GhostPlaybackState state);
            bool active = false, keep = false;
            Frame(probe, () => keep = engine.UpdateNonUniformFall(
                CoreIndex, traj, default(TrajectoryPlaybackFlags), Ctx(now, suppress ? 1000f : 1f), unit, cycle,
                CoreStart, CoreEnd, suppress, suppress, ref decision, ref ut, ref state, ref active));
            return keep;
        }

        // Launches at 200 + 150 n, 20 s of waiting cut out: the core falls from 268 + 150 n for 213.4 s.
        [Fact]
        public void NonUniform_OlderLaunch_IsDrawnAgainAfterHighWarp_ToItsImpactAndNotAfter()
        {
            GhostPlaybackLogic.LoopUnit unit = CutUnit(150);
            var probe = new ZoneProbe { HideByZone = true };
            GhostPlaybackEngine engine = Engine(unit, probe);
            MockTrajectory traj = Traj(CoreStart, CoreEnd, predictedEnd: true);
            Seed(engine, 1);

            Assert.False(NonUniformFrame(engine, probe, unit, traj, 425, suppress: true));
            Assert.Equal(0, Copies(engine));

            Assert.True(NonUniformFrame(engine, probe, unit, traj, 430));
            Assert.True(engine.TryGetCopyOfCycle(CoreIndex, 0, out GhostPlaybackState older));
            Assert.Equal(CoreStart + 162, Assert.Single(probe.PlaybackUTs), 6);
            Assert.Equal(1, logLines.Count(l => l.Contains("Older launches drawn again: #1 \"Core\" added=1 oldest=0 newest=1")));

            // the same copy goes on, and its end is not a reason for another one
            Assert.True(NonUniformFrame(engine, probe, unit, traj, 431));
            Assert.True(engine.TryGetCopyOfCycle(CoreIndex, 0, out GhostPlaybackState still));
            Assert.Same(older, still);
            Assert.False(NonUniformFrame(engine, probe, unit, traj, 481.6));
            Assert.False(NonUniformFrame(engine, probe, unit, traj, 482));
            Assert.Equal(0, Copies(engine));
            Assert.Equal(1, logLines.Count(l => l.Contains("Older launches drawn again:")));
        }

        // catches: an older ship given back over the ground of the recording, though its launch cut 20 s of waiting.
        [Theory]
        [InlineData(double.NaN, 0.0)]
        [InlineData(400.0, -20.0)]
        public void OlderLaunchDrawnAgain_StandsWhereItsOwnLaunchPutsIt(double shiftEndUT, double shift)
        {
            GhostPlaybackLogic.LoopUnit unit = CutUnit(150, shiftEndUT);
            var probe = new ZoneProbe { HideByZone = true };
            GhostPlaybackEngine engine = Engine(unit, probe);
            NonUniformFrame(engine, probe, unit, Traj(CoreStart, CoreEnd, predictedEnd: true), 430);
            Assert.True(engine.TryGetCopyOfCycle(CoreIndex, 0, out GhostPlaybackState older));
            Assert.Equal(shift, older.bodyFixedShiftSeconds, 9);
            Assert.Equal(shift, older.launchCut?.ShiftAt(CoreStart + 162) ?? 0.0, 9);
        }

        // catches: a supply ship drawn that never left, once its launch is the older one.
        [Theory]
        [InlineData(200.0, 0)]
        [InlineData(350.0, 1)]
        public void OlderLaunchThatStayedHome_IsNotDrawn(double stayedHomeUT, int copies)
        {
            GhostPlaybackLogic.LoopUnit unit = CutUnit(150);
            unit.Launches.SetStayedHome(new[] { stayedHomeUT }, 1.0);
            var probe = new ZoneProbe { HideByZone = true };
            GhostPlaybackEngine engine = Engine(unit, probe);
            NonUniformFrame(engine, probe, unit, Traj(CoreStart, CoreEnd, predictedEnd: true), 430);
            Assert.Equal(copies, Copies(engine));
            Assert.Equal(copies == 0, GhostPlaybackLogic.LaunchStayedHome(SetOf(unit), CoreIndex, -1, 0, 430));
            // debris asks by the row it rides on
            Assert.Equal(copies == 0, GhostPlaybackLogic.LaunchStayedHome(SetOf(unit), 7, CoreIndex, 0, 430));
            Assert.False(GhostPlaybackLogic.LaunchStayedHome(SetOf(unit), 7, -1, 0, 430));
        }

        [Fact]
        public void Uniform_OlderLaunches_AreDrawnAgain_UpToTheCap()
        {
            var unit = Unit(10);
            var probe = new ZoneProbe { HideByZone = true };
            GhostPlaybackEngine engine = Engine(unit, probe);
            Seed(engine, 30);
            // 21 older launches still fall
            MemberFrame(engine, probe, unit, Traj(CoreStart, CoreEnd, predictedEnd: true), Ctx(CoreSchedule + 301));
            Assert.Equal(GhostPlayback.MaxOverlapGhostsPerRecording - 1, Copies(engine));
            engine.TryGetOverlapGhosts(CoreIndex, out var overlaps);
            Assert.Equal(Enumerable.Range(11, 19).Select(c => (long)c),
                overlaps.Select(o => o.loopCycleIndex).OrderBy(c => c));
        }

        [Fact]
        public void RowHiddenForTheNewestLaunch_KeepsTheOlderLaunchesCopies()
        {
            GhostPlaybackLogic.LoopUnit unit = CutUnit(150);
            foreach (bool keep in new[] { true, false })
            {
                GhostPlaybackEngine engine = Engine(unit, new ZoneProbe());
                GhostPlaybackState slot = Seed(engine, 1);
                engine.overlapGhosts[CoreIndex] = new List<GhostPlaybackState>
                    { new GhostPlaybackState { vesselName = "Core", loopCycleIndex = 0 } };
                engine.HideUnitMemberOutsideWindow(
                    CoreIndex, Traj(CoreStart, CoreEnd, predictedEnd: true), default(TrajectoryPlaybackFlags), Ctx(360),
                    unit, "unit-0", GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow, SpanStart + 10,
                    CoreStart, CoreEnd, false, false, false, 0, 0, false, false, slot, true, keepFallCopies: keep);
                Assert.Equal(keep ? 1 : 0, Copies(engine));
                Assert.False(engine.ghostStates.ContainsKey(CoreIndex));
            }
        }

        [Theory]
        [InlineData(-0.1, "NotThere")]
        [InlineData(double.NaN, "NotThere")]
        [InlineData(0.0, "UnderWay")]
        [InlineData(100.0, "UnderWay")]
        [InlineData(100.1, "Over")]
        public void OlderCopy_IsUnderWayFromItsStartToItsEnd(double phase, string expected) =>
            Assert.Equal(expected, GhostPlaybackLogic.DecideOlderCopy(phase, 100).ToString());

        [Fact]
        public void SpaceCenter_FindsACopyInTheSlotOrTheList()
        {
            var slot = new GhostPlaybackState { loopCycleIndex = 3 };
            var list = new List<GhostPlaybackState> { null, new GhostPlaybackState { loopCycleIndex = 1 } };
            Assert.True(ParsekKSC.HasCopyOfCycle(slot, list, 3));
            Assert.True(ParsekKSC.HasCopyOfCycle(slot, list, 1));
            Assert.False(ParsekKSC.HasCopyOfCycle(slot, list, 2));
            Assert.False(ParsekKSC.HasCopyOfCycle(null, null, 0));
        }
    }
}
