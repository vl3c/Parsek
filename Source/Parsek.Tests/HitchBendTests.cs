using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The trailer hitches of Feline Utility Rovers (<see cref="HitchBend"/>): the three recorded numbers
    /// give the bend back, a drive is recorded within its tolerance and a parked rover writes nothing,
    /// and the swing never counts as something the player did.
    /// </summary>
    public class HitchBendTests
    {
        private const uint Hitch = 777;

        private static Quaternion Turn(float degrees, Vector3 axis) => HitchBend.ToRotation(axis.normalized * degrees);

        private static float DegreesBetween(Quaternion a, Quaternion b)
        {
            Quaternion q = JointTurn.Conjugate(a) * b;
            return (float)(2.0 * Math.Atan2(Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z), Math.Abs(q.w)) * 180.0 / Math.PI);
        }

        [Theory]
        [InlineData(0f, 0f, 0f)]
        [InlineData(25f, -15f, 30f)]
        [InlineData(-20f, 10f, -30f)]
        [InlineData(0.01f, 0f, 0f)]
        [InlineData(0f, 100f, 60f)]
        public void TheThreeNumbersGiveTheBendBack(float x, float y, float z)
        {
            Quaternion q = HitchBend.ToRotation(new Vector3(x, y, z));
            Vector3 back = HitchBend.ToVector(q), other = HitchBend.ToVector(new Quaternion(-q.x, -q.y, -q.z, -q.w));
            foreach (Vector3 v in new[] { back, other })
            {
                Assert.Equal(x, v.x, 0.01f);
                Assert.Equal(y, v.y, 0.01f);
                Assert.Equal(z, v.z, 0.01f);
            }
        }

        [Fact]
        public void TheNumberIsTheTurnAboutItsAxisInDegrees()
        {
            float half = (float)Math.Sin(Math.PI / 12.0);
            Vector3 bend = HitchBend.ToVector(new Quaternion(0f, half, 0f, (float)Math.Cos(Math.PI / 12.0)));
            Assert.Equal(30f, bend.y, 0.01f);
            Assert.Equal(0f, bend.x, 0.001f);
        }

        // ------------------------------------------------------------------ the recorder

        private sealed class Recorded
        {
            internal readonly List<PartEvent> events = new List<PartEvent>();
            private readonly HashSet<ulong> active = new HashSet<ulong>();
            private readonly Dictionary<ulong, float> last = new Dictionary<ulong, float>();
            private readonly JointTurnTrack[] tracks =
                { new JointTurnTrack(true), new JointTurnTrack(true), new JointTurnTrack(true) };

            internal bool Swinging => active.Count > 0;
            internal void ForgetActive() => active.Clear();

            internal void Step(double ut, Vector3 bend, bool readable = true)
            {
                for (int c = 0; c < 3; c++)
                {
                    PartEvent? evt = tracks[c].Step(PartModuleKey.Encode(Hitch, HitchBend.FirstChannel + c),
                        "Lynx.Hitch.Active", false, readable, bend[c], ut, active, last);
                    if (evt.HasValue) events.Add(evt.Value);
                }
            }

            internal void Run(double from, double to, Func<double, Vector3> bend)
            {
                for (int i = 0; from + i * 0.02 < to; i++) Step(from + i * 0.02, bend(from + i * 0.02));
            }

            internal Quaternion Replayed(double ut, Vector3 snapshot)
            {
                Vector3 bend = snapshot;
                for (int c = 0; c < 3; c++)
                {
                    List<PartEvent> own = events.Where(e => e.moduleIndex == HitchBend.FirstChannel + c).ToList();
                    if (own.Count == 0) continue;
                    int i = own.FindLastIndex(e => e.ut <= ut);
                    bend[c] = i < 0 ? own[0].value : own[i].value;
                    if (i >= 0 && i + 1 < own.Count && GhostPlaybackLogic.TryPlanRoboticSegment(own[i].eventType, own[i].ut,
                            own[i].value, own[i + 1].eventType, own[i + 1].ut, own[i + 1].value, true,
                            out double end, out float endValue))
                        bend[c] = GhostPlaybackLogic.EvaluateRoboticSegment(own[i].ut, own[i].value, end, endValue, ut);
                }
                return HitchBend.ToRotation(bend);
            }
        }

        /// <summary>A drive over rough ground: a slow curve, hills, and bumps about once a second.</summary>
        private static Vector3 Drive(double t)
        {
            if (t < 5.0 || t > 65.0) t = t < 5.0 ? 5.0 : 65.0;
            double s = Math.Min(1.0, Math.Min(t - 5.0, 65.0 - t) / 2.0);
            return new Vector3((float)(s * (8.0 * Math.Sin(t * 0.5) + 2.0 * Math.Sin(t * 6.0))),
                (float)(s * 10.0 * Math.Sin(t * 0.3)), (float)(s * 4.0 * Math.Sin(t * 1.7)));
        }

        [Fact]
        public void ADriveIsRecordedWithinItsToleranceAndWithoutAFlood()
        {
            var r = new Recorded();
            r.Run(0.0, 75.0, Drive);
            for (double t = 0.0; t < 74.0; t += 0.07)
                Assert.InRange(DegreesBetween(HitchBend.ToRotation(Drive(t)), r.Replayed(t, Vector3.zero)), 0f, 3f);
            // Sixty seconds of driving: the bumps cost about four events a second, the rest under one.
            Assert.InRange(r.events.Count, 100, 420);
            Assert.False(r.Swinging);
            Assert.All(r.events.GroupBy(e => e.moduleIndex), g =>
                Assert.Equal(PartEventType.RoboticMotionStopped, g.Last().eventType));
        }

        [Fact]
        public void AParkedRoverWritesNothing()
        {
            var r = new Recorded();
            r.Run(0.0, 60.0, t => new Vector3(12f + (float)(0.2 * Math.Sin(t * 20.0)), 3f, -7f));
            Assert.Empty(r.events);
        }

        [Fact]
        public void ASlowCreepIsFollowed()
        {
            var r = new Recorded();
            Vector3 Creep(double t) => new Vector3((float)(t * 0.1), 0f, 0f);
            r.Run(0.0, 100.0, Creep);
            for (double t = 0.0; t < 100.0; t += 0.5)
                Assert.InRange(DegreesBetween(HitchBend.ToRotation(Creep(t)), r.Replayed(t, Vector3.zero)), 0f, 1.1f);
            Assert.InRange(r.events.Count, 5, 80);
        }

        [Fact]
        public void ANewRecordingMeasuresFromWhereTheHitchThenStands()
        {
            var r = new Recorded();
            r.Run(0.0, 3.0, t => new Vector3((float)(t * 5.0), 0f, 0f));
            Assert.True(r.Swinging);
            r.ForgetActive();
            r.events.Clear();
            r.Run(3.0, 10.0, t => new Vector3(15f, 0f, 0f));
            Assert.Empty(r.events);
        }

        [Fact]
        public void AnUncoupledTrailerEndsTheSwingWhereItWas()
        {
            var r = new Recorded();
            r.Run(0.0, 3.0, t => new Vector3((float)(t * 5.0), 0f, 0f));
            r.Step(3.0, Vector3.zero, readable: false);
            Assert.Equal(PartEventType.RoboticMotionStopped, r.events.Last().eventType);
            Assert.Equal(14.9f, r.events.Last().value, 0.2f);
            Assert.False(r.Swinging);
        }

        // ------------------------------------------------------------------ the snapshot

        private static ConfigNode PartNode(int parent, params string[] attached)
        {
            var node = new ConfigNode("PART");
            node.AddValue("parent", parent.ToString());
            foreach (string line in attached) node.AddValue("attN", line);
            return node;
        }

        [Theory]
        [InlineData("top, bottom", 0)]
        [InlineData("bottom,top", 1)]
        [InlineData("front, back", -1)]
        [InlineData("top", -1)]
        [InlineData(null, -1)]
        public void TheHitchBendsAtTheEndThatHangsOnTheParent(string nodes, int end)
        {
            Assert.Equal(end, JointTurn.HitchParentEnd(PartNode(2, "top, 2", "bottom, 5"), 4, nodes));
        }

        [Fact]
        public void AHitchThatIsTheRootHasNoSuchEnd()
        {
            Assert.Equal(-1, JointTurn.HitchParentEnd(PartNode(0, "top, 0", "bottom, 1"), 0, "top, bottom"));
        }

        [Fact]
        public void TheEndAtTheParentStaysWithTheParentAndTheRingsStandBetween()
        {
            Quaternion bend = Turn(24f, new Vector3(1f, 0f, 0.4f));
            Quaternion first = HitchBend.EndRotation(bend, Quaternion.identity, 0, 0),
                second = HitchBend.EndRotation(bend, Quaternion.identity, 1, 0);
            // The part is turned by the bend against the parent, so the mesh is turned back by as much.
            Assert.Equal(0f, DegreesBetween(bend * first, Quaternion.identity), 0.01f);
            Assert.Equal(0f, DegreesBetween(second, Quaternion.identity), 0.01f);
            Quaternion half = HitchBend.Between(first, second, 0.5f);
            Assert.Equal(12f, DegreesBetween(first, half), 0.05f);
            Assert.Equal(12f, DegreesBetween(half, second), 0.05f);
            Assert.InRange(DegreesBetween(first, HitchBend.Between(first, second, 0.143f)), 3f, 4f);
            Assert.Equal(0f, DegreesBetween(half, HitchBend.Between(first,
                new Quaternion(-second.x, -second.y, -second.z, -second.w), 0.5f)), 0.05f);
        }

        [Fact]
        public void ABendLeftAtTheOtherEndByADockStaysThere()
        {
            Quaternion left = Turn(9f, new Vector3(0f, 0f, 1f));
            Assert.Equal(0f, DegreesBetween(left * HitchBend.EndRotation(Turn(20f, Vector3.right), left, 0, 1),
                Quaternion.identity), 0.01f);
        }

        // ------------------------------------------------------------------ what the events mean

        private static PartEvent Event(PartEventType type, int channel, float value, uint pid = Hitch)
            => new PartEvent { ut = 5.0, eventType = type, moduleIndex = HitchBend.FirstChannel + channel, value = value,
                partPersistentId = pid, partName = "Lynx.Hitch.Active" };

        [Theory]
        [InlineData(PartEventType.RoboticMotionStarted)]
        [InlineData(PartEventType.RoboticPositionSample)]
        [InlineData(PartEventType.RoboticMotionStopped)]
        public void ASwingIsNothingThePlayerDid(PartEventType type)
        {
            for (int c = 0; c < 3; c++)
            {
                Assert.False(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Event(type, c, 10f)));
                Assert.True(RecordingOptimizer.IsInertPartEventForTailTrim(Event(type, c, 10f)));
            }
            var settled = new Recording { RecordingId = "hitch", PartEvents = new List<PartEvent> { Event(type, 0, 10f) } };
            Assert.False(GhostingTriggerClassifier.ChangesTheVessel(settled));
            PartEvent port = Event(type, 0, 10f);
            port.moduleIndex = JointTurn.PortJointBase;
            Assert.False(RecordingOptimizer.IsInertPartEventForTailTrim(port));
            settled.PartEvents.Add(port);
            Assert.True(GhostingTriggerClassifier.ChangesTheVessel(settled));
        }

        [Fact]
        public void AGhostWithTheHitchCanPlayItsOtherAxes()
        {
            var x = new List<PartEvent> { Event(PartEventType.RoboticMotionStarted, 0, 1f) };
            var y = new List<PartEvent> { Event(PartEventType.RoboticMotionStarted, 1, 1f) };
            var otherHitch = new List<PartEvent> { Event(PartEventType.RoboticMotionStarted, 1, 1f, pid: Hitch + 1) };
            Assert.True(JointTurn.CoveredBy(x, y));
            Assert.False(JointTurn.CoveredBy(null, y));
            Assert.False(JointTurn.CoveredBy(x, otherHitch));
        }

        [Fact]
        public void TheSecondHalfOfACutRecordingStartsBent()
        {
            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Event(PartEventType.RoboticMotionStarted, 0, 1f), Event(PartEventType.RoboticPositionSample, 0, 9f),
                Event(PartEventType.RoboticMotionStarted, 2, -4f),
            }, 20.0);
            Dictionary<ulong, float> first = JointTurn.FirstValues(seeds);
            Assert.Equal(9f, first[PartModuleKey.Encode(Hitch, HitchBend.FirstChannel)]);
            Assert.Equal(-4f, first[PartModuleKey.Encode(Hitch, HitchBend.FirstChannel + 2)]);
        }

        [Fact]
        public void TheChannelsAreFreeAndFitTheKey()
        {
            Assert.False(JointTurn.IsPortRing(HitchBend.FirstChannel));
            Assert.False(HitchBend.IsChannel(JointTurn.PortRingBase + JointTurn.ChannelsPerKind - 1));
            Assert.False(HitchBend.IsChannel(HitchBend.FirstChannel + 3));
            Assert.InRange(HitchBend.FirstChannel + HitchBend.Channels, 0, 256);
        }
    }
}
