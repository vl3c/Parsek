using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The clock of a launch that waits in several places of one run
    /// (<see cref="LaunchTimingEntry.Inserts"/>, docs/dev/plans/plan-one-wait-schedule.md 3.1). The
    /// span is 0 .. 1000 from UT 5000: a coast lap [100, 200) repeated twice, a docked stay cut by 50
    /// at 400, a hold of 300 at 600.
    /// </summary>
    public class LaunchInsertsTests
    {
        private const double Start = 5000.0, Span = 1000.0;

        private static readonly LoopInsert Laps = new LoopInsert { AtUT = Start + 100, Seconds = 200, LapSeconds = 100 };
        private static readonly LoopInsert Hold = new LoopInsert { AtUT = Start + 600, Seconds = 300, LapSeconds = 150, Holds = true };

        private static readonly GhostPlaybackLogic.LoopCut[] Cut =
            { new GhostPlaybackLogic.LoopCut { StartUT = Start + 400, LengthSeconds = 50 } };

        private static LaunchTimingEntry Timing(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, params LoopInsert[] inserts)
            => new LaunchTimingEntry { Cuts = cuts, Inserts = inserts };

        private static GhostPlaybackLogic.SpanLoopFrame At(in LaunchTimingEntry t, double phase)
            => GhostPlaybackLogic.ComputeLaunchTimingFrame(t, phase, Start, Span, 3);

        [Theory]
        // before, in and after the repeated lap
        [InlineData(50, 50, 0)]
        [InlineData(150, 150, 0)]
        [InlineData(250, 150, 0)]
        [InlineData(350, 150, 0)]
        [InlineData(450, 250, 0)]
        // the cut takes [400, 450) out, 200 s of laps later
        [InlineData(599, 399, 0)]
        [InlineData(601, 451, 0)]
        // the hold: 600 is reached at 600 + 200 - 50
        [InlineData(750, 600, 0)]
        [InlineData(751, 600, 1)]
        [InlineData(1050, 600, 300)]
        [InlineData(1051, 601, 0)]
        [InlineData(1449, 999, 0)]
        public void TwoWaitsAndACut_PlayTheRecordedInstantOfEachPhase(double phase, double recorded, double lead)
        {
            GhostPlaybackLogic.SpanLoopFrame f = At(Timing(Cut, Laps, Hold), phase);
            Assert.True(f.Resolved);
            Assert.False(f.IsInInterCycleTail);
            Assert.Equal(3, f.CycleIndex);
            Assert.Equal(Start + recorded, f.LoopUT, 9);
            Assert.Equal(lead, f.CoastLeadSeconds, 9);
        }

        [Fact]
        public void TheRunIsLongerByEveryWait_AndParksAtTheSpanEnd()
        {
            LaunchTimingEntry t = Timing(Cut, Laps, Hold);
            Assert.Equal(500.0, GhostPlaybackLogic.TotalInsertLength(t.Inserts));
            Assert.Equal(1450.0, GhostPlaybackLogic.EffectiveLaunchSpanSeconds(t, Span));
            GhostPlaybackLogic.SpanLoopFrame end = At(t, 1450.0);
            Assert.True(end.IsInInterCycleTail);
            Assert.Equal(Start + Span, end.LoopUT);
            Assert.Equal(0.0, end.CoastLeadSeconds);
        }

        [Fact]
        public void AWaitThatAddsNothing_IsSkipped()
        {
            var none = new[]
            {
                new LoopInsert { AtUT = Start + 10, Seconds = 0, LapSeconds = 10 },
                new LoopInsert { AtUT = double.NaN, Seconds = 50, LapSeconds = 10 },
                new LoopInsert { AtUT = Start + 10, Seconds = 50, LapSeconds = 0 },
                new LoopInsert { AtUT = Start + 10, Seconds = double.NaN, LapSeconds = 10, Holds = true },
            };
            LaunchTimingEntry t = Timing(null, none);
            Assert.Equal(0.0, GhostPlaybackLogic.TotalInsertLength(t.Inserts));
            Assert.False(GhostPlaybackLogic.AnyInsertHolds(none));
            for (double p = 0.0; p < Span; p += 37.0)
                Assert.Equal(Start + p, At(t, p).LoopUT);
            Assert.Equal(0.0, GhostPlaybackLogic.TotalInsertLength(null));
            Assert.Equal(Span, GhostPlaybackLogic.EffectiveLaunchSpanSeconds(
                new LaunchTimingEntry { Cuts = new[] { new GhostPlaybackLogic.LoopCut { StartUT = Start, LengthSeconds = 2 * Span } } }, Span));
        }

        [Fact]
        public void TheTimeline_ReadsARecordedInstantAsItsLastPass_AndBack()
        {
            var line = new GhostPlaybackLogic.LoopApproachTimeline(Start, Start, Cut, new[] { Laps, Hold });
            Assert.Equal(Start + 50, line.ToTimelineUT(Start + 50));
            Assert.Equal(Start + 300, line.ToTimelineUT(Start + 100));
            Assert.Equal(Start + 350, line.ToTimelineUT(Start + 150));
            Assert.Equal(Start + 650, line.ToTimelineUT(Start + 500));
            Assert.Equal(Start + 1050, line.ToTimelineUT(Start + 600));
            Assert.Equal(Start + 1350, line.ToTimelineUT(Start + 900));
            // A recorded instant outside the cut comes back from its last pass.
            for (double r = 0.0; r < Span; r += 13.0)
                if (r < 400 || r >= 450)
                    Assert.Equal(Start + r, line.ToRecordedUT(line.ToTimelineUT(Start + r)), 9);
            Assert.Equal(120.0, line.CoastLeadAt(Start + 870), 9);
            Assert.Equal(0.0, line.CoastLeadAt(Start + 1100), 9);
            Assert.True(line.HoldsBetween(Start + 500, Start + 700));
            Assert.False(line.HoldsBetween(Start + 50, Start + 300));
            Assert.False(line.HoldsBetween(Start + 700, Start + 900));
        }

        [Fact]
        public void TheClockNeverSkipsOrRepeatsAnInstantAfterTheLastWait()
        {
            LaunchTimingEntry t = Timing(null, Laps, Hold);
            int docks = 0;
            double before = At(t, 0.0).LoopUT;
            for (double p = 1.0; p <= 1500.0; p += 1.0)
            {
                double now = At(t, p).LoopUT;
                if (before < Start + 700 && now >= Start + 700)
                    docks++;
                if (p > 400.0)
                    Assert.InRange(now - before, 0.0, 1.0);
                before = now;
            }
            Assert.Equal(1, docks);
        }

        // Two holds at 300 and 600 inside a segment 200 .. 900; the bounds arrive moved to the live
        // clock by (live - loop time - lead), 0 before the first hold.
        [Theory]
        [InlineData(250, 0, 0, 200, 1400)]       // before both: both still to come
        [InlineData(300, 120, 0, 200, 1400)]     // in the first
        [InlineData(450, 0, 200, 200, 1400)]     // between them: one passed, one to come
        [InlineData(600, 50, 200, 200, 1400)]    // in the second
        [InlineData(800, 0, 500, 200, 1400)]     // after both
        public void TwoHoldsInOneCoast_KeepTheMapLineOverTheWholeCoast(
            double loop, double lead, double passed, double start, double end)
        {
            var holds = new[]
            {
                new LoopInsert { AtUT = Start + 300, Seconds = 200, LapSeconds = 100, Holds = true },
                new LoopInsert { AtUT = Start + 600, Seconds = 300, LapSeconds = 100, Holds = true },
            };
            GhostPlaybackLogic.SpanLoopFrame f = At(Timing(null, holds), loop + passed + lead);
            Assert.Equal(Start + loop, f.LoopUT, 9);
            Assert.Equal(lead, f.CoastLeadSeconds, 9);
            double s = Start + 200 + passed, e = Start + 900 + passed;
            Assert.True(GhostPlaybackLogic.WidenBoundsByHolds(holds, Start + 200, Start + 900, f.LoopUT, ref s, ref e));
            Assert.Equal(Start + start, s, 9);
            Assert.Equal(Start + end, e, 9);
            Assert.False(GhostPlaybackLogic.WidenBoundsByHolds(holds, Start + 700, Start + 900, Start + 800, ref s, ref e));
        }

        [Fact]
        public void AHoldAwayFromTheApproach_LeavesItsRampOnTheRecordedStretch()
        {
            // The ramp starts inside the lap [100, 200) that is played twice more; a second wait holds
            // before it. Only a hold inside the ramp may shorten it to its recorded length.
            var plan = new LoopStationApproachPlan
            {
                Mode = StationApproachMode.TimingOnly, StationPid = 7, CarrierIndex = 0,
                RampStartUT = Start + 90, MeetingUT = Start + 250, HandOverEndUT = Start + 260, DockUT = Start + 260,
            };
            var early = new LoopInsert { AtUT = Start + 40, Seconds = 300, LapSeconds = 100, Holds = true };
            var inside = new LoopInsert { AtUT = Start + 220, Seconds = 300, LapSeconds = 100, Holds = true };
            // 60 s after the ramp began on the timeline of each launch, inside the first repeated lap.
            double Skew(double now, params LoopInsert[] waits)
                => GhostPlaybackLogic.ComputeStationApproachFrame(plan, Start + 150, 5.0,
                    new GhostPlaybackLogic.LoopApproachTimeline(Start, Start + now, null, waits)).SkewSeconds;
            double alone = Skew(150, Laps);
            Assert.NotEqual(0.0, alone);
            Assert.Equal(alone, Skew(450, early, Laps), 9);
            Assert.Equal(0.0, Skew(150, Laps, inside));
        }

        [Fact]
        public void OneWait_ReadsExactlyAsTheOldSingleWaitClock()
        {
            // Bit for bit: the mapping of today's knob and ladder launches must not move by dust.
            const double start = 81234.567, lap = 1925.67;
            var cuts = new[] { new GhostPlaybackLogic.LoopCut { StartUT = start + 4000.1, LengthSeconds = 612.3 } };
            foreach (bool holds in new[] { false, true })
            {
                double at = start + 1607.0003, seconds = 7 * lap;
                var inserts = new[] { new LoopInsert { AtUT = at, Seconds = seconds, LapSeconds = lap, Holds = holds } };
                double pos = GhostPlaybackLogic.CompressSpanUT(at, cuts) - start;
                for (double p = 0.0; p < 20000.0; p += 3.777)
                {
                    double want = holds
                        ? GhostPlaybackLogic.ApplyArrivalHoldToPhase(p, pos, seconds)
                        : GhostPlaybackLogic.ApplyLoiterExtensionToPhase(p, pos, seconds, lap);
                    Assert.Equal(want, GhostPlaybackLogic.RemoveInsertsFromPhase(p, start, inserts, cuts, out double lead));
                    Assert.Equal(holds ? GhostPlaybackLogic.CoastLeadAtPhase(p, pos, seconds) : 0.0, lead);
                }
            }
        }
    }
}
