using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The date a loop's launch timing counts from (Mission.LoopTrueWindowsFromUT): the switch-on, or the load
    /// that first read an older loop, which finishes the run under way then (LoopTimingHandOverTests).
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
        public void SwitchingALoopOn_StampsTheDate_AndTheSaveKeepsIt()
        {
            var m = new Mission("m", "t", "Duna run");
            Assert.Null(Saved(m).GetValue("loopTrueWindowsFromUT"));
            const double ut = 123456789.12345679;
            MissionStore.SetLoopEnabled(m, true, ut);
            Assert.Equal(ut, m.LoopTrueWindowsFromUT);
            Mission back = Mission.Load(Saved(m));
            Assert.Equal(ut, back.LoopTrueWindowsFromUT);
            Assert.Empty(back.UnknownValues);
            Assert.Single(Saved(back).GetValues("loopTrueWindowsFromUT"));
            Assert.Equal(ut, m.Clone("copy").LoopTrueWindowsFromUT);
        }

        // The first load that reads a loop from before the date gives it the clock, once: the next load of
        // the save it then writes keeps it, however much later.
        // catches: a run under way cut short on every load, and a hand-over that moves with each one.
        [Fact]
        public void ALoopSavedBeforeTheDate_GetsTheClockOfTheFirstLoad_Once()
        {
            var node = new ConfigNode("MISSION");
            new Mission("m", "t", "Duna run") { LoopPlayback = true, LoopAnchorUT = 5000.0 }.Save(node);
            Mission m = Mission.Load(node);
            Assert.True(double.IsNaN(m.LoopTrueWindowsFromUT));
            var off = new Mission("off", "u", "not looping") { LoopAnchorUT = 5000.0 };
            Store(m, off);
            Assert.Equal(0, MissionStore.RestampLoopsAheadOfClock(9000.0, false, "test"));
            Assert.Equal(9000.0, m.LoopTrueWindowsFromUT);
            Assert.Equal(5000.0, m.LoopAnchorUT);
            Assert.True(double.IsNaN(off.LoopTrueWindowsFromUT));

            Mission later = Mission.Load(Saved(m));
            Store(later);
            Assert.Equal(0, MissionStore.RestampLoopsAheadOfClock(12000.0, false, "test"));
            Assert.Equal(9000.0, later.LoopTrueWindowsFromUT);
        }

        // The one date of every timing rule that came with 1.0.7: laps left out before a landing, docked time left out.
        // catches: a loop of a 1.0.6 save, whose other date is old, breaking off its run at the first load of 1.0.7, a date
        // that moves with every load, and one an older build's switch-on or a rewind leaves behind.
        [Fact]
        public void TheDateOfTheRulesOf107_IsKeptLikeTheOther()
        {
            var fresh = new Mission("m", "t", "Station run");
            Assert.Null(Saved(fresh).GetValue("loopRules107FromUT"));
            MissionStore.SetLoopEnabled(fresh, true, 5000.25);
            Assert.Equal(5000.25, fresh.LoopRules107FromUT);
            Assert.Equal(5000.25, fresh.Clone("copy").LoopRules107FromUT);
            Mission back = Mission.Load(Saved(fresh));
            Assert.Equal(5000.25, back.LoopRules107FromUT);
            Assert.Empty(back.UnknownValues);
            Assert.Single(Saved(back).GetValues("loopRules107FromUT"));

            ConfigNode node = Saved(fresh);
            node.RemoveValue("loopRules107FromUT");
            Mission ran = Mission.Load(node);
            node = Saved(fresh);
            node.SetValue("loopAnchorUT", "6000");
            Mission again = Mission.Load(node);
            Store(back, ran, again);
            foreach (double clockUT in new[] { 9000.0, 12000.0 })
            {
                Assert.Equal(0, MissionStore.RestampLoopsAheadOfClock(clockUT, false, "test"));
                Assert.Equal(new[] { 5000.25, 9000.0, 9000.0 }, new[] { back, ran, again }.Select(m => m.LoopRules107FromUT));
                Assert.Equal(new[] { 5000.25, 5000.25, 9000.0 }, new[] { back, ran, again }.Select(m => m.LoopTrueWindowsFromUT));
            }
            MissionStore.RestampLoopsAheadOfClock(8000.0, false, "test");
            Assert.Equal(new[] { 5000.25, 8000.0 }, new[] { ran.LoopTrueWindowsFromUT, ran.LoopRules107FromUT });
        }

        // catches: a rule of 1.0.7 that a build of the 1.0.6 timing follows, or a further build of that timing that forgets it.
        [Fact]
        public void TheTimingOf106_TurnsEveryRuleOf107Off_AndIsKept()
        {
            UnitTiming today = default;
            Assert.False(today.IsOf106 || today.FliesEveryLap);
            foreach (UnitTiming timing in new[]
            {
                today.AsOf106(), today.AsOf106().AsTrial(), today.AsTrial().AsOf106(), today.AsOf106().FromTheWindowBefore(100.0),
                today.AsOf106().BeginningAt(50.0, 40.0), UnitTiming.From(10.0).AsOf106(),
            })
                Assert.True(timing.IsOf106 && timing.FliesEveryLap && !timing.EarlierRules);
            // A loop that begins later in its recording leaves no more laps out, but is no 1.0.6 loop for that.
            Assert.True(today.BeginningAt(50.0, 40.0).FliesEveryLap);
            Assert.False(today.BeginningAt(50.0, 40.0).IsOf106);
        }

        // An older build carries the key along and writes its own anchor when the loop is switched on again
        // there: that run was started on the older clock.
        [Fact]
        public void ALoopAnOlderBuildSwitchedOnAgain_IsStampedAnew()
        {
            var m = new Mission("m", "t", "Duna run");
            MissionStore.SetLoopEnabled(m, true, 1000.0);
            ConfigNode node = Saved(m);
            node.SetValue("loopAnchorUT", "2000");
            Mission back = Mission.Load(node);
            Store(back);
            MissionStore.RestampLoopsAheadOfClock(3000.0, false, "test");
            Assert.Equal(new[] { 2000.0, 3000.0 }, new[] { back.LoopAnchorUT, back.LoopTrueWindowsFromUT });
        }

        // An F9, a revert or a rewind to before the switch-on moves the loop's start back with the clock, and
        // one to between the switch-on and the hand-over moves the hand-over alone.
        [Fact]
        public void TheDatesOfALoop_GoBackWithTheClock()
        {
            var now = new Mission("now", "a", "new loop");
            var old = new Mission("old", "b", "old loop") { LoopPlayback = true, LoopAnchorUT = 5000.0 };
            var before = new Mission("before", "d", "ticked before the clock");
            var handed = new Mission("handed", "e", "handed over after the clock")
                { LoopPlayback = true, LoopAnchorUT = 3000.0, LoopTrueWindowsFromUT = 6000.0 };
            MissionStore.SetLoopEnabled(now, true, 5000.0);
            MissionStore.SetLoopEnabled(before, true, 3000.0);
            Mission[] all = { now, old, before, handed };
            Store(all);
            Assert.Equal(2, MissionStore.RestampLoopsAheadOfClock(4700.0, false, "test"));
            Assert.Equal(new[] { 4700.0, 4700.0, 3000.0, 3000.0 }, all.Select(m => m.LoopAnchorUT));
            Assert.Equal(new[] { 4700.0, 4700.0, 3000.0, 4700.0 }, all.Select(m => m.LoopTrueWindowsFromUT));
            // A rewatch goes back on purpose and moves nothing.
            Assert.Equal(0, MissionStore.RestampLoopsAheadOfClock(1000.0, true, "test"));
            Assert.Equal(new[] { 4700.0, 4700.0, 3000.0, 4700.0 }, all.Select(m => m.LoopTrueWindowsFromUT));
        }

        internal static void Store(params Mission[] all)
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

        [Fact]
        public void TheBuildersSignature_MovesWithTheHandOver_AndOnlyThen()
        {
            string Signature(Mission m) => MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { m }, new List<RecordingTree>(), new List<Recording>(), 30.0);
            var a = new Mission("m", "t", "x") { LoopPlayback = true, LoopAnchorUT = 1000.0 };
            string before = Signature(a);
            a.LoopTrueWindowsFromUT = a.LoopRules107FromUT = 1000.0;
            Assert.Equal(before, Signature(a));
            a.LoopRules107FromUT = 1500.0;
            Assert.NotEqual(before, Signature(a));
            a.LoopRules107FromUT = 1000.0;
            a.LoopTrueWindowsFromUT = 2000.0;
            string handed = Signature(a);
            Assert.NotEqual(before, handed);
            a.EarlierCadenceSeconds = 10.0;
            a.EarlierPhaseAnchorUT = 20.0;
            Assert.NotEqual(handed, Signature(a));
        }
    }
}
