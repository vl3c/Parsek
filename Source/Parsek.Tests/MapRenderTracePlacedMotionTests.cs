using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure halves of the map render tracer's Placed icon checks (map icons step 6b):
    /// the icon-teleport bound across Placed frames, the history speed it carries between
    /// frames, the escape-speed bound, and the faithful-parity summary line and its class-split
    /// rate key. Every member under test is a pure static, so no shared state is touched.
    /// </summary>
    public class MapRenderTracePlacedMotionTests
    {
        // Kerbin and the Mun (stock).
        private const double KerbinMu = 3.5316e12;
        private const double KerbinRadius = 600000.0;
        private const double MunMu = 6.5138398e10;

        private static MapRenderTrace.PlacedMotionVerdict Judge(
            MapRenderTrace.IconMotionStep step,
            double dPos,
            double deltaUT,
            double historySpeed,
            double escapeSpeed,
            double conicSpeedNow = double.NaN,
            double previousSampleUT = 100.0,
            double sampleUTNow = 100.0,
            int currentFrame = 500,
            int floatingOriginShiftFrame = int.MinValue,
            bool justReset = false,
            bool iconSuppressedNow = false,
            bool suppressionLifted = false,
            bool bodyChanged = false,
            bool timeJumpSettling = false)
        {
            return MapRenderTrace.JudgePlacedIconStep(
                step, dPos, deltaUT, historySpeed, escapeSpeed, conicSpeedNow,
                previousSampleUT, sampleUTNow, currentFrame, floatingOriginShiftFrame,
                justReset, iconSuppressedNow, suppressionLifted, bodyChanged, timeJumpSettling);
        }

        [Fact]
        public void ClassifyIconMotionStep_CoversTheFourPairs()
        {
            Assert.Equal(MapRenderTrace.IconMotionStep.ConicToConic,
                MapRenderTrace.ClassifyIconMotionStep(false, false));
            Assert.Equal(MapRenderTrace.IconMotionStep.ConicToPlaced,
                MapRenderTrace.ClassifyIconMotionStep(false, true));
            Assert.Equal(MapRenderTrace.IconMotionStep.PlacedToConic,
                MapRenderTrace.ClassifyIconMotionStep(true, false));
            Assert.Equal(MapRenderTrace.IconMotionStep.PlacedToPlaced,
                MapRenderTrace.ClassifyIconMotionStep(true, true));
        }

        [Fact]
        public void ComputeEscapeSpeed_IsSqrtTwoMuOverRAndZeroWhenDegenerate()
        {
            Assert.Equal(Math.Sqrt(2.0 * KerbinMu / KerbinRadius),
                MapRenderTrace.ComputeEscapeSpeedMeters(KerbinMu, KerbinRadius), 9);
            Assert.InRange(MapRenderTrace.ComputeEscapeSpeedMeters(KerbinMu, KerbinRadius), 3430.0, 3432.0);
            Assert.Equal(0.0, MapRenderTrace.ComputeEscapeSpeedMeters(0.0, KerbinRadius));
            Assert.Equal(0.0, MapRenderTrace.ComputeEscapeSpeedMeters(KerbinMu, 0.0));
            Assert.Equal(0.0, MapRenderTrace.ComputeEscapeSpeedMeters(double.NaN, KerbinRadius));
            Assert.Equal(0.0, MapRenderTrace.ComputeEscapeSpeedMeters(KerbinMu, double.PositiveInfinity));
        }

        [Fact]
        public void PlacedToPlaced_HighWarpRecordedMotion_IsNotATeleport()
        {
            // Low Kerbin orbit at 100000x: ~2 000 s of recorded motion per frame at 2.2 km/s is
            // 4 400 km, far over the 1 000 km floor. The history speed carries it.
            double escape = MapRenderTrace.ComputeEscapeSpeedMeters(KerbinMu, 680000.0);
            MapRenderTrace.PlacedMotionVerdict v = Judge(
                MapRenderTrace.IconMotionStep.PlacedToPlaced,
                dPos: 4_400_000.0, deltaUT: 2000.0, historySpeed: 2200.0, escapeSpeed: escape);
            Assert.True(v.Judged);
            Assert.False(v.Jump);
            Assert.Null(v.SkipReason);
            Assert.Equal(escape, v.SpeedReference); // escape (~3.2 km/s) is the larger bound
            Assert.Equal(4.0 * escape * 2000.0, v.ThresholdMeters, 3);
        }

        [Fact]
        public void PlacedToPlaced_RealJumpAtOneX_IsCaught_WhereTheCarrierBoundWasBlind()
        {
            // A pose that leaps 3 000 km in one 0.02 s frame near the Mun.
            double dPos = 3_000_000.0, dt = 0.02;
            double escape = MapRenderTrace.ComputeEscapeSpeedMeters(MunMu, 210000.0);
            MapRenderTrace.PlacedMotionVerdict v = Judge(
                MapRenderTrace.IconMotionStep.PlacedToPlaced, dPos, dt, historySpeed: 600.0, escapeSpeed: escape);
            Assert.True(v.Judged);
            Assert.True(v.Jump);
            Assert.Equal(MapRenderTrace.IconJumpFloorMeters, v.ThresholdMeters);

            // Mutation contrast: the old check bounded the step by the carrier orbit's speed,
            // which the Placed writer reseeds from the pose with a finite-difference velocity,
            // so it already contains this very step (dPos / dt). That bound can never raise.
            double carrierSpeed = dPos / dt;
            Assert.False(MapRenderTrace.IsIconJump(
                dPos, carrierSpeed * dt, 500, int.MinValue, justReset: false, bodyChanged: false));
        }

        [Fact]
        public void PlacedToPlaced_AJumpJustOverTheBound_IsCaughtAndJustUnderIsNot()
        {
            // At 10000x on Kerbin (dt 200 s, history 2 300 m/s, escape 3 431 m/s at the surface).
            double escape = MapRenderTrace.ComputeEscapeSpeedMeters(KerbinMu, KerbinRadius);
            double threshold = 4.0 * escape * 200.0;
            Assert.True(threshold > MapRenderTrace.IconJumpFloorMeters);
            Assert.False(Judge(MapRenderTrace.IconMotionStep.PlacedToPlaced,
                threshold * 0.999, 200.0, 2300.0, escape).Jump);
            Assert.True(Judge(MapRenderTrace.IconMotionStep.PlacedToPlaced,
                threshold * 1.001, 200.0, 2300.0, escape).Jump);
        }

        [Fact]
        public void PlacedToPlaced_NoHistory_IsNotJudgedAndSeedsTheHistory()
        {
            MapRenderTrace.PlacedMotionVerdict v = Judge(
                MapRenderTrace.IconMotionStep.PlacedToPlaced, 9_000_000.0, 0.02, double.NaN, 3000.0);
            Assert.False(v.Judged);
            Assert.False(v.Jump);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipNoHistory, v.SkipReason);
            double next = MapRenderTrace.NextPlacedMotionHistorySpeed(
                MapRenderTrace.IconMotionStep.PlacedToPlaced, v, 100.0, 0.05, double.NaN, double.NaN);
            Assert.Equal(2000.0, next, 9);
        }

        [Fact]
        public void PlacedToPlaced_ClockRanBackward_IsALoopWrapSkip()
        {
            MapRenderTrace.PlacedMotionVerdict wrap = Judge(
                MapRenderTrace.IconMotionStep.PlacedToPlaced, 9_000_000.0, 0.02, 600.0, 3000.0,
                previousSampleUT: 5000.0, sampleUTNow: 1000.0);
            Assert.False(wrap.Judged);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipClockWrap, wrap.SkipReason);

            // Within the slack it is judged (two pose sources a hair apart).
            MapRenderTrace.PlacedMotionVerdict slack = Judge(
                MapRenderTrace.IconMotionStep.PlacedToPlaced, 9_000_000.0, 0.02, 600.0, 3000.0,
                previousSampleUT: 5000.0, sampleUTNow: 4999.5);
            Assert.True(slack.Judged);
            Assert.True(slack.Jump);

            // A non-finite clock on either side is not a wrap.
            Assert.True(Judge(MapRenderTrace.IconMotionStep.PlacedToPlaced, 9_000_000.0, 0.02, 600.0, 3000.0,
                previousSampleUT: double.NaN, sampleUTNow: 1000.0).Jump);

            // Only Placed -> Placed reads the record clock; a handoff step is still judged.
            Assert.True(Judge(MapRenderTrace.IconMotionStep.ConicToPlaced, 9_000_000.0, 0.02, 600.0, 3000.0,
                previousSampleUT: 5000.0, sampleUTNow: 1000.0).Jump);

            // The wrap forgets the history: the next step starts a fresh run.
            Assert.True(double.IsNaN(MapRenderTrace.NextPlacedMotionHistorySpeed(
                MapRenderTrace.IconMotionStep.PlacedToPlaced, wrap, 9_000_000.0, 0.02, 600.0, double.NaN)));
        }

        [Fact]
        public void Skips_ComeInTheConicChecksOrder()
        {
            var s = MapRenderTrace.IconMotionStep.PlacedToPlaced;
            Assert.Equal(MapRenderTrace.PlacedMotionSkipJustReset, Judge(s, 9e6, 0.02, 600.0, 3000.0,
                justReset: true, iconSuppressedNow: true, bodyChanged: true).SkipReason);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipSuppressed, Judge(s, 9e6, 0.02, 600.0, 3000.0,
                iconSuppressedNow: true, suppressionLifted: true).SkipReason);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipSuppressionLift, Judge(s, 9e6, 0.02, 600.0, 3000.0,
                suppressionLifted: true, bodyChanged: true).SkipReason);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipBodyChanged, Judge(s, 9e6, 0.02, 600.0, 3000.0,
                bodyChanged: true).SkipReason);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipNonFinite, Judge(s, double.NaN, 0.02, 600.0, 3000.0)
                .SkipReason);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipFloatingOrigin, Judge(s, 9e6, 0.02, 600.0, 3000.0,
                currentFrame: 500, floatingOriginShiftFrame: 500).SkipReason);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipFloatingOrigin, Judge(s, 9e6, 0.02, 600.0, 3000.0,
                currentFrame: 501, floatingOriginShiftFrame: 500).SkipReason);
            Assert.Null(Judge(s, 9e6, 0.02, 600.0, 3000.0,
                currentFrame: 502, floatingOriginShiftFrame: 500).SkipReason);
            Assert.Equal(MapRenderTrace.PlacedMotionSkipTimeJump, Judge(s, 9e6, 0.02, 600.0, 3000.0,
                timeJumpSettling: true).SkipReason);
        }

        [Fact]
        public void ConicToPlaced_UsesTheConicsSpeedAndCatchesAHandoffLeap()
        {
            // The conic put the icon at one place; the pose is 5 000 km away a frame later.
            MapRenderTrace.PlacedMotionVerdict leap = Judge(
                MapRenderTrace.IconMotionStep.ConicToPlaced, 5_000_000.0, 0.02,
                historySpeed: 2300.0, escapeSpeed: 3000.0);
            Assert.True(leap.Judged);
            Assert.True(leap.Jump);

            // A handoff at high warp along the recorded motion does not raise.
            MapRenderTrace.PlacedMotionVerdict ok = Judge(
                MapRenderTrace.IconMotionStep.ConicToPlaced, 2_300.0 * 2000.0, 2000.0,
                historySpeed: 2300.0, escapeSpeed: 1000.0);
            Assert.True(ok.Judged);
            Assert.False(ok.Jump);
            Assert.Equal(2300.0, ok.SpeedReference);

            // Without a conic speed the escape speed alone still bounds it (never unjudged).
            Assert.True(Judge(MapRenderTrace.IconMotionStep.ConicToPlaced, 5_000_000.0, 0.02,
                historySpeed: double.NaN, escapeSpeed: 3000.0).Judged);
        }

        [Fact]
        public void PlacedToConic_TakesTheLargestOfHistoryEscapeAndTheNewConic()
        {
            MapRenderTrace.PlacedMotionVerdict v = Judge(
                MapRenderTrace.IconMotionStep.PlacedToConic, 1.0, 1000.0,
                historySpeed: 500.0, escapeSpeed: 800.0, conicSpeedNow: 9000.0);
            Assert.Equal(9000.0, v.SpeedReference);
            Assert.Equal(9000.0 * 1000.0, v.ExpectedMeters);
            Assert.False(v.Jump);
            Assert.True(Judge(MapRenderTrace.IconMotionStep.PlacedToConic, 4_000_000.0, 0.02,
                historySpeed: 500.0, escapeSpeed: 800.0, conicSpeedNow: 2000.0).Jump);
        }

        [Fact]
        public void NextHistorySpeed_FollowsTheRun()
        {
            var passed = new MapRenderTrace.PlacedMotionVerdict { Judged = true };
            var raised = new MapRenderTrace.PlacedMotionVerdict { Judged = true, Jump = true };
            var skipped = new MapRenderTrace.PlacedMotionVerdict
            {
                SkipReason = MapRenderTrace.PlacedMotionSkipBodyChanged,
            };
            var pp = MapRenderTrace.IconMotionStep.PlacedToPlaced;

            // Conic frames hand the conic's own speed on.
            Assert.Equal(1234.0, MapRenderTrace.NextPlacedMotionHistorySpeed(
                MapRenderTrace.IconMotionStep.ConicToConic, passed, 1.0, 1.0, 50.0, 1234.0));
            Assert.Equal(1234.0, MapRenderTrace.NextPlacedMotionHistorySpeed(
                MapRenderTrace.IconMotionStep.PlacedToConic, raised, 1.0, 1.0, 50.0, 1234.0));
            Assert.True(double.IsNaN(MapRenderTrace.NextPlacedMotionHistorySpeed(
                MapRenderTrace.IconMotionStep.ConicToConic, passed, 1.0, 1.0, 50.0, double.NaN)));

            // Conic -> Placed keeps the conic's speed when judged, forgets it when skipped.
            Assert.Equal(2300.0, MapRenderTrace.NextPlacedMotionHistorySpeed(
                MapRenderTrace.IconMotionStep.ConicToPlaced, passed, 9e6, 0.02, 2300.0, double.NaN));
            Assert.True(double.IsNaN(MapRenderTrace.NextPlacedMotionHistorySpeed(
                MapRenderTrace.IconMotionStep.ConicToPlaced, skipped, 9e6, 0.02, 2300.0, double.NaN)));

            // A passed step raises the history to the fastest step of the run, never lowers it.
            Assert.Equal(3000.0, MapRenderTrace.NextPlacedMotionHistorySpeed(pp, passed, 6000.0, 2.0, 2300.0, double.NaN));
            Assert.Equal(2300.0, MapRenderTrace.NextPlacedMotionHistorySpeed(pp, passed, 100.0, 2.0, 2300.0, double.NaN));
            // A teleport is not motion: the history stays.
            Assert.Equal(2300.0, MapRenderTrace.NextPlacedMotionHistorySpeed(pp, raised, 9e6, 0.02, 2300.0, double.NaN));
            // A zero UT advance (paused) keeps it.
            Assert.Equal(2300.0, MapRenderTrace.NextPlacedMotionHistorySpeed(pp, passed, 0.0, 0.0, 2300.0, double.NaN));
            // Any other skip forgets it.
            Assert.True(double.IsNaN(MapRenderTrace.NextPlacedMotionHistorySpeed(pp, skipped, 1.0, 1.0, 2300.0, double.NaN)));
        }

        [Fact]
        public void FaithfulParitySummary_IsInvariantAndKeepsTheSpecPrefix()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var skips = new List<KeyValuePair<string, int>>
                {
                    new KeyValuePair<string, int>("no-recording", 2),
                    new KeyValuePair<string, int>(MapRenderTrace.LensSkipPlacedIcon, 12345),
                };
                string line = MapRenderTrace.FormatFaithfulParitySummary(3, 0, skips);
                Assert.Equal(
                    "faithful-parity summary sampled=3 overTolerance=0 skip.no-recording=2 skip.placed-icon=12345",
                    line);
                // The committed lane pins read a prefix of this line.
                Assert.Matches(new Regex(@"faithful-parity summary sampled=[1-9][0-9]* overTolerance=0"), line);
                Assert.Equal("faithful-parity summary sampled=0 overTolerance=0",
                    MapRenderTrace.FormatFaithfulParitySummary(0, 0, null));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void FaithfulParitySummaryRateKey_IsClassSplit()
        {
            Assert.Equal(MapRenderTrace.FaithfulParitySummaryRateKeyMeasured,
                MapRenderTrace.ResolveFaithfulParitySummaryRateKey(1));
            Assert.Equal(MapRenderTrace.FaithfulParitySummaryRateKeySkipOnly,
                MapRenderTrace.ResolveFaithfulParitySummaryRateKey(0));
            Assert.NotEqual(MapRenderTrace.FaithfulParitySummaryRateKeyMeasured,
                MapRenderTrace.FaithfulParitySummaryRateKeySkipOnly);
        }
    }
}
