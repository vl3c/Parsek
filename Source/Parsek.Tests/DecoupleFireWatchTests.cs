using System;
using System.Collections.Generic;
using System.IO;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The recorded decoupler fire state (design-part-ghost-parity.md G.7, "Y4 torn decouplers"):
    /// its encoding on a Decoupled event, the recorder's wait for stock's onStageSeparation, and
    /// the round trip through both trajectory codecs.
    /// </summary>
    public class DecoupleFireWatchTests
    {
        // One call scope (frame and physics-step phase) for the tests that stay inside one call.
        private const long S = 2 * 8046;

        private static PartEvent Decoupled(uint pid, double ut)
            => FlightRecorder.BuildDecoupledPartEvent(pid, "part" + pid, ut);

        // ----- encoding -----

        [Fact]
        public void Read_ABuiltDecoupledEvent_IsUnrecorded()
        {
            Assert.Equal(DecoupleFireState.Unrecorded, DecoupleFire.Read(Decoupled(1, 10.0)));
        }

        [Fact]
        public void With_RoundTripsEveryState()
        {
            foreach (DecoupleFireState s in Enum.GetValues(typeof(DecoupleFireState)))
                Assert.Equal(s, DecoupleFire.Read(DecoupleFire.With(Decoupled(1, 10.0), s)));
            Assert.Equal(0f, DecoupleFire.With(Decoupled(1, 10.0), DecoupleFireState.Unrecorded).value);
        }

        [Fact]
        public void Read_AnOtherValueOrEventType_IsUnrecorded()
        {
            PartEvent e = Decoupled(1, 10.0);
            e.value = 0.5f;
            Assert.Equal(DecoupleFireState.Unrecorded, DecoupleFire.Read(e));
            var engine = new PartEvent { eventType = PartEventType.EngineThrottle, value = DecoupleFire.FiredValue };
            Assert.Equal(DecoupleFireState.Unrecorded, DecoupleFire.Read(engine));
        }

        [Fact]
        public void Words_AreDistinct()
        {
            var seen = new HashSet<string>();
            foreach (DecoupleFireState s in Enum.GetValues(typeof(DecoupleFireState)))
                Assert.True(seen.Add(DecoupleFire.Word(s)));
        }

        // ----- the watch -----

        [Fact]
        public void Note_StampsNotFired_AndAFireOfTheChildMarksItFired()
        {
            var events = new List<PartEvent> { Decoupled(200, 13.46) };
            var watch = new DecoupleFireWatch();
            Assert.True(watch.Note(events, 0, 100, S));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(events[0]));
            Assert.Equal(1, watch.MarkFired(200, 13.46, S));
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(events[0]));
            Assert.Equal(0, watch.WaitingCount);
        }

        [Fact]
        public void AFireOfTheJointParent_MarksTheChildsEventFired()
        {
            // A decoupler whose explosive node holds the part below: that part's joint breaks.
            var events = new List<PartEvent> { Decoupled(300, 5.0) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 200, S);
            Assert.Equal(1, watch.MarkFired(200, 5.0, S));
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(events[0]));
        }

        [Fact]
        public void AJointTornOffWithNoFire_StaysNotFired()
        {
            var events = new List<PartEvent> { Decoupled(200, 19.54) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 100, S);
            // another decoupler fires: not this joint, and no later fire can be its own
            Assert.Equal(0, watch.MarkFired(999, 19.54, S));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(events[0]));
            Assert.Equal(0, watch.WaitingCount);
        }

        [Fact]
        public void AFireAtALaterUT_DoesNotMarkAnEarlierWait()
        {
            var events = new List<PartEvent> { Decoupled(200, 19.54) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 100, S);
            Assert.Equal(0, watch.MarkFired(200, 19.56, S));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(events[0]));
            Assert.Equal(0, watch.WaitingCount);
        }

        [Fact]
        public void ATearInThePhysicsStep_ThenStagingTheDecouplerAtTheSameUT_StaysNotFired()
        {
            // Frame 8413: physics tears the TD-12's own joint (physics-step scope); in the same
            // frame's Update, before UT moves, the player stages that TD-12: its OnDecouple breaks
            // the joint on its other side and fires onStageSeparation (Update scope).
            const long physicsStep = 2 * 8413 + 1, update = 2 * 8413;
            var events = new List<PartEvent> { Decoupled(200, 19.54) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 100, physicsStep);
            events.Add(Decoupled(300, 19.54));
            watch.Note(events, 1, 200, update);
            Assert.Equal(1, watch.MarkFired(200, 19.54, update));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(events[0]));
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(events[1]));
            Assert.Equal(0, watch.WaitingCount);
        }

        [Fact]
        public void ATearThenAStageInALaterFrameOfTheSameUT_StaysNotFired()
        {
            var events = new List<PartEvent> { Decoupled(200, 19.54) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 100, 2 * 8413);
            Assert.Equal(0, watch.MarkFired(200, 19.54, 2 * 8414));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(events[0]));
        }

        [Fact]
        public void TwoDecouplersOfOneStage_EachMarksOnlyItsOwnJoint()
        {
            var events = new List<PartEvent> { Decoupled(200, 30.8) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 100, S);
            Assert.Equal(1, watch.MarkFired(200, 30.8, S));
            events.Add(Decoupled(210, 30.8));
            watch.Note(events, 1, 110, S);
            Assert.Equal(1, watch.MarkFired(210, 30.8, S));
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(events[0]));
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(events[1]));
        }

        [Fact]
        public void ReadCallScope_OffTheGame_IsZero()
        {
            // Unity cannot be read on the test host; the recorders then scope every call alike.
            if (UnityEntryFactAttribute.HostRefusesUnityBodiesOnEntry)
                Assert.Equal(0L, DecoupleFireWatch.ReadCallScope());
        }

        [Fact]
        public void ANoteAtALaterUT_DropsTheEarlierWait()
        {
            var events = new List<PartEvent> { Decoupled(1, 1.0), Decoupled(2, 2.0) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 10, S);
            watch.Note(events, 1, 10, S);
            Assert.Equal(1, watch.WaitingCount);
            Assert.Equal(1, watch.MarkFired(10, 2.0, S));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(events[0]));
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(events[1]));
        }

        [Fact]
        public void AnOmniDecoupler_MarksEveryJointOfItsCall()
        {
            // An omni decoupler decouples every child and then itself, all at one UT.
            var events = new List<PartEvent> { Decoupled(301, 7.0), Decoupled(302, 7.0), Decoupled(200, 7.0) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 200, S);
            watch.Note(events, 1, 200, S);
            watch.Note(events, 2, 100, S);
            Assert.Equal(3, watch.MarkFired(200, 7.0, S));
            foreach (PartEvent e in events)
                Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(e));
        }

        [Fact]
        public void AShiftedList_StillFindsItsEvent()
        {
            var events = new List<PartEvent> { Decoupled(200, 3.0) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 100, S);
            events.Insert(0, new PartEvent { ut = 1.0, eventType = PartEventType.EngineIgnited, value = 1f });
            Assert.Equal(1, watch.MarkFired(200, 3.0, S));
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(events[1]));
            Assert.Equal(1f, events[0].value);
        }

        [Fact]
        public void AnEventGoneFromItsList_IsNotMarked()
        {
            var events = new List<PartEvent> { Decoupled(200, 3.0) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 100, S);
            events.Clear();
            Assert.Equal(0, watch.MarkFired(200, 3.0, S));
            Assert.Equal(0, watch.WaitingCount);
        }

        [Fact]
        public void Note_RefusesABadIndexOrANonDecoupledEvent()
        {
            var watch = new DecoupleFireWatch();
            var events = new List<PartEvent> { new PartEvent { eventType = PartEventType.Destroyed } };
            Assert.False(watch.Note(events, 0, 1, S));
            Assert.False(watch.Note(events, 1, 1, S));
            Assert.False(watch.Note(null, 0, 1, S));
            Assert.Equal(0f, events[0].value);
            Assert.Equal(0, watch.WaitingCount);
        }

        [Fact]
        public void MarkFired_ZeroPid_MarksNothing_AndClearEmpties()
        {
            var events = new List<PartEvent> { Decoupled(200, 3.0) };
            var watch = new DecoupleFireWatch();
            watch.Note(events, 0, 0, S);
            Assert.Equal(0, watch.MarkFired(0, 3.0, S));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(events[0]));
            Assert.Equal(0, watch.WaitingCount);
            events[0] = Decoupled(200, 3.0);
            watch.Note(events, 0, 0, S);
            Assert.Equal(1, watch.WaitingCount);
            watch.Clear();
            Assert.Equal(0, watch.WaitingCount);
        }

        // ----- serialization -----

        private static Recording WithDecoupleStates()
        {
            var rec = new Recording
            {
                RecordingId = "decouple-fire-roundtrip",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
            };
            rec.PartEvents.Add(DecoupleFire.With(Decoupled(200, 13.46), DecoupleFireState.Fired));
            rec.PartEvents.Add(DecoupleFire.With(Decoupled(201, 19.54), DecoupleFireState.NotFired));
            rec.PartEvents.Add(Decoupled(202, 25.32));
            return rec;
        }

        private static void AssertStates(Recording restored)
        {
            Assert.Equal(3, restored.PartEvents.Count);
            Assert.Equal(DecoupleFireState.Fired, DecoupleFire.Read(restored.PartEvents[0]));
            Assert.Equal(DecoupleFireState.NotFired, DecoupleFire.Read(restored.PartEvents[1]));
            Assert.Equal(DecoupleFireState.Unrecorded, DecoupleFire.Read(restored.PartEvents[2]));
        }

        [Fact]
        public void BinarySidecar_RoundTripsTheFireState()
        {
            Recording rec = WithDecoupleStates();
            string path = Path.Combine(Path.GetTempPath(),
                "parsek-decouple-fire-" + Guid.NewGuid().ToString("N") + ".prec");
            try
            {
                TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 1);
                Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
                var restored = new Recording();
                TrajectorySidecarBinary.Read(path, restored, probe);
                AssertStates(restored);
            }
            finally
            {
                if (File.Exists(path)) { try { File.Delete(path); } catch { } }
            }
        }

        [Fact]
        public void TextSidecar_RoundTripsTheFireState()
        {
            Recording rec = WithDecoupleStates();
            var node = new ConfigNode("TRAJ");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, rec);
            var restored = new Recording();
            TrajectoryTextSidecarCodec.DeserializePartEvents(node, restored);
            AssertStates(restored);
        }

        [Fact]
        public void RecordingBuilder_WritesEachFireState()
        {
            ConfigNode node = new RecordingBuilder("Stack")
                .AddDecoupledEvent(13.46, 200, "Decoupler.1", fired: true)
                .AddDecoupledEvent(19.54, 201, "Decoupler.1", fired: false)
                .AddDecoupledEvent(25.32, 202, "fuelTankSmallFlat", fired: null)
                .Build();
            var restored = new Recording();
            TrajectoryTextSidecarCodec.DeserializePartEvents(node, restored);
            AssertStates(restored);
        }
    }
}
