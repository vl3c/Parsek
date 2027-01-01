using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// How a split hands the events past its cut to the second half
    /// (RecordingOptimizer.MoveEventsFromCut), todo WARP-FLICKER-SPLIT-FREEZE.
    /// </summary>
    public class OptimizerEventCutTests
    {
        // What the split did before: each event moved by itself.
        private static void MoveOneByOne(List<PartEvent> source, List<PartEvent> target, double splitUT)
        {
            for (int i = source.Count - 1; i >= 0; i--)
            {
                if (source[i].ut >= splitUT)
                {
                    target.Insert(0, source[i]);
                    source.RemoveAt(i);
                }
            }
        }

        private static PartEvent Event(double ut, int number)
            => new PartEvent { ut = ut, partPersistentId = (uint)number, partName = "p", eventType = PartEventType.LightOn };

        // catches: a cut that reorders events of one instant, drops one, puts the moved ones
        // behind what the second half already holds, or sends an event on the cut to the wrong half.
        [Theory]
        [InlineData(double.NegativeInfinity)]
        [InlineData(0.0)]
        [InlineData(5.0)]
        [InlineData(5.5)]
        [InlineData(100.0)]
        [InlineData(double.NaN)]
        public void SameHalves_AsMovingEachEventByItself(double splitUT)
        {
            var random = new Random(4228);
            for (int round = 0; round < 50; round++)
            {
                // Out of order, with equal times and a time that is not a number.
                var events = new List<PartEvent>();
                for (int i = 0; i < random.Next(0, 40); i++)
                    events.Add(Event(random.Next(20) == 0 ? double.NaN : random.Next(0, 11), i));
                var there = new List<PartEvent> { Event(7, 1000), Event(3, 1001) };
                var first = new List<PartEvent>(events);
                var second = new List<PartEvent>(there);
                var firstBefore = new List<PartEvent>(events);
                var secondBefore = new List<PartEvent>(there);

                RecordingOptimizer.MoveEventsFromCut(first, second, splitUT, e => e.ut);
                MoveOneByOne(firstBefore, secondBefore, splitUT);

                Assert.Equal(firstBefore.Select(e => e.partPersistentId), first.Select(e => e.partPersistentId));
                Assert.Equal(secondBefore.Select(e => e.partPersistentId), second.Select(e => e.partPersistentId));
            }
        }

        [Fact]
        public void NoSource_LeavesTheTargetAlone()
        {
            var second = new List<PartEvent> { Event(1, 1) };
            RecordingOptimizer.MoveEventsFromCut<PartEvent>(null, second, 0, e => e.ut);
            Assert.Single(second);
        }

        // catches: a cut that shifts the whole list for each event. 300,000 events took about a
        // minute that way and take some milliseconds in one walk, so the limit is far from both.
        [Fact]
        public void SplitOfAFloodedRecording_DoesNotStall()
        {
            const int count = 300000;
            var rec = new Recording { RecordingId = "flooded" };
            var frames = new[] { 0.0, 50.0, 100.0, 1000.0 }.Select(ut => new TrajectoryPoint { ut = ut, bodyName = "Minmus" }).ToList();
            rec.Points.AddRange(frames);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, startUT = 0, endUT = 100, frames = frames.GetRange(0, 3),
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, startUT = 100, endUT = 1000, frames = frames.GetRange(2, 2),
            });
            for (int i = 0; i < count; i++)
                rec.PartEvents.Add(new PartEvent
                {
                    ut = 101 + i * 0.002, partPersistentId = (uint)(i % 6), partName = "radPanelLg",
                    eventType = i / 6 % 2 == 0 ? PartEventType.ThermalAnimationHot : PartEventType.ThermalAnimationCold,
                });

            var watch = Stopwatch.StartNew();
            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);
            watch.Stop();

            Assert.Empty(rec.PartEvents);
            Assert.Equal(count, second.PartEvents.Count);
            Assert.True(watch.Elapsed.TotalSeconds < 8, "the split took " + watch.Elapsed.TotalSeconds + " s");
        }
    }
}
