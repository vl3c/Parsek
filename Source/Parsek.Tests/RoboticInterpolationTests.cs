using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Ghost servo playback between the recorder's 4 Hz robotic samples (part parity M5) and the
    /// telescoping piston sleeves (M6): the segment planner and evaluator, the next-event index,
    /// the arm / clear / pose seam over a headless ghost state, an end-to-end replay of what the
    /// recorder's transition machine emits for a moving hinge, and stock's sleeve spread.
    /// </summary>
    [Collection("Sequential")]
    public class RoboticInterpolationTests : IDisposable
    {
        private const uint Pid = 4242;
        private readonly List<string> logLines = new List<string>();

        public RoboticInterpolationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static PartEvent Evt(PartEventType type, double ut, float value, int midx = 0, uint pid = Pid)
        {
            return new PartEvent
            {
                ut = ut, partPersistentId = pid, moduleIndex = midx, eventType = type,
                value = value, partName = "hinge.01",
            };
        }

        private static GhostPlaybackState StateWith(params RoboticGhostInfo[] infos)
        {
            var state = new GhostPlaybackState { roboticInfos = new Dictionary<ulong, RoboticGhostInfo>() };
            foreach (RoboticGhostInfo info in infos)
                state.roboticInfos[FlightRecorder.EncodeEngineKey(info.partPersistentId, info.moduleIndex)] = info;
            return state;
        }

        private static RoboticGhostInfo Servo(RoboticVisualMode mode, int midx = 0,
            string module = "ModuleRoboticServoHinge")
        {
            return new RoboticGhostInfo
            {
                partPersistentId = Pid, moduleIndex = midx, moduleName = module, visualMode = mode,
            };
        }

        // ----- TryPlanRoboticSegment -----

        [Theory]
        [InlineData(PartEventType.RoboticMotionStarted, PartEventType.RoboticPositionSample, true)]
        [InlineData(PartEventType.RoboticPositionSample, PartEventType.RoboticPositionSample, true)]
        [InlineData(PartEventType.RoboticPositionSample, PartEventType.RoboticMotionStopped, true)]
        [InlineData(PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, true)]
        [InlineData(PartEventType.RoboticMotionStopped, PartEventType.RoboticMotionStarted, false)]
        [InlineData(PartEventType.RoboticMotionStopped, PartEventType.RoboticPositionSample, false)]
        [InlineData(PartEventType.RoboticPositionSample, PartEventType.RoboticMotionStarted, false)]
        public void PlanSegment_BlendsOnlyInsideOneMotion(PartEventType from, PartEventType to, bool expected)
        {
            bool planned = GhostPlaybackLogic.TryPlanRoboticSegment(
                from, 10.0, 5f, to, 10.25, 9f, rotational: false, out double endUT, out float end);
            Assert.Equal(expected, planned);
            if (planned) Assert.Equal(9f, end);
            if (planned) Assert.Equal(10.25, endUT); // a Stopped within one hold keeps its own UT
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-0.1)]
        [InlineData(2.01)]
        [InlineData(double.NaN)]
        public void PlanSegment_RefusesBadGaps(double gap)
        {
            Assert.False(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 10.0, 5f,
                PartEventType.RoboticPositionSample, 10.0 + gap, 9f, false, out _, out _));
        }

        [Fact]
        public void PlanSegment_AcceptsTheLongestMovingGap()
        {
            Assert.True(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 10.0, 5f,
                PartEventType.RoboticPositionSample, 10.0 + GhostPlaybackLogic.MaxRoboticInterpolationGapSeconds,
                9f, false, out _, out _));
        }

        [Fact]
        public void PlanSegment_RefusesNonFiniteValues()
        {
            Assert.False(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 10.0, float.NaN,
                PartEventType.RoboticPositionSample, 10.25, 9f, false, out _, out _));
            Assert.False(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 10.0, 1f,
                PartEventType.RoboticPositionSample, 10.25, float.PositiveInfinity, false, out _, out _));
        }

        [Fact]
        public void PlanSegment_ASegmentClosedByAStopEndsOneStopHoldEarlier()
        {
            // The recorder reports the stop one hold after the last motion.
            Assert.True(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 10.0, 5f,
                PartEventType.RoboticMotionStopped, 10.6, 6f, false, out double endUT, out float end));
            Assert.Equal(10.6 - GhostPlaybackLogic.RoboticStopHoldSeconds, endUT, 9);
            Assert.Equal(6f, end);
            // A sample-to-sample segment ends at the next sample.
            Assert.True(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 10.0, 5f,
                PartEventType.RoboticPositionSample, 10.6, 6f, false, out endUT, out _));
            Assert.Equal(10.6, endUT);
            Assert.Equal(0.25, GhostPlaybackLogic.RoboticStopHoldSeconds);
        }

        [Fact]
        public void PlanSegment_RotationalTakesTheShortWayAcrossTheWrap()
        {
            Assert.True(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 1.0, 170f,
                PartEventType.RoboticPositionSample, 1.25, -170f, rotational: true, out _, out float up));
            Assert.Equal(190f, up, 1e-3f);
            Assert.True(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 1.0, -170f,
                PartEventType.RoboticPositionSample, 1.25, 170f, rotational: true, out _, out float down));
            Assert.Equal(-190f, down, 1e-3f);
            // A piston's metres never wrap.
            Assert.True(GhostPlaybackLogic.TryPlanRoboticSegment(
                PartEventType.RoboticPositionSample, 1.0, 170f,
                PartEventType.RoboticPositionSample, 1.25, -170f, rotational: false, out _, out float linear));
            Assert.Equal(-170f, linear);
        }

        // ----- EvaluateRoboticSegment -----

        [Theory]
        [InlineData(9.0, 2f)]
        [InlineData(10.0, 2f)]
        [InlineData(10.5, 4f)]
        [InlineData(10.75, 5f)]
        [InlineData(11.0, 6f)]
        [InlineData(20.0, 6f)]
        public void EvaluateSegment_LinearBlendClampedToItsEnds(double ut, float expected)
        {
            Assert.Equal(expected, GhostPlaybackLogic.EvaluateRoboticSegment(10.0, 2f, 11.0, 6f, ut), 1e-3f);
        }

        [Fact]
        public void EvaluateSegment_DegenerateSpanHoldsTheStart()
        {
            Assert.Equal(2f, GhostPlaybackLogic.EvaluateRoboticSegment(10.0, 2f, 10.0, 6f, 10.0));
            Assert.Equal(2f, GhostPlaybackLogic.EvaluateRoboticSegment(10.0, 2f, 11.0, 6f, double.NaN));
        }

        // ----- BuildRoboticNextEventIndex -----

        [Fact]
        public void NextEventIndex_LinksEachModuleSeparatelyAndSkipsOtherEvents()
        {
            var events = new List<PartEvent>
            {
                Evt(PartEventType.RoboticMotionStarted, 1.0, 0f, midx: 0),   // 0
                Evt(PartEventType.RoboticMotionStarted, 1.0, 0f, midx: 1),   // 1
                new PartEvent { ut = 1.1, partPersistentId = Pid, eventType = PartEventType.LightOn }, // 2
                Evt(PartEventType.RoboticPositionSample, 1.25, 1f, midx: 0), // 3
                Evt(PartEventType.RoboticPositionSample, 1.3, 1f, midx: 0, pid: 7), // 4: other part
                Evt(PartEventType.RoboticMotionStopped, 1.5, 2f, midx: 1),   // 5
                Evt(PartEventType.RoboticMotionStopped, 1.75, 2f, midx: 0),  // 6
            };
            int[] next = GhostPlaybackLogic.BuildRoboticNextEventIndex(events);
            Assert.Equal(new[] { 3, 5, -1, 6, -1, -1, -1 }, next);
            Assert.Null(GhostPlaybackLogic.BuildRoboticNextEventIndex(null));
        }

        // ----- arm / clear / pose over a headless state -----

        [Fact]
        public void Arm_OpensTheSegmentToTheModulesNextEvent()
        {
            RoboticGhostInfo hinge = Servo(RoboticVisualMode.Rotational);
            GhostPlaybackState state = StateWith(hinge);
            var events = new List<PartEvent>
            {
                Evt(PartEventType.RoboticMotionStarted, 1.0, 0.5f),
                Evt(PartEventType.RoboticPositionSample, 1.25, 6f),
                Evt(PartEventType.RoboticMotionStopped, 1.6, 7f),
            };

            Assert.True(GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 0));
            Assert.True(hinge.hasSegment);
            Assert.True(state.roboticSegmentsArmed);
            Assert.Equal(1.0, hinge.segStartUT);
            Assert.Equal(1.25, hinge.segEndUT);
            Assert.Equal(0.5f, hinge.segStartValue);
            Assert.Equal(6f, hinge.segEndValue);

            Assert.True(GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 1));
            Assert.Equal(1.6 - GhostPlaybackLogic.RoboticStopHoldSeconds, hinge.segEndUT, 9);
            Assert.False(GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 2)); // Stopped holds
        }

        [Fact]
        public void Arm_ListReorderedInPlace_RefusesAnotherServosEvent()
        {
            // Two servos on one part: module 0 at 1.0 / 1.25, module 1 at 1.1 / 1.3.
            var events = new List<PartEvent>
            {
                Evt(PartEventType.RoboticMotionStarted, 1.0, 10f, midx: 0),
                Evt(PartEventType.RoboticMotionStarted, 1.1, 500f, midx: 1),
                Evt(PartEventType.RoboticPositionSample, 1.25, 20f, midx: 0),
                Evt(PartEventType.RoboticPositionSample, 1.3, 600f, midx: 1),
            };
            RoboticGhostInfo a = Servo(RoboticVisualMode.Rotational, midx: 0);
            RoboticGhostInfo b = Servo(RoboticVisualMode.Rotational, midx: 1);
            GhostPlaybackState state = StateWith(a, b);
            Assert.True(GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 0));
            Assert.Equal(20f, a.segEndValue);

            // Same list, same count, reordered in place: the cached index for slot 0 still
            // points at slot 2, which now holds module 1's sample.
            PartEvent tmp = events[2]; events[2] = events[3]; events[3] = tmp;
            a.hasSegment = false;
            Assert.False(GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 0));
            Assert.False(a.hasSegment);
        }

        [Fact]
        public void Arm_SkipsRotorsWheelSuspensionAndUnknownModules()
        {
            var events = new List<PartEvent>
            {
                Evt(PartEventType.RoboticMotionStarted, 1.0, 100f),
                Evt(PartEventType.RoboticPositionSample, 1.25, 200f),
            };
            RoboticGhostInfo rotor = Servo(RoboticVisualMode.RotorRpm, module: "ModuleRoboticServoRotor");
            Assert.False(GhostPlaybackLogic.ArmRoboticInterpolation(StateWith(rotor), events, 0));
            Assert.False(rotor.hasSegment);

            RoboticGhostInfo suspension = Servo(RoboticVisualMode.Linear, module: "ModuleWheelSuspension");
            Assert.False(GhostPlaybackLogic.ArmRoboticInterpolation(StateWith(suspension), events, 0));

            RoboticGhostInfo otherModule = Servo(RoboticVisualMode.Rotational, midx: 3);
            Assert.False(GhostPlaybackLogic.ArmRoboticInterpolation(StateWith(otherModule), events, 0));
            Assert.False(GhostPlaybackLogic.ArmRoboticInterpolation(null, events, 0));
        }

        [Fact]
        public void ApplyRoboticEvent_ClearsTheSegmentSoAPoseFromOutsideTheWalkHolds()
        {
            RoboticGhostInfo piston = Servo(RoboticVisualMode.Linear, module: "ModuleRoboticServoPiston");
            GhostPlaybackState state = StateWith(piston);
            var events = new List<PartEvent>
            {
                Evt(PartEventType.RoboticMotionStarted, 1.0, 0f),
                Evt(PartEventType.RoboticPositionSample, 1.25, 0.5f),
            };
            Assert.True(GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 0));

            GhostPlaybackLogic.ApplyRoboticEvent(state, Evt(PartEventType.RoboticPositionSample, 0.0, 1.2f), 0.0);
            Assert.False(piston.hasSegment);
            Assert.Equal(1.2f, piston.currentValue);
        }

        [Fact]
        public void UpdateActiveRobotics_PosesTheBlendAtThePlaybackUtAndLogsOnce()
        {
            RoboticGhostInfo hinge = Servo(RoboticVisualMode.Rotational);
            GhostPlaybackState state = StateWith(hinge);
            var events = new List<PartEvent>
            {
                Evt(PartEventType.RoboticMotionStarted, 1.0, 0f),
                Evt(PartEventType.RoboticPositionSample, 1.25, 10f),
            };
            GhostPlaybackLogic.ApplyRoboticEvent(state, events[0], 1.0);
            GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 0);

            GhostPlaybackLogic.UpdateActiveRobotics(state, 1.1, null);
            Assert.Equal(4f, hinge.currentValue, 1e-3f);
            GhostPlaybackLogic.UpdateActiveRobotics(state, 1.2, null);
            Assert.Equal(8f, hinge.currentValue, 1e-3f);
            // A second call at the same UT (the flight engine drives robotics twice a frame).
            GhostPlaybackLogic.UpdateActiveRobotics(state, 1.2, null);
            Assert.Equal(8f, hinge.currentValue, 1e-3f);
            // A scrub back inside the segment poses too (pure function of UT).
            GhostPlaybackLogic.UpdateActiveRobotics(state, 1.05, null);
            Assert.Equal(2f, hinge.currentValue, 1e-3f);

            Assert.Single(logLines.FindAll(l => l.Contains("[GhostVisual]")
                && l.Contains("Servo pose interpolated in playback:") && l.Contains("pid=4242")));
        }

        [Fact]
        public void ClearRoboticSegments_DropsEverySegmentAndIsFreeWhenNoneArmed()
        {
            RoboticGhostInfo a = Servo(RoboticVisualMode.Rotational, midx: 0);
            RoboticGhostInfo b = Servo(RoboticVisualMode.Linear, midx: 1, module: "ModuleRoboticServoPiston");
            GhostPlaybackState state = StateWith(a, b);
            a.hasSegment = true;
            b.hasSegment = true;

            GhostPlaybackLogic.ClearRoboticSegments(state); // flag false: untouched by design
            Assert.True(a.hasSegment);

            state.roboticSegmentsArmed = true;
            GhostPlaybackLogic.ClearRoboticSegments(state);
            Assert.False(a.hasSegment);
            Assert.False(b.hasSegment);
            Assert.False(state.roboticSegmentsArmed);
        }

        [Fact]
        public void LoopCycleReset_DropsTheSegment()
        {
            RoboticGhostInfo hinge = Servo(RoboticVisualMode.Rotational);
            GhostPlaybackState state = StateWith(hinge);
            hinge.hasSegment = true;
            state.roboticSegmentsArmed = true;

            GhostPlaybackLogic.ResetForLoopCycle(state, 2);

            Assert.False(hinge.hasSegment);
            Assert.False(state.roboticSegmentsArmed);
        }

        // ----- end to end: the recorder's own events, replayed -----

        /// <summary>
        /// A hinge swinging at a constant 40 deg/s for 2 s, polled at 50 Hz through the recorder's
        /// transition machine, then replayed at 60 Hz the way the part-event walk does it (consume
        /// due events, arm, then the per-frame robotics update). The held pose trailed the true
        /// angle by up to one sample interval (10 deg); the blended pose is off only at the
        /// sharp stop, by a quarter of that.
        /// </summary>
        [Fact]
        public void Replay_OfRecordedHingeSwing_TracksTheTrueAngleNotSteps()
        {
            const double rate = 40.0, motionStart = 1.0, motionEnd = 3.0, poll = 0.02;
            Func<double, float> truth = t =>
                (float)(rate * Math.Min(Math.Max(t - motionStart, 0.0), motionEnd - motionStart));

            var moving = new HashSet<ulong>();
            var lastPos = new Dictionary<ulong, float>();
            var lastSample = new Dictionary<ulong, double>();
            var windows = new Dictionary<ulong, FlightRecorder.RoboticMotionWindow>();
            ulong key = FlightRecorder.EncodeEngineKey(Pid, 0);
            var events = new List<PartEvent>();
            for (double t = 0.0; t <= 5.0; t += poll)
                events.AddRange(FlightRecorder.CheckRoboticTransition(key, Pid, 0, "hinge.01", false,
                    truth(t), 0.5f, t, moving, lastPos, lastSample, 0.25, windows));
            Assert.Contains(events, e => e.eventType == PartEventType.RoboticMotionStopped);
            Assert.True(events.FindAll(e => e.eventType == PartEventType.RoboticPositionSample).Count >= 6);

            RoboticGhostInfo hinge = Servo(RoboticVisualMode.Rotational);
            GhostPlaybackState state = StateWith(hinge);
            int cursor = 0;
            float worstBlended = 0f, worstHeld = 0f, held = 0f; double worstAt = 0;
            for (double ut = 0.0; ut <= 5.0; ut += 1.0 / 60.0)
            {
                while (cursor < events.Count && events[cursor].ut <= ut)
                {
                    GhostPlaybackLogic.ApplyRoboticEvent(state, events[cursor], ut);
                    GhostPlaybackLogic.ArmRoboticInterpolation(state, events, cursor);
                    held = events[cursor].value;
                    cursor++;
                }
                GhostPlaybackLogic.UpdateActiveRobotics(state, ut, null);
                if (cursor == 0) continue; // before the first event the ghost sits at its baseline
                if (Math.Abs(hinge.currentValue - truth(ut)) > worstBlended) worstAt = ut;
                worstBlended = Math.Max(worstBlended, Math.Abs(hinge.currentValue - truth(ut)));
                worstHeld = Math.Max(worstHeld, Math.Abs(held - truth(ut)));
            }

            Assert.True(worstHeld > 5f, $"held pose should trail by about a sample, got {worstHeld}");
            // The one corner left is the sharp stop between two samples: at most a quarter of one
            // sample interval of travel (40 deg/s * 0.26 s / 4), where the held pose trailed a whole one.
            Assert.True(worstBlended <= 2.75f && worstBlended < worstHeld / 3f, $"blended pose off by {worstBlended} deg at {worstAt} events " + string.Join(";", events.ConvertAll(e => e.eventType.ToString().Substring(13) + "@" + e.ut.ToString("F2") + "=" + e.value.ToString("F1"))));
            Assert.Equal(80f, hinge.currentValue, 1e-3f);
        }

        /// <summary>A loop / scrub re-walks from the first event: the segments re-arm from the replay.</summary>
        [Fact]
        public void Rewalk_AfterClear_RearmsFromTheReplayedEvents()
        {
            RoboticGhostInfo piston = Servo(RoboticVisualMode.Linear, module: "ModuleRoboticServoPiston");
            GhostPlaybackState state = StateWith(piston);
            var events = new List<PartEvent>
            {
                Evt(PartEventType.RoboticMotionStarted, 1.0, 0f),
                Evt(PartEventType.RoboticPositionSample, 1.25, 0.25f),
                Evt(PartEventType.RoboticPositionSample, 1.5, 0.5f),
                Evt(PartEventType.RoboticMotionStopped, 1.8, 0.6f),
            };
            for (int i = 0; i < 3; i++)
            {
                GhostPlaybackLogic.ApplyRoboticEvent(state, events[i], 1.6);
                GhostPlaybackLogic.ArmRoboticInterpolation(state, events, i);
            }
            GhostPlaybackLogic.UpdateActiveRobotics(state, 1.525, null);
            Assert.Equal(0.55f, piston.currentValue, 1e-3f);

            // Re-walk to 1.1 (a scrub back): clear, replay event 0 only.
            GhostPlaybackLogic.ClearRoboticSegments(state);
            GhostPlaybackLogic.ApplyRoboticEvent(state, events[0], 1.1);
            GhostPlaybackLogic.ArmRoboticInterpolation(state, events, 0);
            GhostPlaybackLogic.UpdateActiveRobotics(state, 1.1, null);
            Assert.Equal(0.1f, piston.currentValue, 1e-3f);
        }

        // ----- telescoping piston sleeves -----

        [Fact]
        public void PistonSlaves_SpreadEvenlyBetweenMovingAndBase()
        {
            var moving = new Vector3(0f, 3f, 0f);
            var basePos = new Vector3(0f, 0f, 0f);
            Vector3 s0 = GhostPlaybackLogic.ComputePistonSlaveLocalPosition(moving, basePos, 0, 2);
            Vector3 s1 = GhostPlaybackLogic.ComputePistonSlaveLocalPosition(moving, basePos, 1, 2);
            Assert.Equal(2f, s0.y, 1e-3f);
            Assert.Equal(1f, s1.y, 1e-3f);
            Vector3 single = GhostPlaybackLogic.ComputePistonSlaveLocalPosition(
                new Vector3(1f, 2f, 4f), new Vector3(3f, 0f, 0f), 0, 1);
            Assert.Equal(2f, single.x, 1e-3f);
            Assert.Equal(1f, single.y, 1e-3f);
            Assert.Equal(2f, single.z, 1e-3f);
            Assert.Equal(moving, GhostPlaybackLogic.ComputePistonSlaveLocalPosition(moving, basePos, 0, 0));
        }

        [Theory]
        [InlineData("Sleave0, Sleave1", new[] { "Sleave0", "Sleave1" })]
        [InlineData("Sleave0,Sleave1,", new[] { "Sleave0", "Sleave1" })]
        [InlineData(" A ", new[] { "A" })]
        [InlineData("", new string[0])]
        [InlineData(null, new string[0])]
        public void PistonSlaveNames_ParseLikeStock(string raw, string[] expected)
        {
            Assert.Equal(expected, GhostVisualBuilder.ParsePistonSlaveNames(raw).ToArray());
        }
    }
}
