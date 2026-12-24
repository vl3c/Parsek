using System.Collections.Generic;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The settle rule's held-animation input and the report-only settle probe (design
    /// 4.1, todo PARTPARITY-SETTLE-LOOPING-ANIMATION).</summary>
    public class PartParityAnimationHoldTests
    {
        private const int Loop = 2;
        private const int ClampForever = PartParityAnimationHold.WrapClampForever;

        private static PartParityClipReading Clip(float speed, float time, int wrap = ClampForever, float weight = 1f, string key = "0:part/clip")
            => new PartParityClipReading { Key = key, Speed = speed, WrapMode = wrap, Time = time, Length = 2f, Weight = weight };

        private static List<PartParityClipReading> One(PartParityClipReading r) => new List<PartParityClipReading> { r };

        /// <summary>Feeds a 50 Hz wait and returns the first frame time that reads held, or -1.</summary>
        private static double HeldAt(System.Func<int, List<PartParityClipReading>> at, int frames = 300, double step = 0.02)
        {
            var hold = new PartParityAnimationHold();
            for (int i = 0; i < frames; i++)
                if (hold.Observe(i * step, at(i))) return i * step;
            return -1.0;
        }

        [Fact]
        public void AHeatAnimationHeldAtSpeedZero_EndsTheWaitAtTheMinimumSettle()
        {
            double at = HeldAt(i => One(Clip(0f, 0f)));
            Assert.InRange(at, PartParityAnimationHold.HoldSeconds - 1e-9, PartParityAnimationHold.HoldSeconds + 0.021);
            Assert.Equal(PartParitySettle.Settled, PartParitySweepPlan.DecideSettle(at, false));
        }

        [Fact]
        public void ASpeedZeroAnimationAModuleStillScrubs_IsNotHeld()
        {
            // FXModuleAnimateThrottle writes normalizedTime every physics frame at speed 0.
            Assert.Equal(-1.0, HeldAt(i => One(Clip(0f, i * 0.001f))));
            // It holds half a second after the last write.
            Assert.InRange(HeldAt(i => One(Clip(0f, System.Math.Min(i, 50) * 0.001f))), 1.499, 1.521);
        }

        [Fact]
        public void AMovingAnimation_IsNeverHeld()
        {
            Assert.Equal(-1.0, HeldAt(i => One(Clip(1f, i * 0.02f % 2f, Loop))));
            // Its readings standing still (a paused clock) prove nothing either.
            Assert.Equal(-1.0, HeldAt(i => One(Clip(1f, 1f, Loop))));
            Assert.Equal(-1.0, HeldAt(i => new List<PartParityClipReading> { Clip(0f, 0f), Clip(1f, 1f, Loop, 1f, "1:part/spin") }));
        }

        [Fact]
        public void AClampForeverPastTheEndItRunsTo_IsHeldThoughItsTimeStillRuns()
        {
            Assert.InRange(HeldAt(i => One(Clip(1f, 2f + i * 0.02f))), 0.499, 0.521);
            Assert.InRange(HeldAt(i => One(Clip(-1f, -i * 0.02f))), 0.499, 0.521);
            // The other wrap modes start over or fold back past the end.
            Assert.False(PartParityAnimationHold.CannotAdvance(One(Clip(1f, 2.5f, Loop))));
            Assert.False(PartParityAnimationHold.CannotAdvance(One(Clip(1f, 1.9f))));
            Assert.False(PartParityAnimationHold.CannotAdvance(One(Clip(-1f, 2.5f))));
        }

        [Fact]
        public void NoReading_IsNeverHeld()
        {
            Assert.Equal(-1.0, HeldAt(i => null));
            Assert.Equal(-1.0, HeldAt(i => new List<PartParityClipReading>()));
        }

        [Fact]
        public void OneSlowFrame_DoesNotProveTheHold()
        {
            var hold = new PartParityAnimationHold();
            Assert.False(hold.Observe(0.0, One(Clip(0f, 0f))));
            Assert.False(hold.Observe(3.0, One(Clip(0f, 0f))));
            for (int i = 1; i < PartParityAnimationHold.HoldFrames - 1; i++) Assert.False(hold.Observe(3.0 + i * 0.02, One(Clip(0f, 0f))));
            Assert.True(hold.Observe(4.0, One(Clip(0f, 0f))));
        }

        [Fact]
        public void EveryPoseInput_RestartsTheHold()
        {
            var a = Clip(0f, 1f);
            PartParityClipReading b;
            b = a; b.Weight = 0.5f; Assert.False(PartParityAnimationHold.SamePose(One(a), One(b)));
            b = a; b.Layer = 1; Assert.False(PartParityAnimationHold.SamePose(One(a), One(b)));
            b = a; b.BlendMode = 1; Assert.False(PartParityAnimationHold.SamePose(One(a), One(b)));
            b = a; b.WrapMode = Loop; Assert.False(PartParityAnimationHold.SamePose(One(a), One(b)));
            b = a; b.Key = "1:part/clip"; Assert.False(PartParityAnimationHold.SamePose(One(a), One(b)));
            b = a; b.Time = 1.0000001f; Assert.False(PartParityAnimationHold.SamePose(One(a), One(b)));
            Assert.True(PartParityAnimationHold.SamePose(One(a), One(a)));
            Assert.False(PartParityAnimationHold.SamePose(One(a), new List<PartParityClipReading> { a, a }));
        }

        // ----- the settle probe -----

        [Fact]
        public void TheProbeReadsAtTheMinimumThenAfterTheStillWindowThenAtTheEnd()
        {
            Assert.False(PartParitySettleProbe.ReadingDue(0.49, false, null, false));
            Assert.True(PartParitySettleProbe.ReadingDue(0.5, false, null, false));
            Assert.False(PartParitySettleProbe.ReadingDue(0.6, false, 0.5, false));
            Assert.True(PartParitySettleProbe.ReadingDue(0.71, false, 0.5, false));
            Assert.False(PartParitySettleProbe.ReadingDue(1.0, false, 0.5, true));
            Assert.True(PartParitySettleProbe.ReadingDue(5.0, true, 0.5, true));
            // A wait that ended before the early look has nothing to compare.
            Assert.False(PartParitySettleProbe.ReadingDue(0.52, true, null, false));
            Assert.False(PartParitySettleProbe.ReadingDue(0.6, true, 0.5, false));
        }

        private static PartParitySettleReading Look(double at, string pose, string colours, int coverage, int shape, double iou, int missing = 0)
            => new PartParitySettleReading
            {
                AtSeconds = at, Pose = pose, Colours = colours, States = "s", CoveragePx = coverage,
                Capture = new PartParityCaseSummary { MaxShapeBlobPx = shape, MaxColorBlobPx = 0, MinIou = iou, MissingRendered = missing, ExtraRendered = 0 },
            };

        [Fact]
        public void TheProbeCountsWhatTheCandidateRuleWouldReleaseAndGetWrong()
        {
            var t = new PartParitySettleTotals();
            // Moving between the first two looks: the rule keeps waiting, its deltas do not count.
            PartParitySettleProbe.Add(t, Look(0.5, "a", "c", 0, 0, 1), Look(0.7, "b", "c", 100, 90, 0.5), Look(5, "d", "c", 900, 0, 1));
            // Still, and still the same at the end.
            PartParitySettleProbe.Add(t, Look(0.5, "a", "c", 0, 0, 1), Look(0.7, "a", "c", 100, 4, 0.99), Look(5, "a", "c", 103, 1, 0.98));
            Assert.Equal("settle probe step label=pp1: cases=2 released=1 wrong=0 maxCoverageDelta=3 maxShapeDelta=3 "
                + "maxColorDelta=0 maxIouDelta=0.0100 rendererDiffers=0", PartParitySettleProbe.FormatTotals("pp1", t));
            // Still at first, moved later (a colour alone counts): the rule would be wrong here.
            PartParitySettleProbe.Add(t, Look(0.5, "a", "c", 0, 0, 1), Look(0.7, "a", "c", 100, 0, 1), Look(5, "a", "e", 100, 0, 1, 1));
            Assert.Equal(2, t.Released);
            Assert.Equal(1, t.Wrong);
            Assert.Equal(1, t.RendererDiffers);
        }

        [Fact]
        public void TheProbeLineNamesTheWaitTheLooksAndEachFigureEarlyAndLate()
        {
            string line = PartParitySettleProbe.Format("fan__base", PartParitySettleProbe.WaitStowed,
                Look(0.5, "a", "c", 0, 0, 1), Look(0.7, "a", "c", 100, 4, 0.99), Look(5.01, "b", "c", 103, 1, 0.98));
            Assert.Equal("settle probe fan__base: wait=stowed released=true sameLook=false at=0.50/0.70/5.01s pose=a/a/b colours=c/c/c "
                + "coverage=100/103 maxShapeBlob=4/1 maxColorBlob=0/0 minIou=0.9900/0.9800 missing=0/0 extra=0/0 states[s] end[s]", line);
            // A capture that failed reads as no figure, never as a match.
            var none = new PartParitySettleReading { AtSeconds = 0.7, Pose = "a", Colours = "c" };
            Assert.Contains("maxShapeBlob=-/1", PartParitySettleProbe.Format("x", "state", none, none, Look(5, "a", "c", 1, 1, 1)));
        }

        [Fact]
        public void TheReadingsPrintForTheLog()
        {
            Assert.Equal("0:part/clip speed=0 wrap=8 t=0.5 w=1", PartParityAnimationHold.Describe(One(Clip(0f, 1f))));
            Assert.Equal("no enabled state", PartParityAnimationHold.Describe(null));
        }
    }
}
