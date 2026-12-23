using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RecordedDataAppend"/>: the one routine every flush, split and save goes through
    /// to move recorded data into its recording.
    /// </summary>
    public class RecordedDataAppendTests
    {
        private static List<PropertyInfo> RecorderBuffers() => typeof(FlightRecorder)
            .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
            .ToList();

        private static IList ListOf(Recording rec, Type listType)
        {
            FieldInfo[] fields = typeof(Recording).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => f.FieldType == listType && !f.Name.StartsWith("PreReFlyAnchor", StringComparison.Ordinal)).ToArray();
            return (IList)Assert.Single(fields).GetValue(rec);
        }

        // Fails if: a buffer added to FlightRecorder is not appended, so what it holds is lost at
        // the next stop, split or save (SegmentEvents was, on two of the four old copies).
        [Fact]
        public void EveryRecorderBuffer_ReachesTheRecording_AndStaysInTheRecorder()
        {
            var recorder = new FlightRecorder();
            List<PropertyInfo> buffers = RecorderBuffers();
            Assert.Equal(6, buffers.Count);
            foreach (PropertyInfo buffer in buffers)
                ((IList)buffer.GetValue(recorder)).Add(Activator.CreateInstance(buffer.PropertyType.GetGenericArguments()[0]));

            var target = new Recording();
            RecordedDataAppend.Append(target, recorder);

            foreach (PropertyInfo buffer in buffers)
            {
                Assert.True(ListOf(target, buffer.PropertyType).Count == 1, buffer.Name + " did not reach the recording");
                Assert.Single((IList)buffer.GetValue(recorder));
            }
            Assert.True(target.FilesDirty);
        }

        // Fails if: events of one instant swap places, so an engine that stopped and lit again at
        // one UT ends up off.
        [Fact]
        public void EventsAreInUtOrder_AndThoseOfOneInstantKeepTheirOrder()
        {
            var target = new Recording();
            target.PartEvents.Add(new PartEvent { ut = 20, eventType = PartEventType.EngineShutdown });
            target.FlagEvents.Add(new FlagEvent { ut = 20, flagSiteName = "first" });
            target.SegmentEvents.Add(new SegmentEvent { ut = 20, details = "first" });
            var source = new Recording();
            foreach (double ut in new double[] { 20, 10 })
            {
                source.PartEvents.Add(new PartEvent { ut = ut, eventType = PartEventType.EngineIgnited });
                source.FlagEvents.Add(new FlagEvent { ut = ut, flagSiteName = "added" });
                source.SegmentEvents.Add(new SegmentEvent { ut = ut, details = "added" });
            }

            RecordedDataAppend.Append(target, source);

            Assert.Equal(new[] { PartEventType.EngineIgnited, PartEventType.EngineShutdown, PartEventType.EngineIgnited },
                target.PartEvents.Select(e => e.eventType));
            Assert.Equal(new[] { "added", "first", "added" }, target.FlagEvents.Select(e => e.flagSiteName));
            Assert.Equal(new[] { "added", "first", "added" }, target.SegmentEvents.Select(e => e.details));
            Assert.Equal(new double[] { 10, 20, 20 }, target.PartEvents.Select(e => e.ut));
        }

        // Fails if: a recording resumed by a later recorder takes that recorder's start place.
        [Fact]
        public void FillStart_GivesOnlyWhatTheRecordingLacks()
        {
            var recorder = new FlightRecorder();
            Set(recorder, "StartBodyName", "Mun");
            Set(recorder, "StartBiome", "Highlands");
            Set(recorder, "StartSituation", "Landed");
            Set(recorder, "LaunchSiteName", "Runway");
            Set(recorder, "RecordingVesselId", 9u);

            var resumed = new Recording { StartBodyName = "Kerbin", StartBiome = "Shores", VesselPersistentId = 4 };
            RecordedDataAppend.FillStart(resumed, recorder);
            Assert.Equal("Kerbin", resumed.StartBodyName);
            Assert.Equal("Shores", resumed.StartBiome);
            Assert.Equal("Landed", resumed.StartSituation);
            Assert.Equal("Runway", resumed.LaunchSiteName);
            Assert.Equal(4u, resumed.VesselPersistentId);

            var blank = new Recording();
            RecordedDataAppend.FillStart(blank, recorder);
            Assert.Equal("Mun", blank.StartBodyName);
            Assert.Equal(9u, blank.VesselPersistentId);
        }

        private static void Set(FlightRecorder recorder, string property, object value) => typeof(FlightRecorder)
            .GetProperty(property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .GetSetMethod(nonPublic: true).Invoke(recorder, new[] { value });
    }
}
