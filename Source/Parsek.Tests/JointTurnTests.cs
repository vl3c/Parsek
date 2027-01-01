using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Docked parts that turn against each other (<see cref="JointTurn"/>): the angle is the same
    /// number live and in any snapshot, the turned side ends where the game put it whichever part
    /// has the node, only a real turn is recorded, and what is recorded plays back within the
    /// tolerance.
    /// </summary>
    public class JointTurnTests
    {
        private const float Close = 0.01f;
        private const uint Port = 4242;
        private static readonly ulong Key = FlightRecorder.EncodeEngineKey(Port, JointTurn.PortJointBase);

        private static Quaternion Turn(float degrees, Vector3 axis)
        {
            // Quaternion.AngleAxis is a Unity call the test host does not have.
            axis = axis.normalized;
            double half = degrees * Math.PI / 360.0;
            float s = (float)Math.Sin(half);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(half));
        }

        private static void SameRotation(Quaternion expected, Quaternion actual)
        {
            float dot = expected.x * actual.x + expected.y * actual.y + expected.z * actual.z + expected.w * actual.w;
            Assert.True(Math.Abs(dot) > 0.99999f, $"expected {expected.x},{expected.y},{expected.z},{expected.w} "
                + $"got {actual.x},{actual.y},{actual.z},{actual.w}");
        }

        // The other part's own turn, then how the node's part sits against it: in line, face to face
        // (two ports of one kind), at a right angle, and at the angles of a wedge.
        public static IEnumerable<object[]> Docked()
        {
            var axes = new[] { Vector3.up, Vector3.forward, new Vector3(1f, 0f, 0f), new Vector3(0.6f, 0.64f, 0.48f) };
            foreach (Vector3 axis in axes)
                foreach (float tilt in new[] { 0f, 45f, 90f, 135f, 180f })
                    yield return new object[] { axis, tilt };
        }

        private static void DockedPair(Vector3 axis, float tilt, out Quaternion other, out Quaternion owner)
        {
            Vector3 across = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            other = Turn(73f, new Vector3(0.2f, -0.5f, 0.7f));
            owner = other * Turn(tilt, across) * Turn(17f, axis);
        }

        [Theory]
        [MemberData(nameof(Docked))]
        public void TheAngleGrowsByWhatThePartWithTheNodeIsTurned(Vector3 axis, float tilt)
        {
            DockedPair(axis, tilt, out Quaternion other, out Quaternion owner);
            float start = JointTurn.JointAngleDegrees(owner, other, axis);
            foreach (float turned in new[] { -170f, -86f, -0.5f, 0.5f, 30f, 86f, 172f })
                Assert.Equal(turned, JointTurn.WrapDegrees(
                    JointTurn.JointAngleDegrees(owner * Turn(turned, axis), other, axis) - start), Close);
        }

        [Theory]
        [MemberData(nameof(Docked))]
        public void TheAngleDoesNotHangOnHowTheShipIsTurned(Vector3 axis, float tilt)
        {
            DockedPair(axis, tilt, out Quaternion other, out Quaternion owner);
            Quaternion ship = Turn(111f, new Vector3(-0.3f, 0.8f, 0.1f));
            Assert.Equal(0f, JointTurn.WrapDegrees(JointTurn.JointAngleDegrees(owner, other, axis)
                - JointTurn.JointAngleDegrees(ship * owner, ship * other, axis)), Close);
        }

        /// <summary>The root decides which side moves, and the node's part can be on either side. The
        /// ghost's pivot has the pose of the node's part, and turns by the change of the angle about
        /// the node's axis, or against it when the other part is the one that moves.</summary>
        [Theory]
        [MemberData(nameof(Docked))]
        public void TheMovingSideEndsWhereTheGamePutIt(Vector3 axis, float tilt)
        {
            DockedPair(axis, tilt, out Quaternion other, out Quaternion owner);
            const float turned = 40f;
            float before = JointTurn.JointAngleDegrees(owner, other, axis);

            // The node's part is the child: it moves.
            Quaternion ownerTurned = owner * Turn(turned, axis);
            float after = JointTurn.JointAngleDegrees(ownerTurned, other, axis);
            SameRotation(ownerTurned, owner * Turn(after - before, axis));

            // The node's part is the parent: the other part moves, about the same line in space.
            Quaternion otherTurned = owner * Turn(turned, axis) * JointTurn.Conjugate(owner) * other;
            after = JointTurn.JointAngleDegrees(owner, otherTurned, axis);
            SameRotation(otherTurned, owner * Turn(after - before, -axis) * JointTurn.Conjugate(owner) * other);
        }

        // ------------------------------------------------------------------ the recorder

        private sealed class Recorded
        {
            internal readonly List<PartEvent> events = new List<PartEvent>();
            internal readonly HashSet<ulong> active = new HashSet<ulong>();
            internal readonly Dictionary<ulong, float> last = new Dictionary<ulong, float>();
            internal readonly JointTurnTrack track = new JointTurnTrack();

            internal Recorded(JointTurnState state = null)
            {
                if (state != null) state.tracks[Key] = track;
            }

            internal void Step(double ut, bool signal, float degrees, bool readable = true)
            {
                PartEvent? evt = track.Step(Key, "dockingPort2", signal, readable,
                    JointTurn.WrapDegrees(degrees), ut, active, last);
                if (evt.HasValue) events.Add(evt.Value);
            }

            /// <summary>Physics frames from <paramref name="from"/> to <paramref name="to"/>.</summary>
            internal void Run(double from, double to, Func<double, bool> signal, Func<double, float> degrees)
            {
                for (int i = 0; from + i * 0.02 < to; i++)
                    Step(from + i * 0.02, signal(from + i * 0.02), degrees(from + i * 0.02));
            }
        }

        /// <summary>The angle the replay shows at a time, from the real segment rules of a servo.</summary>
        private static float Replayed(List<PartEvent> events, double ut)
        {
            int i = events.FindLastIndex(e => e.ut <= ut);
            if (i < 0) return events[0].value;
            if (i + 1 >= events.Count || !GhostPlaybackLogic.TryPlanRoboticSegment(events[i].eventType, events[i].ut,
                    events[i].value, events[i + 1].eventType, events[i + 1].ut, events[i + 1].value, true,
                    out double end, out float endValue))
                return events[i].value;
            return GhostPlaybackLogic.EvaluateRoboticSegment(events[i].ut, events[i].value, end, endValue, ut);
        }

        [Fact]
        public void AStockTurnIsRecordedWithFewEventsAndPlaysBackAsItWas()
        {
            // 86 degrees at the stock 2.5 degrees a second, across the wrap at 180.
            float Angle(double t) => 140f + (float)Math.Min(86.0, Math.Max(0.0, (t - 10.0) * 2.5));
            var r = new Recorded();
            r.Run(5.0, 60.0, t => t >= 10.0 && t < 44.4, Angle);

            Assert.Equal(PartEventType.RoboticMotionStarted, r.events[0].eventType);
            Assert.Equal(140f, r.events[0].value, 0.1f);
            Assert.Equal(PartEventType.RoboticMotionStopped, r.events.Last().eventType);
            Assert.Equal(226f, r.events.Last().value, 0.1f);
            Assert.InRange(r.events.Count, 15, 26);
            Assert.All(r.events, e => Assert.Equal(JointTurn.PortJointBase, e.moduleIndex));
            Assert.All(r.events, e => Assert.Equal(Port, e.partPersistentId));
            Assert.Empty(r.active);
            for (double t = 11.0; t < 59.0; t += 0.13)
                Assert.InRange(Replayed(r.events, t) - Angle(t), -0.8f, 0.8f);
        }

        [Fact]
        public void ASmoothTurnKeepsItsStartAndItsBrake()
        {
            // Dock Rotate: 5 seconds up to 30 degrees a second, 10 at that speed, 5 down.
            double Speed(double t) => t < 10 || t > 30 ? 0 : t < 15 ? (t - 10) * 6 : t < 25 ? 30 : (30 - t) * 6;
            var angle = new Dictionary<long, float>();
            double sum = 0;
            for (long i = 0; i <= 2000; i++) { angle[i] = (float)sum; sum += Speed(i * 0.02) * 0.02; }
            float At(double t) => angle[(long)Math.Round(t / 0.02)];
            var r = new Recorded();
            r.Run(0.0, 40.0, t => t >= 10.0 && t <= 30.0, At);

            Assert.Equal(450f, r.events.Last().value, 1f);
            for (double t = 11.0; t < 39.0; t += 0.12)
                Assert.InRange(Replayed(r.events, t) - At(t), -1.5f, 1.5f);
        }

        [Fact]
        public void AFastEndlessTurnStaysTheRightWayRound()
        {
            var r = new Recorded();
            r.Run(0.0, 20.0, t => true, t => (float)(t * 700.0));
            for (double t = 1.0; t < 19.0; t += 0.07)
                Assert.InRange(JointTurn.WrapDegrees(Replayed(r.events, t) - (float)(t * 700.0)), -15f, 15f);
        }

        [Fact]
        public void ALongSteadyTurnWritesAboutOneEventEveryTwoSeconds()
        {
            var r = new Recorded();
            r.Run(0.0, 200.0, t => true, t => (float)(t * 6.0));
            Assert.InRange(r.events.Count, 100, 125);
        }

        /// <summary>A visit must not count as an action for any of these.</summary>
        [Fact]
        public void NothingIsRecordedWithoutARealTurn()
        {
            // Settling after docking and a flexing station: the module never says that it turns.
            var settling = new Recorded();
            settling.Run(0.0, 30.0, t => false, t => (float)(4.0 * Math.Exp(-t) * Math.Cos(t * 9.0)));
            Assert.Empty(settling.events);

            // A turn of zero degrees, or one whose joint is held still.
            var held = new Recorded();
            held.Run(0.0, 30.0, t => t < 20.0, t => 30f + (float)(0.2 * Math.Sin(t * 9.0)));
            Assert.Empty(held.events);
            Assert.Empty(held.active);
        }

        [Fact]
        public void TwoShortSignalsDoNotAddUpToATurn()
        {
            var r = new Recorded();
            r.Run(0.0, 1.0, t => true, t => 0.4f);
            r.Run(1.0, 2.0, t => false, t => 0.4f);
            r.Run(2.0, 3.0, t => true, t => 0.8f);
            Assert.Empty(r.events);
        }

        [Fact]
        public void ASwingAfterTheTurnEndsTheTurnWithinItsLimit()
        {
            var r = new Recorded();
            r.Run(0.0, 30.0, t => t < 10.0, t => t < 10.0 ? (float)(t * 5.0) : 50f + (float)(3.0 * Math.Sin(t * 9.0)));
            Assert.Equal(PartEventType.RoboticMotionStopped, r.events.Last().eventType);
            Assert.InRange(r.events.Last().ut, 10.0, 10.0 + JointTurnTrack.MaxSettleSeconds + 0.05);
        }

        [Fact]
        public void AnUndockingInTheMiddleOfATurnEndsItWhereItWas()
        {
            var r = new Recorded();
            r.Run(0.0, 10.0, t => true, t => (float)(t * 2.5));
            r.Step(10.0, false, 0f, readable: false);

            Assert.Equal(PartEventType.RoboticMotionStopped, r.events.Last().eventType);
            Assert.Equal(25f, r.events.Last().value, 0.1f);
            Assert.Empty(r.active);

            int before = r.events.Count;
            r.Run(10.02, 15.0, t => false, t => 0f);
            Assert.Equal(before, r.events.Count);
        }

        [Fact]
        public void TheTurnIsWrittenBeforeTheRecorderForgetsAPartThatLeft()
        {
            // The order of FlightRecorder.OnVesselWasModified, which stock raises inside Part.Undock.
            var state = new JointTurnState();
            var r = new Recorded(state);
            r.Run(0.0, 11.0, t => true, t => (float)(t * 2.5));
            var stays = new HashSet<uint> { 5u };
            var sink = new TestCommands.PartParityPollSink();
            JointTurnPoll.EndTurnsOfPartsGone(state, stays, r.active, r.last, 11.0, sink);
            FlightRecorder.PruneDepartedTrackingKeys(stays, null, null, null, null, null, null,
                r.active, r.last, null, null, null);

            PartEvent end = Assert.Single(sink.Events);
            Assert.Equal(PartEventType.RoboticMotionStopped, end.eventType);
            Assert.Equal(27.5f, end.value, 0.1f);
            Assert.Equal("dockingPort2", end.partName);
            Assert.Empty(r.active);

            JointTurnPoll.EndTurnsOfPartsGone(state, stays, r.active, r.last, 12.0, sink);
            Assert.Single(sink.Events);

            string recorder = FarWatchSource.Strip(FarWatchSource.Read("Recording", "FlightRecorder.PartEvents.cs"));
            int ends = recorder.IndexOf("JointTurnPoll.EndTurnsOfPartsGone(", StringComparison.Ordinal);
            Assert.InRange(ends, 0, recorder.IndexOf("= PruneDepartedTrackingKeys(", StringComparison.Ordinal));
        }

        [Fact]
        public void ATurnOfAPartThatStaysGoesOn()
        {
            var state = new JointTurnState();
            var r = new Recorded(state);
            r.Run(0.0, 5.0, t => true, t => (float)(t * 2.5));
            var sink = new TestCommands.PartParityPollSink();
            JointTurnPoll.EndTurnsOfPartsGone(state, new HashSet<uint> { Port }, r.active, r.last, 5.0, sink);
            Assert.Empty(sink.Events);
            Assert.Contains(Key, r.active);
        }

        [Fact]
        public void ARecorderThatClosedItsServosStartsTheRestOfATurnAnew()
        {
            var r = new Recorded();
            r.Run(0.0, 10.0, t => true, t => (float)(t * 2.5));
            // Rails: both recorders write the Stopped themselves, from the last value, and clear their sets.
            Assert.Equal(25f, r.last[Key], 0.1f);
            r.active.Clear();
            r.last.Clear();
            int before = r.events.Count;
            r.Run(100.0, 110.0, t => true, t => 25f + (float)((t - 100.0) * 2.5));

            Assert.Equal(PartEventType.RoboticMotionStarted, r.events[before].eventType);
            Assert.Equal(25f, r.events[before].value, 0.1f);
        }

        // ------------------------------------------------------------------ the numbers

        [Fact]
        public void APortThatReachedItsAngleNoLongerTurnsWhateverItSays()
        {
            Assert.True(JointTurnPoll.TurnsItsJoint(true, 14.95f, 15f));
            Assert.False(JointTurnPoll.TurnsItsJoint(true, 15f, 15f));
            Assert.False(JointTurnPoll.TurnsItsJoint(false, 14.95f, 15f));
        }

        [Fact]
        public void ATurnEndsAtThePortThatGoesOnSayingItTurns()
        {
            // KSPCommunityFixes: the parent's port keeps IsRotating on after its last step.
            const double begin = 10.0, end = 16.0;
            float Driven(double ut) => (float)Math.Min(15.0, Math.Max(0.0, (ut - begin) * 2.5));
            var joint = new Recorded();
            joint.Run(9.0, 40.0, ut => JointTurnPoll.TurnsItsJoint(ut >= begin, Driven(ut), 15f), Driven);
            var source = new JointTurnSource();
            var ring = new Recorded();
            ring.Run(9.0, 40.0, ut => source.RingTurns(ut >= begin, Turn(Driven(ut), Vector3.forward), ut), Driven);
            foreach (Recorded turn in new[] { joint, ring })
            {
                PartEvent last = turn.events[turn.events.Count - 1];
                Assert.Equal(PartEventType.RoboticMotionStopped, last.eventType);
                Assert.Equal(15f, last.value, 0.01f);
                Assert.InRange(last.ut, end, end + 1.0);
                Assert.Single(turn.events, e => e.eventType == PartEventType.RoboticMotionStarted);
            }
        }

        [Fact]
        public void ARingPolledBetweenTwoPhysicsStepsStillTurns()
        {
            var source = new JointTurnSource();
            for (int poll = 0; poll < 60; poll++)
            {
                float degrees = poll / 3 * 0.05f;
                Assert.True(source.RingTurns(true, Turn(degrees, Vector3.forward), poll * 0.0067));
            }
            Assert.False(source.RingTurns(true, Turn(0.95f, Vector3.forward), 2.0));
            Assert.True(source.RingTurns(true, Turn(1f, Vector3.forward), 2.02));
            Assert.False(source.RingTurns(false, Turn(1.05f, Vector3.forward), 2.04));
        }

        [Fact]
        public void TheReservedNumbersFitTheKeyAndNeverMeet()
        {
            var seen = new HashSet<int>();
            foreach (int kind in new[] { JointTurn.PortJointBase, JointTurn.NodeJointBase, JointTurn.PortRingBase })
                for (int i = 0; i < JointTurn.ChannelsPerKind; i++)
                {
                    int index = kind + i;
                    Assert.True(seen.Add(index));
                    Assert.True(JointTurn.IsTurnChannel(index));
                    Assert.Equal(kind == JointTurn.PortJointBase, JointTurn.IsPortJoint(index));
                    Assert.Equal(kind == JointTurn.PortRingBase, JointTurn.IsPortRing(index));
                    FlightRecorder.DecodeEngineKey(FlightRecorder.EncodeEngineKey(uint.MaxValue, index),
                        out uint pid, out int decoded);
                    Assert.Equal(uint.MaxValue, pid);
                    Assert.Equal(index, decoded);
                }
            Assert.False(JointTurn.IsTurnChannel(JointTurn.PortJointBase - 1));
            Assert.Equal(JointTurn.PortRingBase + JointTurn.ChannelsPerKind, HitchBend.FirstChannel);
            Assert.Equal(HitchBend.FirstChannel + HitchBend.Channels, JointTurn.WeldSlideIndex);
            Assert.True(seen.Add(JointTurn.WeldSlideIndex) && JointTurn.IsTurnChannel(JointTurn.WeldSlideIndex));
            Assert.False(JointTurn.IsPortJoint(JointTurn.WeldSlideIndex) || JointTurn.IsPortRing(JointTurn.WeldSlideIndex)
                || HitchBend.IsChannel(JointTurn.WeldSlideIndex));
            Assert.False(JointTurn.IsTurnChannel(JointTurn.WeldSlideIndex + 1));
            FlightRecorder.DecodeEngineKey(FlightRecorder.EncodeEngineKey(uint.MaxValue, JointTurn.WeldSlideIndex),
                out _, out int slide);
            Assert.Equal(JointTurn.WeldSlideIndex, slide);
            // A servo has its number among the servo modules of ONE part, counted from 0.
            Assert.True(JointTurn.PortJointBase >= 100);
        }

        /// <summary>What every build before this one does with the events: it has servos of the part
        /// under small numbers only, finds none, and leaves the servo it has alone.</summary>
        [Fact]
        public void AGhostWithoutTheJointSkipsTheEvents()
        {
            var servo = new RoboticGhostInfo { partPersistentId = Port, moduleIndex = 0, currentValue = 7f,
                visualMode = RoboticVisualMode.Rotational };
            var state = new GhostPlaybackState
            {
                roboticInfos = new Dictionary<ulong, RoboticGhostInfo>
                    { { FlightRecorder.EncodeEngineKey(Port, 0), servo } },
            };
            var events = new List<PartEvent>
            {
                Event(1.0, PartEventType.RoboticMotionStarted, JointTurn.PortJointBase, 10f),
                Event(2.0, PartEventType.RoboticPositionSample, JointTurn.NodeJointBase, 20f),
                Event(3.0, PartEventType.RoboticMotionStopped, JointTurn.PortRingBase, 30f),
            };
            for (int i = 0; i < events.Count; i++)
            {
                Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                    GhostPlaybackLogic.ApplyRoboticEvent(state, events[i], events[i].ut));
                Assert.False(GhostPlaybackLogic.ArmRoboticInterpolation(state, events, i));
            }
            Assert.Equal(7f, servo.currentValue);
        }

        private static PartEvent Event(double ut, PartEventType type, int moduleIndex, float value, uint pid = Port)
            => new PartEvent { ut = ut, eventType = type, moduleIndex = moduleIndex, value = value,
                partPersistentId = pid, partName = "dockingPort2" };

        [Fact]
        public void AVisitThatTurnsAPortIsAnAction()
        {
            Assert.True(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(
                Event(1.0, PartEventType.RoboticMotionStarted, JointTurn.PortJointBase, 10f)));
        }

        [Fact]
        public void TheSecondHalfOfACutRecordingStartsAtTheTurnedAngle()
        {
            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Event(1.0, PartEventType.RoboticMotionStarted, JointTurn.PortJointBase, 10f),
                Event(9.0, PartEventType.RoboticMotionStopped, JointTurn.PortJointBase, 40f),
            }, 20.0);
            PartEvent seed = Assert.Single(seeds);
            Assert.Equal(JointTurn.PortJointBase, seed.moduleIndex);
            Assert.Equal(40f, seed.value);
            Assert.Equal(40f, JointTurn.FirstValues(seeds)[Key]);
        }

        [Fact]
        public void AGhostGoesOnAsTheNextPieceOnlyWithEveryJointItNeeds()
        {
            var turn = new List<PartEvent> { Event(1.0, PartEventType.RoboticMotionStarted, JointTurn.PortJointBase, 10f) };
            var servo = new List<PartEvent> { Event(1.0, PartEventType.RoboticMotionStarted, 0, 10f) };
            Assert.Null(JointTurn.FirstValues(servo));
            Assert.True(JointTurn.CoveredBy(servo, servo));
            Assert.True(JointTurn.CoveredBy(turn, servo));
            Assert.True(JointTurn.CoveredBy(turn, turn));
            Assert.False(JointTurn.CoveredBy(servo, turn));
            Assert.False(JointTurn.CoveredBy(null, turn));
        }

        // ------------------------------------------------------------------ the snapshot

        private static ConfigNode Part(uint flightId, int parent, params string[] attached)
        {
            var part = new ConfigNode("PART");
            part.AddValue("uid", flightId.ToString());
            part.AddValue("parent", parent.ToString());
            foreach (string line in attached)
                part.AddValue(line.StartsWith("srf") ? "srfN" : "attN", line);
            return part;
        }

        [Fact]
        public void TheWeldedPartIsFoundOnlyBehindTwoDockedPorts()
        {
            // 0 root - 1 port A = 2 port B - 3 tank - 4 engine; 5 a tank behind port B's back.
            var parts = new[]
            {
                Part(100, 0), Part(101, 0), Part(102, 1), Part(103, 2), Part(104, 3), Part(105, 1),
            };
            bool Find(int moved, out int port, out int far)
                => JointTurn.TryFindWeldPorts(parts, moved, i => i == 1 || i == 2, out port, out far);
            Assert.True(Find(3, out int behind, out int front));
            Assert.Equal((2, 1), (behind, front));
            // Behind one port only, not on a port, on no part, and a snapshot from after the weld.
            foreach (int other in new[] { 4, 5, 0, -1, 9 }) Assert.False(Find(other, out _, out _));
            parts[1] = parts[2] = null;
            Assert.False(Find(3, out _, out _));
        }

        [Theory]
        [InlineData(2, 20.0, PartEventType.Destroyed, true)]
        [InlineData(2, 20.0, PartEventType.ParachuteDestroyed, true)]
        // A snapshot from after the weld has the part on one that is still there, or that went later.
        [InlineData(9, 20.0, PartEventType.Destroyed, false)]
        [InlineData(2, 25.0, PartEventType.Destroyed, false)]
        [InlineData(2, 20.0, PartEventType.Decoupled, false)]
        public void ThePartTheGlueTookOutIsFoundWithItsTwoNodes(int goes, double at, PartEventType how, bool found)
        {
            // 0 root - 1 tank - 2 battery - 3 tank; the battery also has a part on its side.
            var parts = new[]
            {
                Part(100, 0), Part(101, 0, "bottom, 0", "top, 2"),
                Part(102, 1, "side, 4", "bottom, 1", "top, 3"), Part(103, 2, "bottom, 2"), Part(104, 2),
            };
            for (int i = 0; i < parts.Length; i++) parts[i].AddValue("persistentId", (i + 10).ToString());
            var events = new List<PartEvent>();
            JointWeld.AddSlide(events, 13, "fuelTank", 0f, 0.2f, 20.0);
            JointWeld.AddSlide(events, 13, "fuelTank", 0.2f, 0.2f, 25.5);
            events.Add(new PartEvent { ut = at, partPersistentId = (uint)goes + 10, eventType = how });

            Assert.Equal(found, JointTurn.TryFindGluedPart(parts, 3, events, out int gone, out string moved, out string staying));
            if (found) Assert.Equal((2, "top", "bottom"), (gone, moved, staying));
            // The root, a part with nothing before its own, no part, and no events.
            foreach (int other in new[] { 0, 1, 4, 9, -1 })
                Assert.False(JointTurn.TryFindGluedPart(parts, other, events, out _, out _, out _));
            Assert.False(JointTurn.TryFindGluedPart(parts, 3, null, out _, out _, out _));
        }

        [Fact]
        public void TheChildOfTheDockedPairMovesWhicheverPartHasTheNode()
        {
            // 0 root - 1 port A = 2 port B - 3 tank with a motor that turns its top node, holding 4.
            var parts = new[]
            {
                Part(100, 0), Part(101, 0, "top, 0", "bottom, 2"), Part(102, 1, "bottom, 1"),
                Part(103, 2, "top, 4", "srfAttach, 2"), Part(104, 3, "bottom, 3"),
            };
            void Joint(int owner, string node, uint partnerFlightId, int child, int partner)
            {
                Assert.True(JointTurn.TryFindJointParts(parts, owner, node, partnerFlightId, out int c, out int p));
                Assert.Equal((child, partner), (c, p));
            }
            Joint(2, null, 101, 2, 1);
            Joint(2, null, 0, 2, 1);
            // The station was put together again from the other side since.
            Joint(1, null, 102, 2, 2);
            Joint(3, "top", 0, 4, 4);
            Joint(4, "bottom", 0, 4, 3);
            Joint(3, JointTurn.SurfaceNodeName, 0, 3, 2);
            // Stock lost the node's link, the mod kept the flight id.
            Joint(3, "gone", 104, 4, 4);

            Assert.False(JointTurn.TryFindJointParts(parts, 3, "gone", 0, out _, out _));
            Assert.False(JointTurn.TryFindJointParts(parts, 2, null, 104, out _, out _));
            Assert.False(JointTurn.TryFindJointParts(parts, 0, null, 0, out _, out _));
            Assert.False(JointTurn.TryFindJointParts(parts, 9, null, 0, out _, out _));
        }

        [Theory]
        [InlineData("Docked (docker)", "30", "False", -30f)]
        [InlineData("Docked (dockee)", "30", "True", 30f)]
        [InlineData("PreAttached", "-12.5", "False", 12.5f)]
        [InlineData("Docked (same vessel)", "30", "False", 0f)]
        [InlineData("Ready", "30", "False", 0f)]
        [InlineData("Docked (docker)", null, "False", 0f)]
        [InlineData("Docked (docker)", "NaN", "False", 0f)]
        public void ASavedPortShowsItsRingTurnedBackByItsOwnAngle(string state, string angle, string inverted, float ring)
        {
            var module = new ConfigNode("MODULE");
            module.AddValue("state", state);
            if (angle != null) module.AddValue("targetAngle", angle);
            module.AddValue("inverted", inverted);
            Assert.Equal(ring, JointTurn.SavedRingDegrees(module));
        }

        [Fact]
        public void TheMovingPartOfAJointIsNotAlwaysTheOneTheEventsName()
        {
            Assert.Equal(5u, new RoboticGhostInfo { partPersistentId = 5 }.MovingPartPid);
            Assert.Equal(6u, new RoboticGhostInfo { partPersistentId = 5, movingPartPid = 6 }.MovingPartPid);
        }

        [Theory]
        [InlineData("X", 1f, 0f, 0f)]
        [InlineData("Y-", 0f, -1f, 0f)]
        [InlineData("Z", 0f, 0f, 1f)]
        [InlineData("", 0f, 0f, 1f)]
        public void TheRingTurnsAboutTheAxisTheConfigNames(string name, float x, float y, float z)
            => Assert.Equal(new Vector3(x, y, z), JointTurnPoll.RingAxis(name));
    }
}
