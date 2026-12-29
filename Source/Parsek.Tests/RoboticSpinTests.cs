using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A servo in rotor mode (<see cref="RoboticSpin"/>): recorded as a speed, so a rotor turning
    /// several times between two angle samples is replayed at its own speed and in its own direction.
    /// </summary>
    [Collection("Sequential")]
    public class RoboticSpinTests : IDisposable
    {
        private readonly HashSet<ulong> moving = new HashSet<ulong>();
        private readonly Dictionary<ulong, float> lastPosition = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, double> lastSample = new Dictionary<ulong, double>();
        private readonly Dictionary<ulong, FlightRecorder.RoboticMotionWindow> windows =
            new Dictionary<ulong, FlightRecorder.RoboticMotionWindow>();
        private readonly List<PartEvent> events = new List<PartEvent>();
        private const ulong Key = 500UL << 8;
        private double ut = 100.0;
        private double angle;

        public RoboticSpinTests()
        {
            ParsekLog.TestSinkForTesting = _ => { };
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private void Poll(bool spins = true)
        {
            // The mod keeps a rotor's position within one turn.
            events.AddRange(FlightRecorder.EvaluateRoboticPoll(
                Key, 500u, 0, "rotor", InfernalRoboticsServo.ServoModuleName, InfernalRoboticsServo.JointValueSource,
                false, false, (float)(angle % 360.0), 0.5f, ut, moving, lastPosition, lastSample, windows, 0.25,
                out _, out _, spins));
        }

        private void Turn(double rpm, double seconds, double frame = 0.02, bool spins = true)
        {
            int frames = (int)Math.Round(seconds / frame);
            for (int i = 0; i < frames; i++)
            {
                ut += frame;
                angle += rpm * 6.0 * frame;
                Poll(spins);
            }
        }

        private int Count(PartEventType type) => events.Count(e => e.eventType == type);

        [Theory]
        [InlineData(400.0)]
        [InlineData(-400.0)]
        [InlineData(12.0)]
        public void ASteadySpinIsOneStartOneRateOneStop(double rpm)
        {
            Poll();
            Turn(rpm, 20.0);
            Turn(0.0, 1.0);

            Assert.Equal(1, Count(PartEventType.RoboticMotionStarted));
            Assert.Equal(1, Count(PartEventType.RoboticMotionStopped));
            Assert.Equal(rpm, events.First(e => e.eventType == PartEventType.RoboticSpinRate).value, 0.1);
            Assert.InRange(events.Count, 3, 6);
            Assert.Equal((float)(angle % 360.0), events.Last().value, 0.01f);
            Assert.DoesNotContain(Key, moving);
        }

        [Fact]
        public void ASpinUpAndDownFollowsTheSpeed()
        {
            Poll();
            for (int rpm = 0; rpm <= 480; rpm += 8) Turn(rpm, 0.1);
            Turn(480, 5.0);
            Assert.Equal(480f, events.Last().value, 1f);
            int spinUp = events.Count;
            Assert.InRange(spinUp, 5, 32);
            for (int rpm = 480; rpm >= 0; rpm -= 8) Turn(rpm, 0.1);
            Turn(0, 1.0);
            Assert.Equal(PartEventType.RoboticMotionStopped, events.Last().eventType);
        }

        [Fact]
        public void PhysicsWarpTurnsMoreThanHalfARoundInOneStep()
        {
            // 480 RPM is 230 degrees in a 0.08 s step: read as it stands it would turn backwards.
            Poll();
            for (int rpm = 0; rpm <= 480; rpm += 8) Turn(rpm, 0.1);
            Turn(480, 1.0);
            events.Clear();
            Turn(480, 4.0, frame: 0.08);
            Assert.All(events, e => Assert.InRange(e.value, 470f, 490f));
        }

        [Fact]
        public void ASlowSpinKeepsTheReplayWithinTheDrift()
        {
            // The replay holds the last recorded rate; the angle a player can follow must not run off.
            Poll();
            double replayed = 0.0, worst = 0.0, rate = 0.0;
            int seen = 0;
            for (int i = 0; i < 3000; i++)
            {
                // Two degrees a second more than recorded, and less than a new rate takes.
                Turn(i < 50 ? 20.0 : 20.35, 0.02);
                replayed += rate * 6.0 * 0.02;
                for (; seen < events.Count; seen++)
                {
                    if (events[seen].eventType == PartEventType.RoboticSpinRate) rate = events[seen].value;
                    else replayed = angle;
                }
                if (seen > 0) worst = Math.Max(worst, Math.Abs(replayed - angle));
            }
            Assert.InRange(worst, 0.0, RoboticSpin.MaxDriftDegrees + 2.0);
            Assert.InRange(events.Count, 4, 8);
        }

        [Fact]
        public void ARestingRotorThatTremblesRecordsNothing()
        {
            Poll();
            for (int i = 0; i < 500; i++)
            {
                ut += 0.02;
                angle = 0.4 * Math.Sin(i * 0.7);
                Poll();
            }
            Assert.Empty(events);
        }

        [Fact]
        public void ALongGapSaysNothingAboutTheTurnsInIt()
        {
            Poll();
            Turn(0, 0.5);
            ut += 30.0;
            angle += 170.0;
            Poll();
            Turn(0, 1.0);
            Assert.Empty(events);
        }

        [Fact]
        public void AServoSwitchedOutOfRotorModeEndsItsSpin()
        {
            Poll();
            Turn(100, 2.0);
            Assert.Contains(Key, moving);
            Turn(0, 2.0, spins: false);
            Assert.Equal(PartEventType.RoboticMotionStopped, events.Last().eventType);
            Assert.DoesNotContain(Key, moving);
        }

        [Theory]
        [InlineData(InfernalRoboticsServo.ServoModuleName, "rotor", true, true)]
        [InlineData(InfernalRoboticsServo.ServoModuleName, "servo", true, false)]
        [InlineData(InfernalRoboticsServo.ServoModuleName, "rotor", false, false)]
        [InlineData("ModuleRoboticServoRotor", "rotor", true, false)]
        public void OnlyAnInfernalServoInRotorModeSpins(string module, string mode, bool rotational, bool expected)
        {
            var fields = new FakeModuleFieldValues().WithString("mode", mode).WithBool("isRotational", rotational);
            Assert.Equal(expected, InfernalRoboticsServo.IsRotor(fields, module));
        }

        [Theory]
        [InlineData(350.0, 10f, 1.0, 50f)]
        [InlineData(-350.0, -10f, 1.0, -50f)]
        [InlineData(0.0, 480f, 0.02, 57.6f)]
        [InlineData(30.0, 10f, -5.0, 30f)]
        public void AGhostRotorTurnsAtTheRecordedRate(double from, float rpm, double seconds, float expected)
        {
            Assert.Equal(expected, GhostPlaybackLogic.SpinAngleAt(from, rpm, 1000.0, 1000.0 + seconds), 0.01f);
        }

        private static RoboticGhostInfo Ghost(IEnumerable<PartEvent> recorded, double at)
        {
            var info = new RoboticGhostInfo
            { partPersistentId = 500u, visualMode = RoboticVisualMode.Rotational, moduleName = InfernalRoboticsServo.ServoModuleName };
            var state = new GhostPlaybackState { roboticInfos = new Dictionary<ulong, RoboticGhostInfo> { { Key, info } } };
            foreach (PartEvent e in recorded.Where(e => e.ut <= at))
                Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyRoboticEvent(state, e, at));
            return info;
        }

        private static double Apart(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360.0));

        [Fact]
        public void AGhostBuiltInTheMiddleOfASlowSpinStandsAsTheRotorDid()
        {
            // One turn a minute: the recorder writes a start and one rate, and nothing more for minutes.
            Poll();
            Turn(1.0, 90.0);
            Assert.InRange(events.Count, 2, 4);
            Assert.InRange(Apart(Ghost(events, ut).currentValue, angle), 0.0, RoboticSpin.MaxDriftDegrees + 1.0);
        }

        [Fact]
        public void AChangeOfSpeedCarriesTheAngleOn()
        {
            PartEvent Ev(double at, PartEventType type, float value) => new PartEvent
            { ut = at, partPersistentId = 500, eventType = type, partName = "rotor", value = value };
            var recorded = new List<PartEvent>
            {
                Ev(100, PartEventType.RoboticMotionStarted, 10f),
                Ev(100, PartEventType.RoboticSpinRate, 5f),
                Ev(102, PartEventType.RoboticSpinRate, 10f),
            };
            // 10 + 2 s at 30 deg/s + 1 s at 60 deg/s, whether the walk stopped in between or not.
            Assert.Equal(130f, Ghost(recorded, 103).currentValue, 0.01f);
            Assert.Equal(70f, Ghost(recorded, 102).currentValue, 0.01f);
        }

        [Fact]
        public void ASlowSpinSaysItsAngleAgainAfterAGap()
        {
            Poll();
            Turn(5.0, 3.0);
            events.Clear();
            ut += 30.0;
            angle += 77.0;
            Poll();
            Turn(5.0, 1.0);
            PartEvent said = events.First(e => e.eventType == PartEventType.RoboticPositionSample);
            Assert.InRange(ut - said.ut, 0.0, 1.0);
            Assert.InRange(Apart(Ghost(events, ut).currentValue, angle), 0.0, 1.0);
        }

        [Fact]
        public void ASplitSeedsTheRunningSpin()
        {
            var rec = new Recording { RecordingId = "spin" };
            for (int i = 0; i <= 4; i++) rec.Points.Add(new TrajectoryPoint { ut = 10 + i * 10, bodyName = "Kerbin" });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 10,
                endUT = 50,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint>(rec.Points),
            });
            PartEvent Ev(double at, PartEventType type, float value) => new PartEvent
            { ut = at, partPersistentId = 500, eventType = type, partName = "rotor", value = value };
            rec.PartEvents.Add(Ev(12, PartEventType.RoboticMotionStarted, 30f));
            rec.PartEvents.Add(Ev(12, PartEventType.RoboticSpinRate, 240.25f));
            rec.PartEvents.Add(Ev(45, PartEventType.RoboticMotionStopped, 90f));

            Recording tail = RecordingOptimizer.SplitAtUT(rec, 30.0);

            // 18 s at 240.25 RPM are 72 whole turns and 27 degrees, 10 s more 40 and 15.
            Assert.Equal(new[] { PartEventType.RoboticPositionSample, PartEventType.RoboticSpinRate, PartEventType.RoboticMotionStopped },
                tail.PartEvents.Select(e => e.eventType).ToArray());
            Assert.Equal(57f, tail.PartEvents[0].value, 0.01f);
            Assert.Equal(240.25f, tail.PartEvents[1].value);
            Assert.All(tail.PartEvents.Take(2), e => Assert.Equal(30.0, e.ut));

            // Cut again further on: the angle runs on from the seed.
            Recording later = RecordingOptimizer.SplitAtUT(tail, 40.0);
            Assert.Equal(72f, later.PartEvents[0].value, 0.01f);
        }
    }
}
