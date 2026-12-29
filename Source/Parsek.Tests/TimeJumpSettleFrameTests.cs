using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The map probe's time-jump settle window (todo V16M-ICON-OFF-ORBIT-AT-TIMEJUMP-LANDING).
    /// A jump sets the clock mid-frame while body rotation and <c>Planetarium.Zup</c> catch up on
    /// the next physics tick, so the icon-off-orbit check skips the jump frame and one frame after.
    /// </summary>
    [Collection("Sequential")]
    public class TimeJumpSettleFrameTests : IDisposable
    {
        public void Dispose()
        {
            MapRenderTrace.TimeJumpFrameOverrideForTesting = null;
            MapRenderTrace.TimeJumpClocksOverrideForTesting = null;
            TimeJumpManager.SetLastClockSetForTesting(int.MinValue, double.NaN, double.NaN);
            ParsekLog.ResetTestOverrides();
        }

        // Lane V8F-eve-loop-faithful, the 120 s jump (todo V8F-ICON-TELEPORT-AFTER-INERTIAL-JUMP):
        // the jump ran on frame 9024 from 31437000.06 to 31437120.0; the probe sampled frame 9024 at
        // the new clock with every icon still at the old one, and frame 9025 at 31437120.02.
        private const double V8FPreJumpUT = 31437000.06;
        private const double V8FPostJumpUT = 31437120.0;
        private const double V8FNextSampleUT = 31437120.02;
        private const int V8FJumpFrame = 9024;
        // The looped Kerbal X's heliocentric leg (sma 11588468599 m, ecc 0.1511, the Sun's mu).
        private const double V8FSma = 11588468599.0;
        private const double V8FEcc = 0.1511;
        private const double SunMu = 1.1723328e18;
        // The largest raise of the lane (pid 3473150535).
        private const double V8FLargestDPos = 1389279.0;

        [Fact]
        public void ResolveIconStepDeltaUT_StepFromAJumpFrameSample_SpansTheWholeJump()
        {
            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                V8FNextSampleUT, true, V8FPostJumpUT, V8FJumpFrame, V8FJumpFrame,
                V8FPreJumpUT, V8FPostJumpUT, out bool spans);
            Assert.True(spans);
            Assert.Equal(V8FNextSampleUT - V8FPreJumpUT, delta, 6);
        }

        [Fact]
        public void ResolveIconStepDeltaUT_NoFixedUpdateYet_SpansTheJumpFromALaterFrame()
        {
            // A frame with no fixed update after the jump keeps the clock (and every icon) where the
            // jump left them; the first step after a fixed update still carries the whole jump.
            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                V8FNextSampleUT, true, V8FPostJumpUT, V8FJumpFrame + 1, V8FJumpFrame,
                V8FPreJumpUT, V8FPostJumpUT, out bool spans);
            Assert.True(spans);
            Assert.Equal(V8FNextSampleUT - V8FPreJumpUT, delta, 6);
        }

        [Fact]
        public void ResolveIconStepDeltaUT_LastFrameOfTheWindow_StillSpansTheJump()
        {
            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                V8FNextSampleUT, true, V8FPostJumpUT,
                V8FJumpFrame + MapRenderTrace.TimeJumpStepSpanFrameWindow, V8FJumpFrame,
                V8FPreJumpUT, V8FPostJumpUT, out bool spans);
            Assert.True(spans);
            Assert.Equal(V8FNextSampleUT - V8FPreJumpUT, delta, 6);
        }

        [Theory]
        // One frame past the window: a fixed update has run, the matching clock is a coincidence.
        [InlineData(1)]
        // A load whose clock equals an old jump's target, thousands of frames later.
        [InlineData(50000)]
        public void ResolveIconStepDeltaUT_SampleLongAfterTheJumpFrame_GetsNoWidenedSpan(int framesPastWindow)
        {
            int prevFrame = V8FJumpFrame + MapRenderTrace.TimeJumpStepSpanFrameWindow + framesPastWindow;
            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                V8FNextSampleUT, true, V8FPostJumpUT, prevFrame, V8FJumpFrame,
                V8FPreJumpUT, V8FPostJumpUT, out bool spans);
            Assert.False(spans);
            Assert.Equal(V8FNextSampleUT - V8FPostJumpUT, delta, 6);
        }

        [Fact]
        public void ResolveIconStepDeltaUT_PrevFrameNearIntMax_DoesNotOverflowIntoTheWindow()
        {
            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                V8FNextSampleUT, true, V8FPostJumpUT, int.MaxValue, 0,
                V8FPreJumpUT, V8FPostJumpUT, out bool spans);
            Assert.False(spans);
            Assert.Equal(V8FNextSampleUT - V8FPostJumpUT, delta, 6);
        }

        [Fact]
        public void ForgetLastClockSet_ClearsTheJumpFrameAndClocks_AndLogsOnce()
        {
            var lines = new System.Collections.Generic.List<string>();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            TimeJumpManager.SetLastClockSetForTesting(V8FJumpFrame, V8FPreJumpUT, V8FPostJumpUT);

            TimeJumpManager.ForgetLastClockSet("scene-switch");

            Assert.Equal(int.MinValue, TimeJumpManager.LastClockSetFrame);
            Assert.True(double.IsNaN(TimeJumpManager.LastClockSetPreJumpUT));
            Assert.True(double.IsNaN(TimeJumpManager.LastClockSetUT));
            Assert.Equal(int.MinValue, MapRenderTrace.LastTimeJumpFrame());
            Assert.Contains(lines, l => l.Contains("[TimeJump]")
                && l.Contains("Time-jump clock-set record cleared: reason=scene-switch frame=9024"));

            // Nothing recorded: a second clear is silent.
            int before = lines.Count;
            TimeJumpManager.ForgetLastClockSet("scene-switch");
            Assert.Equal(before, lines.Count);
        }

        [Fact]
        public void SceneSwitch_ForgetsTheLastJump()
        {
            string source = SourceScanText.StripCSharpComments(
                ReadParsekSource("Controllers/ParsekScenario.SceneTransitions.cs"));
            string handler = MethodBody(source, "private void OnGameSceneSwitchClearEscrow(");
            Assert.Contains("TimeJumpManager.ForgetLastClockSet(", handler);
        }

        [Theory]
        // An ordinary step, no jump yet.
        [InlineData(1000.02, true, 1000.0, 50, int.MinValue, double.NaN, double.NaN, 0.02)]
        // The previous sample was taken before the jump frame.
        [InlineData(V8FPostJumpUT, true, V8FPreJumpUT, V8FJumpFrame - 1, V8FJumpFrame, V8FPreJumpUT, V8FPostJumpUT, V8FPostJumpUT - V8FPreJumpUT)]
        // A fixed update ran after the jump (the clock moved on): an ordinary step again.
        [InlineData(V8FNextSampleUT + 0.02, true, V8FNextSampleUT, V8FJumpFrame + 1, V8FJumpFrame, V8FPreJumpUT, V8FPostJumpUT, 0.02)]
        // A jump made after the probe ran in its frame: that sample kept its own (pre-jump) clock.
        [InlineData(V8FNextSampleUT, true, V8FPreJumpUT, V8FJumpFrame, V8FJumpFrame, V8FPreJumpUT, V8FPostJumpUT, V8FNextSampleUT - V8FPreJumpUT)]
        // No clocks recorded for the jump: the ordinary step.
        [InlineData(V8FNextSampleUT, true, V8FPostJumpUT, V8FJumpFrame, V8FJumpFrame, double.NaN, double.NaN, V8FNextSampleUT - V8FPostJumpUT)]
        // No previous sample.
        [InlineData(V8FNextSampleUT, false, 0.0, int.MinValue, V8FJumpFrame, V8FPreJumpUT, V8FPostJumpUT, 0.0)]
        public void ResolveIconStepDeltaUT_OtherSteps_KeepTheirOwnClockAdvance(
            double currentUT, bool hasPrev, double prevUT, int prevFrame, int jumpFrame,
            double preUT, double postUT, double expected)
        {
            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                currentUT, hasPrev, prevUT, prevFrame, jumpFrame, preUT, postUT, out bool spans);
            Assert.False(spans);
            Assert.Equal(expected, delta, 6);
        }

        [Fact]
        public void V8FJumpStep_TheLaneRaiseWasTheJumpItself_AndARealTeleportStillRaises()
        {
            double maxSpeed = MapRenderTrace.ComputeMaxOrbitalSpeedMeters(V8FSma, V8FEcc, SunMu, 0.0);

            // Before the fix the step was measured over 0.02 s: the lane's raise.
            double oldExpected = maxSpeed * (V8FNextSampleUT - V8FPostJumpUT);
            Assert.True(MapRenderTrace.IsIconJump(
                V8FLargestDPos, oldExpected, V8FJumpFrame + 1, int.MinValue,
                justReset: false, bodyChanged: false));

            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                V8FNextSampleUT, true, V8FPostJumpUT, V8FJumpFrame, V8FJumpFrame,
                V8FPreJumpUT, V8FPostJumpUT, out _);
            double expected = maxSpeed * delta;
            Assert.False(MapRenderTrace.IsIconJump(
                V8FLargestDPos, expected, V8FJumpFrame + 1, int.MinValue,
                justReset: false, bodyChanged: false));

            // An icon thrown off its orbit across the jump by more than the jump's own motion bound
            // still raises on that step.
            double realTeleport = expected * MapRenderTrace.ExpectedMotionMultiplier * 2.0;
            Assert.True(MapRenderTrace.IsIconJump(
                realTeleport, expected, V8FJumpFrame + 1, int.MinValue,
                justReset: false, bodyChanged: false));
        }

        [Fact]
        public void LastTimeJumpClocks_HonoursTheTestOverride()
        {
            MapRenderTrace.TimeJumpClocksOverrideForTesting = () => (10.0, 130.0);
            MapRenderTrace.LastTimeJumpClocks(out double pre, out double post);
            Assert.Equal(10.0, pre);
            Assert.Equal(130.0, post);
        }

        [Fact]
        public void Probe_MeasuresTheConicTeleportStepOverTheJumpSpan()
        {
            string source = SourceScanText.StripCSharpComments(ReadParsekSource("MapRender/MapRenderProbe.cs"));
            int resolve = source.IndexOf("MapRenderTrace.ResolveIconStepDeltaUT(", StringComparison.Ordinal);
            int expected = source.IndexOf("ComputeExpectedMotionMeters(conicMaxSpeed, deltaUT)", StringComparison.Ordinal);
            int jump = source.IndexOf("MapRenderTrace.IsIconJump(", StringComparison.Ordinal);
            Assert.True(resolve >= 0, "the conic teleport step no longer resolves its clock span");
            Assert.True(expected > resolve, "the expected motion is no longer read from the resolved span");
            Assert.True(jump > expected, "the jump predicate moved ahead of the resolved span");
            Assert.Contains("prevSampleFrame[pid] = frame;", source);
        }

        [Theory]
        [InlineData(100, 100, true)]   // the jump frame itself
        [InlineData(101, 100, true)]   // the one frame of slack
        [InlineData(102, 100, false)]  // settled: a real off-orbit icon reports here
        [InlineData(99, 100, false)]   // before the jump
        [InlineData(100, int.MinValue, false)] // no jump yet
        public void IsTimeJumpSettleFrame_CoversTheJumpFrameAndOneMore(
            int currentFrame, int jumpFrame, bool expected)
        {
            Assert.Equal(expected, MapRenderTrace.IsTimeJumpSettleFrame(currentFrame, jumpFrame));
            // The conic icon step is left unjudged on the same frames, in a turning world frame only (lane V3S).
            Assert.Equal(expected, MapRenderTrace.IsJumpStepInTurningFrame(
                RotatingFrameCompensation.PairKind.Rotating, currentFrame, jumpFrame, stepSpansTimeJump: false));
            Assert.False(MapRenderTrace.IsJumpStepInTurningFrame(
                RotatingFrameCompensation.PairKind.NotRotating, currentFrame, jumpFrame, stepSpansTimeJump: true));
        }

        // Lane FFL-8, run 2026-12-29_0145 (todo TRACER-JUMP-TURN-READ-A-FRAME-LATE): the jump ran on
        // frame 15057, frame 15058 passed without a fixed update, and frame 15059 raised
        // "TELEPORT dPos=3128021m = 16x expected(197912m) ... dPosWorld=257m ... frameRot=3.8116".
        private const int FFL8JumpFrame = 15057;
        private const double FFL8PreJumpUT = 44063847.315809757;
        private const double FFL8PostJumpUT = 44064075.455807813;
        private const double FFL8RaiseUT = 44064075.475807813;
        private const double FFL8TurnDeg = 3.8116;
        private const double FFL8DPos = 3128021.0;
        private const double FFL8Expected = 197912.0;

        [Fact]
        public void FFL8_TheTurnReadTwoFramesAfterTheJump_IsNoTeleport()
        {
            // The raise was the turn alone: an icon that stands still at the line's bodyRelPos, measured
            // with the turn that arrives on this step, reads the line's dPos to within the 257 m it moved.
            var icon = new Vector3d(-40129422.37, 4107539.03, -24530038.45);
            Assert.InRange(RotatingFrameCompensation.InertialStepMeters(icon, icon, FFL8TurnDeg),
                FFL8DPos - 300.0, FFL8DPos + 300.0);

            // Frame 15058 still read the jump's clock, so the step to 15059 spans the whole jump: the
            // expected motion of the lane's line.
            double maxSpeed = MapRenderTrace.ComputeMaxOrbitalSpeedMeters(-5862427.0, 9.0315, 3.5316e12, 0.0);
            double delta = MapRenderTrace.ResolveIconStepDeltaUT(
                FFL8RaiseUT, true, FFL8PostJumpUT, FFL8JumpFrame + 1, FFL8JumpFrame,
                FFL8PreJumpUT, FFL8PostJumpUT, out bool spans);
            Assert.True(spans);
            Assert.InRange(maxSpeed * delta, FFL8Expected - 100.0, FFL8Expected + 100.0);
            Assert.True(MapRenderTrace.IsIconJump(
                FFL8DPos, FFL8Expected, FFL8JumpFrame + 2, int.MinValue, justReset: false, bodyChanged: false));

            // Past the settle frames, so only the span tells that the turn belongs to the jump.
            Assert.False(MapRenderTrace.IsTimeJumpSettleFrame(FFL8JumpFrame + 2, FFL8JumpFrame));
            Assert.True(MapRenderTrace.IsJumpStepInTurningFrame(
                RotatingFrameCompensation.PairKind.Rotating, FFL8JumpFrame + 2, FFL8JumpFrame, spans));

            // The next step is an ordinary one again: a real teleport raises there.
            MapRenderTrace.ResolveIconStepDeltaUT(
                FFL8RaiseUT + 0.02, true, FFL8RaiseUT, FFL8JumpFrame + 2, FFL8JumpFrame,
                FFL8PreJumpUT, FFL8PostJumpUT, out bool nextSpans);
            Assert.False(MapRenderTrace.IsJumpStepInTurningFrame(
                RotatingFrameCompensation.PairKind.Rotating, FFL8JumpFrame + 3, FFL8JumpFrame, nextSpans));
        }

        [Theory]
        [InlineData(0, FFL8PostJumpUT, true)]
        [InlineData(1, FFL8RaiseUT, true)]      // the frame of slack, clock moved on or not
        [InlineData(2, FFL8PostJumpUT, true)]   // no fixed update yet: still the pre-jump Zup
        [InlineData(8, FFL8PostJumpUT, true)]
        [InlineData(9, FFL8PostJumpUT, false)]  // a clock that only happens to match
        [InlineData(2, FFL8RaiseUT, false)]     // a fixed update ran: a real fault reports here
        [InlineData(-1, FFL8PostJumpUT, false)]
        public void IsTimeJumpSettling_LastsUntilTheFirstFixedUpdate(int framesAfter, double currentUT, bool expected)
        {
            Assert.Equal(expected, MapRenderTrace.IsTimeJumpSettling(
                FFL8JumpFrame + framesAfter, currentUT, FFL8JumpFrame, FFL8PostJumpUT));
            MapRenderTrace.TimeJumpFrameOverrideForTesting = () => FFL8JumpFrame;
            MapRenderTrace.TimeJumpClocksOverrideForTesting = () => (FFL8PreJumpUT, FFL8PostJumpUT);
            Assert.Equal(expected, MapRenderTrace.IsSettlingAfterLastTimeJump(FFL8JumpFrame + framesAfter, currentUT));
        }

        [Fact]
        public void IsTimeJumpSettling_NoJumpOrNoClock_IsFalse()
        {
            Assert.False(MapRenderTrace.IsTimeJumpSettling(100, 0.0, int.MinValue, double.NaN));
            Assert.False(MapRenderTrace.IsTimeJumpSettling(102, 0.0, 100, double.NaN));
        }

        [Fact]
        public void Probe_LeavesTheStepThatSpansTheJumpUnjudgedInATurningFrame()
        {
            string source = SourceScanText.StripCSharpComments(ReadParsekSource("MapRender/MapRenderProbe.cs"));
            string flat = System.Text.RegularExpressions.Regex.Replace(source, @"\s+", " ");
            Assert.Contains("!MapRenderTrace.IsJumpStepInTurningFrame(framePair, frame, timeJumpFrame, stepSpansTimeJump)", flat);
        }

        [Fact]
        public void LastTimeJumpFrame_HonoursTheTestOverride()
        {
            MapRenderTrace.TimeJumpFrameOverrideForTesting = () => 4242;
            Assert.Equal(4242, MapRenderTrace.LastTimeJumpFrame());
        }

        [Fact]
        public void BothJumpPaths_StampTheClockSetFrameRightAfterSettingTheClock()
        {
            string source = SourceScanText.StripCSharpComments(ReadParsekSource("Controllers/TimeJumpManager.cs"));
            const string arm = "ArmTimeJumpLaunchAutoRecordSuppression(";

            string helper = MethodBody(source, "private static void ArmTimeJumpLaunchAutoRecordSuppression(");
            Assert.Contains("LastClockSetFrame = Time.frameCount;", helper);
            Assert.Contains("LastClockSetPreJumpUT = preJumpUT;", helper);
            Assert.Contains("LastClockSetUT = Planetarium.GetUniversalTime();", helper);

            foreach (string signature in new[]
            {
                "internal static void ExecuteJump(",
                "internal static void ExecuteForwardJump(",
            })
            {
                string body = MethodBody(source, signature);
                int setUt = body.IndexOf("Planetarium.SetUniversalTime(targetUT);", StringComparison.Ordinal);
                int stamp = body.IndexOf(arm, StringComparison.Ordinal);
                Assert.True(setUt >= 0, signature + " no longer sets the clock");
                Assert.True(stamp > setUt, signature + " must stamp the clock-set frame after setting the clock");
                Assert.True(stamp - setUt < 200, signature + " must stamp the clock-set frame right after setting the clock");
            }
        }

        [Fact]
        public void Probe_GatesIconOffOrbitOnTheSettleWindow()
        {
            string source = SourceScanText.StripCSharpComments(ReadParsekSource("MapRender/MapRenderProbe.cs"));
            int settle = source.IndexOf(
                "MapRenderTrace.IsSettlingAfterLastTimeJump(frame, currentUT)",
                StringComparison.Ordinal);
            int gate = source.IndexOf("if (offOrbitAngle && !timeJumpSettling", StringComparison.Ordinal);
            int emit = source.IndexOf("\"icon-off-orbit\",", StringComparison.Ordinal);
            Assert.True(settle >= 0, "the probe no longer reads the settle window");
            Assert.True(gate > settle, "the off-orbit raise is no longer gated on the settle window");
            Assert.True(emit > gate, "the off-orbit raise moved out from under the settle gate");
        }

        private static string MethodBody(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "signature not found: " + signature);
            int open = source.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(open, i - open + 1);
                }
            }
            throw new InvalidOperationException("unbalanced braces after " + signature);
        }

        private static string ReadParsekSource(string relPath)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(
                root, "Source", "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "Source file not found at " + path);
            return File.ReadAllText(path);
        }
    }
}
