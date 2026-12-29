using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    public class CableTrackTests
    {
        private const string Guid1 = "0123456789abcdef0123456789abcdef";
        private const string Guid2 = "fedcba9876543210fedcba9876543210";

        private static CableState Line(float length, bool hangs = false, uint part = 200u, string guid = Guid1)
        {
            return new CableState
            {
                mod = CableTrack.KspTethers,
                line = true,
                length = length,
                hangs = hangs,
                near = new CableEnd { partPid = 100u, backpack = true },
                far = new CableEnd { partPid = part, pos = new Vector3(0.5f, -1.25f, 0f), normal = new Vector3(1f, 0f, 0f) },
                farShipPid = 7u,
                farShipGuid = guid,
            };
        }

        private static SegmentEvent Held(double ut, CableState s)
            => new SegmentEvent { ut = ut, type = SegmentEventType.CableHeld, details = CableTrack.Format(s) };

        private static SegmentEvent Released(double ut, CableState s)
            => new SegmentEvent { ut = ut, type = SegmentEventType.CableReleased, details = CableTrack.FormatRelease(CableTrack.KeyOf(s)) };

        private sealed class Recorder
        {
            internal readonly Dictionary<string, OpenCable> open = new Dictionary<string, OpenCable>();
            internal readonly List<SegmentEvent> events = new List<SegmentEvent>();
            private bool looked;

            internal int See(double ut, params CableState[] now)
            {
                int added = CableTrack.Update(open, now.ToList(), ut, !looked, events);
                looked = true;
                return added;
            }
        }

        [Fact]
        public void Details_RoundTrip()
        {
            CableState s = Line(12.34f, hangs: true);
            s.isNew = true;

            Assert.True(CableTrack.TryParse(CableTrack.Format(s), out CableState back));
            Assert.Equal(CableTrack.Format(s), CableTrack.Format(back));
            Assert.True(back.line);
            Assert.True(back.hangs);
            Assert.True(back.near.backpack);
            Assert.Equal(12.34f, back.length, 0.001f);
            Assert.Equal(-1.25f, back.far.pos.y, 0.001f);
            Assert.Equal(7u, back.farShipPid);
            Assert.Equal(Guid1, back.farShipGuid);
        }

        [Fact]
        public void Details_OfAKasLink_NameWhatDrawsIt()
        {
            CableState s = Line(2.16f);
            s.mod = CableTrack.Kas;
            s.line = false;
            s.look = "KAS.TJ1/telescopicPipe";
            string near = CableTrack.Format(s);
            Assert.EndsWith(";look=KAS.TJ1/telescopicPipe", near);
            s.lookIsFar = true;
            Assert.EndsWith(";look=KAS.TJ1/telescopicPipe;from=far", CableTrack.Format(s));

            Assert.True(CableTrack.TryParse(near, out CableState back));
            Assert.Equal("KAS.TJ1/telescopicPipe", back.look);
            Assert.False(back.lookIsFar);
            Assert.True(CableTrack.TryParse(CableTrack.Format(s), out back));
            Assert.True(back.lookIsFar);
            // A line of KSP Tethers reads as before.
            Assert.DoesNotContain("look=", CableTrack.Format(Line(5f)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("mod=tethers;kind=line;len=5;hangs=0;near=1:backpack")]
        [InlineData("mod=tethers;kind=line;len=NaN;hangs=0;near=1:backpack;far=2:0,0,0:0,1,0")]
        [InlineData("mod=tethers;kind=line;len=5;hangs=0;near=0:backpack;far=2:0,0,0:0,1,0")]
        [InlineData("mod=tethers;kind=line;len=5;hangs=0;near=1:backpack;far=2:0,0:0,1,0")]
        public void Details_Unreadable_IsRefused(string details)
        {
            Assert.False(CableTrack.TryParse(details, out _));
        }

        [Fact]
        public void Update_ClipPayOutAndRelease_WritesOnlyTheChanges()
        {
            var r = new Recorder();
            Assert.Equal(0, r.See(10.0));
            Assert.Equal(1, r.See(11.0, Line(2f)));
            Assert.Equal(0, r.See(11.1, Line(2.2f)));
            Assert.Equal(0, r.See(11.2, Line(2.6f)));   // a step, but too soon
            Assert.Equal(1, r.See(11.6, Line(2.7f)));
            Assert.Equal(1, r.See(20.0));
            Assert.Equal(0, r.See(20.1));

            Assert.Equal(new[] { SegmentEventType.CableHeld, SegmentEventType.CableHeld, SegmentEventType.CableReleased },
                r.events.Select(e => e.type));
            Assert.EndsWith(";new=1", r.events[0].details);
            Assert.False(CableTrack.IsRestatement(r.events[0]));
            Assert.True(CableTrack.IsRestatement(r.events[1]));
            Assert.False(CableTrack.IsRestatement(r.events[2]));
        }

        [Fact]
        public void Update_FirstLook_IsNoNews()
        {
            var r = new Recorder();
            Assert.Equal(1, r.See(10.0, Line(5f)));
            Assert.True(CableTrack.IsRestatement(r.events[0]));
        }

        [Fact]
        public void Update_FarShipSplits_IsWrittenAtOnce()
        {
            var r = new Recorder();
            r.See(10.0, Line(5f));
            Assert.Equal(1, r.See(10.1, Line(5f, guid: Guid2)));
            Assert.Contains(Guid2, r.events[1].details);
        }

        [Fact]
        public void Update_HoppingKerbal_DoesNotWriteEveryHop()
        {
            var r = new Recorder();
            r.See(0.0, Line(5f, hangs: true));
            for (int i = 1; i <= 28; i++) r.See(i * 0.1, Line(5f, hangs: i % 2 == 0));
            Assert.Single(r.events);
            r.See(3.1, Line(5f, hangs: false));
            Assert.Equal(2, r.events.Count);
        }

        [Fact]
        public void Update_ReadBackCable_HasTimeToComeBackAfterALoad()
        {
            CableState s = Line(5f);
            var open = new Dictionary<string, OpenCable>
            {
                [CableTrack.KeyOf(s)] = new OpenCable { state = s, lastWriteUT = 10.0, unseen = true, unseenSinceUT = 10.0 },
            };
            var events = new List<SegmentEvent>();
            var none = new List<CableState>();

            Assert.Equal(0, CableTrack.Update(open, none, 12.0, false, events));
            Assert.Equal(0, CableTrack.Update(open, new List<CableState> { s }, 13.0, false, events));
            Assert.Equal(1, CableTrack.Update(open, none, 13.1, false, events));

            open[CableTrack.KeyOf(s)] = new OpenCable { state = s, unseen = true, unseenSinceUT = 20.0 };
            Assert.Equal(1, CableTrack.Update(open, none, 25.1, false, events));
            Assert.All(events, e => Assert.Equal(SegmentEventType.CableReleased, e.type));
        }

        [Fact]
        public void Evaluate_ShowsEachCableFromItsClipToItsRelease()
        {
            CableState line = Line(5f), other = Line(9f, part: 300u);
            var samples = CableTrack.Read(new List<SegmentEvent>
            {
                Released(30.0, line), Held(10.0, line), Held(20.0, other),
                new SegmentEvent { ut = 15.0, type = SegmentEventType.TimeJump },
                new SegmentEvent { ut = 16.0, type = SegmentEventType.CableHeld, details = "nonsense" },
            }, out int unreadable);
            var into = new List<CableSample>();

            Assert.Equal(1, unreadable);
            CableTrack.Evaluate(samples, 9.9, into);
            Assert.Empty(into);
            CableTrack.Evaluate(samples, 25.0, into);
            Assert.Equal(2, into.Count);
            CableTrack.Evaluate(samples, 30.0, into);
            Assert.Equal(300u, Assert.Single(into).state.far.partPid);
            // Back again, as a loop does.
            CableTrack.Evaluate(samples, 10.0, into);
            Assert.Equal(200u, Assert.Single(into).state.far.partPid);
        }

        [Fact]
        public void Evaluate_LengthGoesOverInTheLastSecond()
        {
            var samples = CableTrack.Read(new List<SegmentEvent> { Held(10.0, Line(5f)), Held(20.0, Line(6f)) }, out _);
            var into = new List<CableSample>();

            CableTrack.Evaluate(samples, 18.0, into);
            Assert.Equal(5f, into[0].state.length, 0.001f);
            CableTrack.Evaluate(samples, 19.5, into);
            Assert.Equal(5.5f, into[0].state.length, 0.001f);
            CableTrack.Evaluate(samples, 20.0, into);
            Assert.Equal(6f, into[0].state.length, 0.001f);
        }

        [Fact]
        public void Split_SaysAgainWhatStillHangs()
        {
            CableState gone = Line(5f), hanging = Line(9f, part: 300u);
            hanging.isNew = true;
            var first = new List<SegmentEvent> { Held(10.0, gone), Held(11.0, hanging), Released(12.0, gone) };
            var second = new List<SegmentEvent> { Released(40.0, hanging) };

            Assert.Equal(1, CableTrack.SeedSecondPieceAtSplit(first, second, 20.0));
            Assert.Equal(20.0, second[0].ut);
            Assert.True(CableTrack.IsRestatement(second[0]));
            Assert.Equal(0, CableTrack.SeedSecondPieceAtSplit(first, second, 20.0));
            Assert.Equal(0, CableTrack.SeedSecondPieceAtSplit(null, second, 20.0));
        }

        [Fact]
        public void NoOpVisit_ACableThatHungAlready_IsNoReasonToKeepIt()
        {
            Assert.False(GhostingTriggerClassifier.IsGhostingSegmentEvent(SegmentEventType.CableHeld));
            Assert.False(GhostingTriggerClassifier.IsGhostingSegmentEvent(SegmentEventType.CableReleased));
        }

        [Fact]
        public void FarEndRank_TakesTheSameMomentOfTheSameFlight()
        {
            var near = new Recording { RecordingId = "k", TreeId = "t", RecordedVesselGuid = Guid2 };
            var ship = new Recording { RecordingId = "s", TreeId = "t", RecordedVesselGuid = Guid1 };
            var docked = new Recording { RecordingId = "d", TreeId = "t", RecordedVesselGuid = Guid2 };
            var other = new Recording { RecordingId = "o", TreeId = "u", RecordedVesselGuid = Guid2 };
            var secondShip = new Recording { RecordingId = ShipRowId.Of("s", 1), TreeId = "t", RecordedVesselGuid = Guid1 };

            Assert.Equal(3, GhostCables.FarEndRank(near, 100.0, ship, 100.0, Guid1));
            Assert.Equal(2, GhostCables.FarEndRank(near, 100.0, docked, 100.0, Guid1));
            Assert.Equal(0, GhostCables.FarEndRank(near, 100.0, other, 100.0, Guid1));
            Assert.Equal(0, GhostCables.FarEndRank(near, 100.0, ship, 160.0, Guid1));
            Assert.Equal(0, GhostCables.FarEndRank(near, 100.0, secondShip, 100.0, Guid1));
            Assert.Equal(0, GhostCables.FarEndRank(near, double.NaN, ship, 100.0, Guid1));
        }
    }

    public class CableShapeTests
    {
        private static Vector3[] Solve(CableShapeInput c, out int count)
        {
            var nodes = new Vector3[CableShape.MaxNodes];
            count = CableShape.NodeCountFor(c.length);
            CableShape.Solve(c, nodes, count);
            return nodes;
        }

        private static CableShapeInput Input(float distance, float length, bool hangs)
        {
            return new CableShapeInput
            {
                b = new Vector3(distance, 0f, 0f),
                dirA = new Vector3(0f, 0f, 1f),
                dirB = new Vector3(0f, 0f, 1f),
                length = length,
                down = hangs ? new Vector3(0f, -1f, 0f) : Vector3.zero,
            };
        }

        [Fact]
        public void Taut_IsStraight()
        {
            Vector3[] nodes = Solve(Input(10f, 9f, false), out int count);
            Assert.All(nodes.Take(count), n => Assert.True(Math.Abs(n.y) + Math.Abs(n.z) < 1e-5f));
            Assert.Equal(10f, nodes[count - 1].x, 0.001f);
        }

        [Theory]
        [InlineData(10f, 12f, false)]
        [InlineData(10f, 12f, true)]
        [InlineData(2f, 14f, false)]
        [InlineData(2f, 14f, true)]
        [InlineData(0f, 5f, true)]
        public void Slack_UsesAllTheRope_BetweenItsEnds(float distance, float length, bool hangs)
        {
            Vector3[] nodes = Solve(Input(distance, length, hangs), out int count);
            Assert.InRange(CableShape.Length(nodes, count), length * 0.98f, length * 1.02f);
            Assert.Equal(0f, nodes[0].magnitude, 0.001f);
            Assert.Equal(distance, nodes[count - 1].x, 0.001f);
            if (hangs) Assert.True(nodes[count / 2].y < -1f);
        }

        [Fact]
        public void Hanging_LiesOnTheGround_AndBendsWithTheRest()
        {
            CableShapeInput c = Input(6f, 12f, true);
            c.clearance = new[] { 1f, 1f, 1f, 1f };
            Vector3[] nodes = Solve(c, out int count);

            Assert.True(nodes.Take(count).Min(n => n.y) >= -1.001f);
            Assert.InRange(CableShape.Length(nodes, count), 11.5f, 12.5f);
        }

        [Fact]
        public void SameInput_SamePicture()
        {
            CableShapeInput c = Input(6f, 9f, false);
            c.time = 12345.6;
            Vector3[] first = Solve(c, out int count), again = Solve(c, out _);
            Assert.Equal(first.Take(count), again.Take(count));
        }
    }
}
