using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// How a loop knows it flies the true transfer windows (todo REAIM-PAD-ALIGNED-WINDOWS-DRIFT): the optional
    /// MISSION key written when the loop is switched on. A loop from before the key keeps the windows it flies.
    /// </summary>
    [Collection("Sequential")]
    public class MissionTrueWindowsTests : IDisposable
    {
        public MissionTrueWindowsTests()
        {
            MissionStore.ResetForTesting();
            MissionStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            MissionStore.SuppressLogging = false;
        }

        private static ConfigNode Saved(Mission m)
        {
            var node = new ConfigNode("MISSION");
            m.Save(node);
            return node;
        }

        [Fact]
        public void SwitchingALoopOn_AsksForTheTrueWindows_AndTheSaveKeepsIt()
        {
            var m = new Mission("m", "t", "Duna run");
            Assert.False(m.LoopFliesTrueWindows);
            Assert.Null(Saved(m).GetValue("loopTrueWindowsFromUT"));
            const double ut = 123456789.12345679;
            MissionStore.SetLoopEnabled(m, true, ut);
            Assert.True(m.LoopFliesTrueWindows);
            Mission back = Mission.Load(Saved(m));
            Assert.True(back.LoopFliesTrueWindows);
            Assert.Equal(ut, back.LoopTrueWindowsFromUT);
            Assert.Empty(back.UnknownValues);
            Assert.Single(Saved(back).GetValues("loopTrueWindowsFromUT"));
            Assert.True(m.Clone("copy").LoopFliesTrueWindows);
        }

        // catches: an existing loop that jumps to other launch times on load.
        [Fact]
        public void ALoopSavedBeforeTheKey_KeepsItsWindows_AndItsSavedBytes()
        {
            var node = new ConfigNode("MISSION");
            var m = new Mission("m", "t", "Duna run") { LoopPlayback = true, LoopAnchorUT = 5000.0 };
            m.Save(node);
            Assert.Null(node.GetValue("loopTrueWindowsFromUT"));
            Mission back = Mission.Load(node);
            Assert.True(back.LoopPlayback);
            Assert.False(back.LoopFliesTrueWindows);
            Assert.Equal(node.ToString(), Saved(back).ToString());
            // Switched off and on again, it is a new loop.
            MissionStore.SetLoopEnabled(back, false, 6000.0);
            Assert.False(back.LoopFliesTrueWindows);
            MissionStore.SetLoopEnabled(back, true, 7000.0);
            Assert.True(back.LoopFliesTrueWindows);
        }

        // An older build carries the key along and writes its own anchor when the loop is switched on again
        // there; the loop it then flies is the whole-day one, so that one is kept.
        [Fact]
        public void ALoopAnOlderBuildSwitchedOnAgain_IsAnOldLoop()
        {
            var m = new Mission("m", "t", "Duna run");
            MissionStore.SetLoopEnabled(m, true, 1000.0);
            ConfigNode node = Saved(m);
            node.SetValue("loopAnchorUT", "2000");
            Assert.False(Mission.Load(node).LoopFliesTrueWindows);
        }

        // An F9, a revert or a rewind to before the switch-on moves the loop's start back with the clock.
        // catches: the loop dropping to an old loop's look (its cadence and its copies change) after an F9.
        [Fact]
        public void ALoopWhoseStartGoesBackWithTheClock_KeepsItsWindows()
        {
            var now = new Mission("now", "a", "new loop");
            var old = new Mission("old", "b", "old loop") { LoopPlayback = true, LoopAnchorUT = 5000.0 };
            var ahead = new Mission("ahead", "c", "on again in an older build")
                { LoopPlayback = true, LoopAnchorUT = 5000.0, LoopTrueWindowsFromUT = 4000.0 };
            var before = new Mission("before", "d", "ticked before the clock");
            MissionStore.SetLoopEnabled(now, true, 5000.0);
            MissionStore.SetLoopEnabled(before, true, 3000.0);
            Store(now, old, ahead, before);
            Assert.Equal(3, MissionStore.RestampLoopsAheadOfClock(4700.0, false, "test"));
            Assert.Equal(new[] { 4700.0, 4700.0, 4700.0, 3000.0 },
                new[] { now, old, ahead, before }.Select(m => m.LoopAnchorUT));
            Assert.Equal(new[] { true, false, false, true },
                new[] { now, old, ahead, before }.Select(m => m.LoopFliesTrueWindows));
            Assert.Null(Saved(old).GetValue("loopTrueWindowsFromUT"));
            // Every other way a loop is carried on keeps it too.
            Assert.True(Mission.Load(Saved(now)).LoopFliesTrueWindows);
            Assert.True(now.Clone("copy").LoopFliesTrueWindows);
            MissionStore.RenameMission(now, "renamed");
            Assert.True(now.LoopFliesTrueWindows);
            // A rewatch goes back on purpose and moves nothing.
            Assert.Equal(0, MissionStore.RestampLoopsAheadOfClock(1000.0, true, "test"));
            Assert.True(now.LoopFliesTrueWindows);
        }

        private static void Store(params Mission[] all)
            => ((List<Mission>)typeof(MissionStore).GetField("missions",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null)).AddRange(all);

        // The pad snap's first launch and departure, moved together, and nothing else of it.
        [Fact]
        public void KeepingTheTrueWindows_KeepsTheFirstLaunch_AndTheSynodicPeriod()
        {
            ReaimWindowPlanner.PadAlignResult pad = ReaimWindowPlanner.PadAlignLaunch(
                5000.0, 1000.0, 5400.0, 1000.0, 0.0, 300.0, double.NaN);
            Assert.True(pad.Applied);
            Assert.Equal(900.0, pad.CadenceSeconds);
            ReaimWindowPlanner.PadAlignResult now = ReaimWindowPlanner.KeepTrueWindows(pad, 1000.0);
            Assert.False(now.Applied); // which engages the launch hold
            Assert.Equal(1000.0, now.CadenceSeconds);
            Assert.Equal(1000.0, now.SynodicPeriodSeconds);
            Assert.Equal(pad.PhaseAnchorUT + 0.001, now.PhaseAnchorUT, 6);
            Assert.Equal(pad.FirstDepartureUT + 0.001, now.FirstDepartureUT, 6);
            Assert.Equal(pad.DeltaSeconds + 0.001, now.DeltaSeconds, 6);
        }

        // catches: a supply route whose deliveries move, and a loop that keeps its old unit after the switch.
        [Fact]
        public void ARoutesOwnMission_NeverAsks_AndTheBuilderSeesTheKey()
        {
            Mission route = RouteBackingMission.BuildMission(
                new Route { Id = "r", BackingMissionTreeId = "t", LoopAnchorUT = 1000.0 }, 1000.0);
            Assert.NotNull(route);
            Assert.True(double.IsNaN(route.LoopTrueWindowsFromUT));
            Assert.False(route.LoopFliesTrueWindows);

            string Signature(Mission m) => MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { m }, new List<RecordingTree>(), new List<Recording>(), 30.0);
            var a = new Mission("m", "t", "x") { LoopPlayback = true, LoopAnchorUT = 1000.0 };
            string before = Signature(a);
            a.LoopTrueWindowsFromUT = 1000.0;
            Assert.NotEqual(before, Signature(a));
            a.LoopTrueWindowsFromUT = 999.0;
            Assert.Equal(before, Signature(a));
        }
    }
}
