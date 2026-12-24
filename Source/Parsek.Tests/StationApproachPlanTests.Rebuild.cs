using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    // Looped station dock (todo LOOPED-DOCK-LIVE-STATION, the LSD-2 flight of 874219eba): a unit
    // rebuild mid-approach (a station re-read, a released later launch) used to clear every
    // carrier's stretch runtime, so the stretch started again ("None->Lead" three times in one
    // cycle), a dock line could repeat and a station lost this cycle was trusted again. A rebuild
    // that draws the same approach keeps the runtime; one that changes it, or moves the cycle's
    // launch, starts afresh.
    public partial class StationApproachPlanTests
    {
        [Fact]
        public void IsSameApproach_ValueEqualPlans_AndEachIdentityFieldBreaksIt()
        {
            LoopStationApproachPlan a = EnginePlan();
            Assert.True(a.IsSameApproach(EnginePlan()));
            Assert.True(a.IsSameApproach(a));
            Assert.False(a.IsSameApproach(null));

            // Committed indices shift with an insert below the carrier and move nothing.
            LoopStationApproachPlan shifted = EnginePlan();
            shifted.CarrierIndex = 7;
            shifted.HiddenAfterDockMembers = new[] { 8 };
            Assert.True(a.IsSameApproach(shifted));

            var changes = new List<Action<LoopStationApproachPlan>>
            {
                p => p.Mode = StationApproachMode.TimingOnly,
                p => p.StationPid = 1u,
                p => p.StationGuid = "other",
                p => p.CarrierRecordingId = "other",
                p => p.DockBranchPointId = "bp2",
                p => p.SectionIndex = 3,
                p => p.RampStartUT = 998.5,
                p => p.RampStartUT = double.NaN,
                p => p.MeetingUT = 1101.0,
                p => p.HandOverEndUT = double.NaN,
                p => p.DockUT = 1200.5,
                p => p.SectionStartUT = 1099.0,
                p => p.SectionEndUT = 1199.0,
            };
            // The lead is 100 s: a jittered live lap is the same approach, both ways.
            foreach (double shift in new[] { 0.5, -0.5, 1e-7 })
            {
                LoopStationApproachPlan b = EnginePlan();
                b.RampStartUT += shift;
                Assert.True(a.IsSameApproach(b) && b.IsSameApproach(a));
            }

            LoopStationApproachPlan later = EnginePlan();
            later.DockUT = 1200.5;
            Assert.Equal("dock 1200 -> 1200.5", a.FirstDifference(later));
            foreach (Action<LoopStationApproachPlan> change in changes)
            {
                LoopStationApproachPlan b = EnginePlan();
                change(b);
                Assert.False(a.IsSameApproach(b));
                Assert.False(b.IsSameApproach(a));
                Assert.Contains(" -> ", a.FirstDifference(b));
            }
        }

        [Fact]
        public void Runtime_IsCycleOf_TheCycleAndItsLaunch()
        {
            var rt = new GhostPlaybackEngine.StationApproachRuntime();
            Assert.False(rt.IsCycleOf(0, 100.0));
            rt.ResetForCycle(0, 100.0);
            Assert.True(rt.IsCycleOf(0, 100.0));
            Assert.False(rt.IsCycleOf(0, 100.5));
            Assert.False(rt.IsCycleOf(1, 100.0));
            rt.ResetForCycle(2, double.NaN);
            Assert.True(rt.IsCycleOf(2, double.NaN));
            Assert.False(rt.IsCycleOf(2, 100.0));
        }

        // catches: a rebuild that leaves the approach unchanged resetting the carrier mid-hand-over
        // (the stretch logged again from None, the seam witness and a lost station forgotten).
        [UnityEntryFact]
        public void Engine_RebuildWithTheSameApproach_KeepsTheStretchRuntime()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 0, carrier, trajs, 1050.0);
            Drive(engine, 0, carrier, trajs, 1110.0);
            Assert.True(engine.StationApproachRuntimeForTesting.TryGetValue("carrier",
                out GhostPlaybackEngine.StationApproachRuntime before));
            Assert.Equal(StationApproachStretch.HandOver, before.Stretch);
            before.StationLost = true;

            logLines.Clear();
            engine.SetLoopUnits(UnitSet(BiasedSchedule(), EnginePlan()));
            Assert.Contains(ApproachLines(), l => l.Contains("unit set replaced: kept 1 station approach runtime(s)")
                && l.Contains("dropped 0"));
            Drive(engine, 0, carrier, trajs, 1120.0);
            Assert.True(engine.StationApproachRuntimeForTesting.TryGetValue("carrier",
                out GhostPlaybackEngine.StationApproachRuntime after));
            Assert.Same(before, after);
            Assert.True(after.StationLost);
            Assert.Equal(StationApproachStretch.HandOver, after.Stretch);
            Assert.DoesNotContain(ApproachLines(), l => l.Contains("stretch None->"));
        }

        // catches: a station lost this cycle trusted again because the rebuild read the station's
        // lap a few hundredths of a second longer (the ramp start is the meeting less one live lap).
        [UnityEntryFact]
        public void Engine_RebuildWithAJitteredLead_KeepsTheLostStation()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 0, carrier, trajs, 1110.0);
            GhostPlaybackEngine.StationApproachRuntime before = engine.StationApproachRuntimeForTesting["carrier"];
            before.StationLost = true;
            LoopStationApproachPlan jittered = EnginePlan();
            jittered.RampStartUT += 0.03;
            logLines.Clear();
            engine.SetLoopUnits(UnitSet(BiasedSchedule(), jittered));
            Assert.Contains(ApproachLines(), l => l.Contains("kept 1 station approach runtime(s)"));
            Drive(engine, 0, carrier, trajs, 1120.0);
            Assert.Same(before, engine.StationApproachRuntimeForTesting["carrier"]);
            Assert.True(before.StationLost);

            // The next launch trusts the station again, kept runtime or not.
            before.LaunchUT -= PadPeriod;
            Drive(engine, 0, carrier, trajs, 1121.0);
            Assert.False(before.StationLost);
        }

        // catches: a rebuild that changes the approach (here the dock instant) carrying the old
        // stretch over to a plan it does not belong to.
        [UnityEntryFact]
        public void Engine_RebuildWithAnotherApproach_StartsTheStretchAfresh()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 0, carrier, trajs, 1050.0);
            Assert.NotEmpty(engine.StationApproachRuntimeForTesting);

            LoopStationApproachPlan moved = EnginePlan();
            moved.DockUT = 1199.0;
            logLines.Clear();
            engine.SetLoopUnits(UnitSet(BiasedSchedule(), moved));
            Assert.Empty(engine.StationApproachRuntimeForTesting);
            Assert.Contains(ApproachLines(), l => l.Contains("unit set replaced: kept 0 station approach runtime(s)")
                && l.Contains("dropped 1"));
            Drive(engine, 0, carrier, trajs, 1060.0);
            Assert.Contains(ApproachLines(), l => l.Contains("stretch None->Lead member=#0"));
        }

        // catches: a kept runtime surviving a rebuild that moved the cycle's launch (its stretch
        // and dock line belong to the launch that was drawn, not the new one).
        [UnityEntryFact]
        public void Engine_KeptRuntimeOfAnotherLaunch_ResetsAtTheNextFrame()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, UnitSet(BiasedSchedule(), EnginePlan()));
            var carrier = Traj("carrier", 1000.0, 1200.0);
            var merged = Traj("merged", 1200.0, 1300.0);
            var trajs = new List<IPlaybackTrajectory> { carrier, merged };

            Drive(engine, 0, carrier, trajs, 1050.0);
            Assert.True(engine.StationApproachRuntimeForTesting.TryGetValue("carrier",
                out GhostPlaybackEngine.StationApproachRuntime rt));
            Assert.Equal(PadPeriod, rt.LaunchUT, 6);
            // The same cycle index read against another launch UT (what a rebuild that moved
            // launch#0 leaves behind).
            rt.LaunchUT = PadPeriod - 1.0;
            rt.DockLogged = true;

            logLines.Clear();
            Drive(engine, 0, carrier, trajs, 1060.0);
            Assert.Equal(PadPeriod, rt.LaunchUT, 6);
            Assert.False(rt.DockLogged);
            Assert.Contains(ApproachLines(), l => l.Contains("stretch None->Lead member=#0"));
        }
    }
}
