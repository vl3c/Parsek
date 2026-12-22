using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// FLT-2 / REC1-1 / ARC-2: a save of a live recorder, or of one parked by a split, carries the
    /// segment events (a time jump, a held part's pose, a breakage) like every other buffer, so an
    /// F5 then F9 does not lose them.
    /// </summary>
    [Collection("Sequential")]
    public class SaveFlushSegmentEventsTests : IDisposable
    {
        private readonly Planetarium savedPlanetarium;

        public SaveFlushSegmentEventsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            savedPlanetarium = InstallPlanetarium(200.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = savedPlanetarium;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static void Set(object target, string name, object value)
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.True(f != null, "field not found: " + name);
            f.SetValue(target, value);
        }

        private static SegmentEvent Seg(double ut, SegmentEventType type)
            => new SegmentEvent { ut = ut, type = type, details = "d" };

        // Fails if: the save flush leaves the recorder's segment events behind, writes them out of
        // UT order, or keeps them in the buffer so the next save or the stop adds them twice.
        [Fact]
        public void SaveWhileRecording_MovesTheRecordersSegmentEventsOnce()
        {
            var rec = new Recording { RecordingId = "rec_live", VesselPersistentId = 42 };
            rec.SegmentEvents.Add(Seg(160, SegmentEventType.FlagPickedUp));
            var tree = new RecordingTree { Id = "t1", ActiveRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;

            var live = new FlightRecorder { ActiveTree = tree };
            live.Recording.Add(new TrajectoryPoint { ut = 150 });
            live.PartEvents.Add(new PartEvent { ut = 150, eventType = PartEventType.LightOn, partPersistentId = 7 });
            live.SegmentEvents.Add(Seg(150, SegmentEventType.HeldPartPose));

            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            Set(flight, "activeTree", tree);
            Set(flight, "recorder", live);

            flight.FlushRecorderIntoActiveTreeForSerialization();
            flight.FlushRecorderIntoActiveTreeForSerialization();

            Assert.Single(rec.Points);
            Assert.Single(rec.PartEvents);
            Assert.Equal(new[] { SegmentEventType.HeldPartPose, SegmentEventType.FlagPickedUp },
                rec.SegmentEvents.ConvertAll(e => e.type).ToArray());
            Assert.Empty(live.SegmentEvents);
        }

        // Fails if: a save in the frame a split parked the recorder misses its segment events, or
        // the overlay leaves them in memory for the deferred split to add again.
        [Fact]
        public void SaveDuringAParkedSplit_CarriesTheSegmentEvents_AndRestores()
        {
            var parent = new Recording { RecordingId = "rec_parent" };
            parent.Points.Add(new TrajectoryPoint { ut = 100 });
            parent.SegmentEvents.Add(Seg(103, SegmentEventType.FlagPickedUp));
            var tree = new RecordingTree { Id = "t1", ActiveRecordingId = parent.RecordingId };
            tree.Recordings[parent.RecordingId] = parent;

            var parked = new FlightRecorder { ActiveTree = tree };
            parked.Recording.Add(new TrajectoryPoint { ut = 102 });
            parked.SegmentEvents.Add(Seg(102, SegmentEventType.TimeJump));

            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            Set(flight, "activeTree", tree);
            Set(flight, "pendingSplitRecorder", parked);

            ParkedSplitSaveOverlay overlay = flight.BeginParkedSplitSaveOverlay();
            Assert.NotNull(overlay);
            Assert.Equal(2, parent.Points.Count);
            Assert.Equal(new[] { SegmentEventType.TimeJump, SegmentEventType.FlagPickedUp },
                parent.SegmentEvents.ConvertAll(e => e.type).ToArray());
            overlay.Restore();
            Assert.Equal(SegmentEventType.FlagPickedUp, Assert.Single(parent.SegmentEvents).type);
            Assert.Single(parked.SegmentEvents);
        }
    }
}
