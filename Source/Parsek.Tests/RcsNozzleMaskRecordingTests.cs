using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The recorder half of todo RCS-PER-NOZZLE-RECORDING: which nozzles of an RCS module fire,
    /// written as <see cref="PartEventType.RCSNozzles"/> by <see cref="FlightRecorder.ProcessRcsDebounce"/>
    /// (the shared debounce of the active, background and part parity polls), its seeds, the
    /// rails-span diff, the optimizer's split seeds, the tail trim / no-op classifiers and both
    /// sidecar codecs.
    /// </summary>
    [Collection("Sequential")]
    public class RcsNozzleMaskRecordingTests : IDisposable
    {
        private const int Threshold = FlightRecorder.RcsDebounceFrameThreshold;
        private const int Quiet = FlightRecorder.RcsNozzleDropQuietFrames;
        private const int Coalesce = FlightRecorder.RcsNozzleDropCoalesceFrames;
        private const uint Pid = 5151u;
        private const int Midx = 1;
        private static readonly ulong Key = FlightRecorder.EncodeEngineKey(Pid, Midx);

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RcsNozzleMaskRecordingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-rcs-nozzles-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }

        /// <summary>One module's poll, frame by frame, over caller-owned collections.</summary>
        private sealed class Poll
        {
            internal readonly Dictionary<ulong, int> FrameCounts = new Dictionary<ulong, int>();
            internal readonly HashSet<ulong> ActiveKeys = new HashSet<ulong>();
            internal readonly Dictionary<ulong, float> Throttles = new Dictionary<ulong, float>();
            internal readonly Dictionary<ulong, RcsNozzleMaskState> Nozzles;
            internal readonly List<PartEvent> Events = new List<PartEvent>();
            internal int FrameNo;
            internal double Ut = 500.0;

            internal Poll(bool withNozzles = true)
            {
                Nozzles = withNozzles ? new Dictionary<ulong, RcsNozzleMaskState>() : null;
            }

            /// <summary>Polls one frame; returns that frame's events.</summary>
            internal List<PartEvent> Frame(float[] forces, bool active = true)
            {
                FrameNo++;
                Ut += 0.02;
                var buffer = new List<PartEvent>();
                FlightRecorder.ProcessRcsDebounce(
                    Key, Pid, Midx, "RCSBlock.v2", active, forces, 1f, Ut,
                    FrameCounts, ActiveKeys, Throttles, buffer, Nozzles);
                Events.AddRange(buffer);
                return buffer;
            }

            internal List<PartEvent> Frames(int n, float[] forces, bool active = true)
            {
                var all = new List<PartEvent>();
                for (int i = 0; i < n; i++) all.AddRange(Frame(forces, active));
                return all;
            }

            internal List<PartEvent> Masks => Events.Where(e => e.eventType == PartEventType.RCSNozzles).ToList();
        }

        private static float[] F(params float[] forces) => forces;

        // --- the rule -------------------------------------------------------------------------

        [Fact]
        public void Translation_RecordsOneSide_BeforeTheActivation_AtItsUT()
        {
            var poll = new Poll();
            var start = poll.Frames(Threshold, F(1f, 0f, 1f, 0f));

            Assert.Equal(2, start.Count);
            Assert.Equal(PartEventType.RCSNozzles, start[0].eventType);
            Assert.Equal(PartEventType.RCSActivated, start[1].eventType);
            Assert.Equal(start[0].ut, start[1].ut);
            Assert.Equal(5f, start[0].value);
            Assert.Equal(Pid, start[0].partPersistentId);
            Assert.Equal(Midx, start[0].moduleIndex);

            // Holding the input writes nothing more.
            Assert.Empty(poll.Frames(40, F(1f, 0f, 1f, 0f)));
            Assert.Contains(logLines, l => l.Contains("[Recorder]") && l.Contains("RCS nozzles: pid=5151 midx=1 mask=0x5 lit=2/4"));
        }

        [Fact]
        public void Rotation_RecordsTheNozzlesThatTurnTheCraft()
        {
            var poll = new Poll();
            poll.Frames(Threshold, F(0.7f, 0f, 0f, 0.7f));
            Assert.Equal(new[] { 9f }, poll.Masks.Select(e => e.value).ToArray());
        }

        [Fact]
        public void FirstMask_IsTheOrOfTheDebounceFrames()
        {
            var poll = new Poll();
            poll.Frame(F(1f, 0f, 0f, 0f));
            poll.Frame(F(0f, 1f, 0f, 0f));
            poll.Frames(Threshold - 2, F(0f, 0f, 0f, 1f));
            var masks = poll.Masks;
            Assert.Single(masks);
            Assert.Equal(11f, masks[0].value);
        }

        [Fact]
        public void SasDither_KeepsBothSidesLit_AndWritesOnce()
        {
            var poll = new Poll();
            for (int i = 0; i < 200; i++)
                poll.Frame((i / 3) % 2 == 0 ? F(0.3f, 0f, 0f, 0f) : F(0f, 0f, 0.3f, 0f));
            var masks = poll.Masks;
            Assert.Single(masks);
            Assert.Equal(5f, masks[0].value);
            Assert.Single(poll.Events, e => e.eventType == PartEventType.RCSActivated);
        }

        [Fact]
        public void ANozzleJoining_IsWrittenInThatFrame()
        {
            var poll = new Poll();
            poll.Frames(Threshold + 2, F(1f, 0f, 0f, 0f));
            var joined = poll.Frame(F(1f, 1f, 0f, 0f));
            Assert.Single(joined, e => e.eventType == PartEventType.RCSNozzles && e.value == 3f);
        }

        [Fact]
        public void ADrop_WaitsTheQuietFrames()
        {
            var poll = new Poll();
            poll.Frames(Threshold + 2, F(1f, 1f, 0f, 0f));   // frames 1..10; written 0x3 at 8
            int lastFired = poll.FrameNo;
            var writes = new List<(int frame, float mask)>();
            for (int i = 0; i < 30; i++)
                foreach (var e in poll.Frame(F(1f, 0f, 0f, 0f)))
                    if (e.eventType == PartEventType.RCSNozzles) writes.Add((poll.FrameNo, e.value));
            Assert.Equal(new[] { (lastFired + Quiet, 1f) }, writes.ToArray());
        }

        [Fact]
        public void Drops_AreCoalesced()
        {
            var poll = new Poll();
            poll.Frames(Threshold + 2, F(1f, 1f, 1f, 0f));    // frames 1..10; written 0x7 at 8
            poll.Frames(3, F(1f, 1f, 0f, 0f));                // nozzle 2 last fired at 10
            int nozzle1Last = poll.FrameNo;                   // 13
            var writes = new List<(int frame, float mask)>();
            for (int i = 0; i < 40; i++)
                foreach (var e in poll.Frame(F(1f, 0f, 0f, 0f)))
                    if (e.eventType == PartEventType.RCSNozzles) writes.Add((poll.FrameNo, e.value));
            int firstDrop = 10 + Quiet;                        // 22: nozzle 2 leaves
            Assert.True(nozzle1Last + Quiet < firstDrop + Coalesce, "the fixture must exercise the coalesce");
            Assert.Equal(new[] { (firstDrop, 3f), (firstDrop + Coalesce, 1f) }, writes.ToArray());
        }

        [Fact]
        public void QuietFrames_NeverWriteAZeroMask()
        {
            var poll = new Poll();
            poll.Frames(Threshold, F(1f, 0f, 1f, 0f));
            var quiet = poll.Frames(FlightRecorder.RcsStopQuietFrameThreshold, F(0f, 0f, 0f, 0f));
            Assert.DoesNotContain(quiet, e => e.eventType == PartEventType.RCSNozzles);
            Assert.Single(quiet, e => e.eventType == PartEventType.RCSStopped);
            Assert.DoesNotContain(poll.Events, e => e.eventType == PartEventType.RCSNozzles && !(e.value > 0f));
            Assert.False(poll.Nozzles.ContainsKey(Key));
        }

        [Fact]
        public void ANewFiringSpan_WritesItsOwnMask()
        {
            var poll = new Poll();
            poll.Frames(Threshold, F(1f, 0f, 1f, 0f));
            poll.Frame(F(1f, 0f, 1f, 0f), active: false);    // toggled off: stopped at once
            Assert.False(poll.Nozzles.ContainsKey(Key));
            var restart = poll.Frames(Threshold, F(0f, 1f, 0f, 1f));
            Assert.Equal(PartEventType.RCSNozzles, restart[0].eventType);
            Assert.Equal(10f, restart[0].value);
            Assert.Equal(PartEventType.RCSActivated, restart[1].eventType);
        }

        [Fact]
        public void AFailedDebounce_LeavesNoWindow()
        {
            var poll = new Poll();
            poll.Frames(Threshold - 1, F(1f, 0f, 0f, 0f));
            Assert.True(poll.Nozzles.ContainsKey(Key));
            poll.Frame(F(0f, 0f, 0f, 0f));
            Assert.False(poll.Nozzles.ContainsKey(Key));
            Assert.Empty(poll.Events);
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(24, true)]
        [InlineData(25, false)]
        public void OnlyModulesOfTwoTo24Nozzles_WriteAMask(int nozzles, bool writes)
        {
            var poll = new Poll();
            var forces = new float[nozzles];
            forces[0] = 1f;
            poll.Frames(Threshold + 30, forces);
            Assert.Equal(writes ? 1 : 0, poll.Masks.Count);
            Assert.Single(poll.Events, e => e.eventType == PartEventType.RCSActivated);
            Assert.Equal(writes, FlightRecorder.IsRcsNozzleMaskRecordable(nozzles));
        }

        [Fact]
        public void HighestNozzleBit_IsExactInTheFloat()
        {
            var forces = new float[24];
            forces[23] = 1f;
            forces[22] = 1f;
            int mask = FlightRecorder.ComputeRcsFrameNozzleMask(forces);
            Assert.Equal((1 << 23) | (1 << 22), mask);
            Assert.Equal(mask, (int)(float)mask);
        }

        [Fact]
        public void WithoutTheNozzleMap_ThePowerEventsAreUnchanged()
        {
            var with = new Poll();
            var without = new Poll(withNozzles: false);
            var script = new List<float[]>();
            for (int i = 0; i < 60; i++) script.Add((i / 4) % 2 == 0 ? F(0.5f, 0f, 0f, 0f) : F(0f, 0.9f, 0f, 0f));
            for (int i = 0; i < 30; i++) script.Add(F(0f, 0f, 0f, 0f));
            foreach (var forces in script) { with.Frame(forces); without.Frame(forces); }

            Assert.Empty(without.Masks);
            var powerEvents = with.Events.Where(e => e.eventType != PartEventType.RCSNozzles).ToList();
            Assert.Equal(without.Events.Select(e => (e.eventType, e.ut, e.value)),
                powerEvents.Select(e => (e.eventType, e.ut, e.value)));
        }

        [Theory]
        [InlineData(0, 0, 5, true, false)]
        [InlineData(5, 0, 5, true, true)]     // the first mask of a span
        [InlineData(5, 0, 0, false, true)]    // nothing written yet (a seeded module)
        [InlineData(5, 5, 0, false, false)]   // unchanged
        [InlineData(7, 5, 0, false, true)]    // an addition: at once
        [InlineData(1, 5, 7, false, false)]   // a drop: waits the coalesce
        [InlineData(1, 5, 8, false, true)]
        public void WriteDecision(int lit, int written, int framesSince, bool started, bool expected)
            => Assert.Equal(expected, FlightRecorder.ShouldWriteRcsNozzleMask(lit, written, framesSince, started));

        // --- seeds and the rails-span diff ---------------------------------------------------

        [Fact]
        public void Seed_OfAFiringModule_CarriesItsMaskBeforeTheActivation()
        {
            var sets = new PartTrackingSets();
            sets.activeRcsKeys.Add(Key);
            sets.lastRcsThrottle[Key] = 0.25f;
            Assert.Equal(6, PartStateSeeder.SeedRcsNozzleMask(sets, Key, F(0f, 1f, 1f, 0f)));

            var events = PartStateSeeder.EmitSeedEvents(sets, new Dictionary<uint, string> { { Pid, "RCSBlock.v2" } }, 77.0, "Recorder");
            var rcs = events.Where(e => e.partPersistentId == Pid).ToList();
            Assert.Equal(new[] { PartEventType.RCSNozzles, PartEventType.RCSActivated }, rcs.Select(e => e.eventType).ToArray());
            Assert.Equal(6f, rcs[0].value);
            Assert.All(rcs, e => Assert.Equal(77.0, e.ut));

            // The recorder's next poll of the same nozzles writes nothing new.
            var poll = new List<PartEvent>();
            var counts = new Dictionary<ulong, int>();
            FlightRecorder.ProcessRcsDebounce(Key, Pid, Midx, "RCSBlock.v2", true, F(0f, 1f, 1f, 0f), 1f, 77.02,
                counts, sets.activeRcsKeys, sets.lastRcsThrottle, poll, sets.rcsNozzleStates);
            Assert.DoesNotContain(poll, e => e.eventType == PartEventType.RCSNozzles);
        }

        [Fact]
        public void Seed_TakesTheTrackedWindow_NotOnlyTheSeedFrame()
        {
            var sets = new PartTrackingSets();
            var counts = new Dictionary<ulong, int>();
            var buffer = new List<PartEvent>();
            // Two debounce frames on nozzle 0 (window tracked, not yet recording).
            for (int i = 0; i < 2; i++)
                FlightRecorder.ProcessRcsDebounce(Key, Pid, Midx, "b", true, F(1f, 0f, 0f, 0f), 1f, 1.0,
                    counts, sets.activeRcsKeys, sets.lastRcsThrottle, buffer, sets.rcsNozzleStates);
            Assert.Equal(9, PartStateSeeder.SeedRcsNozzleMask(sets, Key, F(0f, 0f, 0f, 1f)));
        }

        [Fact]
        public void Seed_OfAOneNozzleModule_HasNoMask()
        {
            var sets = new PartTrackingSets();
            sets.activeRcsKeys.Add(Key);
            Assert.Equal(0, PartStateSeeder.SeedRcsNozzleMask(sets, Key, F(1f)));
            var events = PartStateSeeder.EmitSeedEvents(sets, new Dictionary<uint, string>(), 1.0, "Recorder");
            Assert.DoesNotContain(events, e => e.eventType == PartEventType.RCSNozzles);
            Assert.Contains(events, e => e.eventType == PartEventType.RCSActivated);
        }

        [Fact]
        public void RailsDiff_ARefiredModule_GetsItsMaskThenItsActivation()
        {
            var before = new PartTrackingSets();
            var after = new PartTrackingSets();
            after.activeRcsKeys.Add(Key);
            after.lastRcsThrottle[Key] = 0.5f;
            PartStateSeeder.SeedRcsNozzleMask(after, Key, F(1f, 1f, 0f, 0f));

            var events = PartStateSeeder.EmitDiffEvents(before, after, new Dictionary<uint, string>(), 9.0, "BgRecorder");
            Assert.Equal(new[] { PartEventType.RCSNozzles, PartEventType.RCSActivated }, events.Select(e => e.eventType).ToArray());
            Assert.Equal(3f, events[0].value);
        }

        [Fact]
        public void RailsDiff_FiringOnBothSides_WritesOnlyAChangedMask()
        {
            var before = new PartTrackingSets();
            before.activeRcsKeys.Add(Key);
            PartStateSeeder.SeedRcsNozzleMask(before, Key, F(1f, 1f, 0f, 0f));
            var same = PartStateSeeder.ClonePartTrackingSets(before);
            Assert.Empty(PartStateSeeder.EmitDiffEvents(before, same, new Dictionary<uint, string>(), 9.0, "BgRecorder"));

            var after = new PartTrackingSets();
            after.activeRcsKeys.Add(Key);
            PartStateSeeder.SeedRcsNozzleMask(after, Key, F(0f, 0f, 1f, 1f));
            var events = PartStateSeeder.EmitDiffEvents(before, after, new Dictionary<uint, string>(), 9.0, "BgRecorder");
            Assert.Single(events);
            Assert.Equal(PartEventType.RCSNozzles, events[0].eventType);
            Assert.Equal(12f, events[0].value);
        }

        [Fact]
        public void Clone_DeepCopiesTheWindow()
        {
            var sets = new PartTrackingSets();
            PartStateSeeder.SeedRcsNozzleMask(sets, Key, F(1f, 0f));
            var clone = PartStateSeeder.ClonePartTrackingSets(sets);
            sets.rcsNozzleStates[Key].lastWrittenMask = 3;
            Assert.Equal(1, clone.rcsNozzleStates[Key].lastWrittenMask);
        }

        [Fact]
        public void DepartedParts_DropTheirWindows()
        {
            var nozzles = new Dictionary<ulong, RcsNozzleMaskState>
            {
                { Key, new RcsNozzleMaskState(4) },
                { FlightRecorder.EncodeEngineKey(777u, 0), new RcsNozzleMaskState(4) },
            };
            FlightRecorder.PruneDepartedTrackingKeys(
                new HashSet<uint> { 777u },
                new HashSet<ulong>(), new Dictionary<ulong, float>(), new HashSet<ulong>(),
                new HashSet<ulong>(), new Dictionary<ulong, float>(), new Dictionary<ulong, int>(),
                new HashSet<ulong>(), new Dictionary<ulong, float>(), new Dictionary<ulong, double>(),
                null, null, nozzles);
            Assert.Equal(new[] { FlightRecorder.EncodeEngineKey(777u, 0) }, nozzles.Keys.ToArray());
        }

        // --- the optimizer -------------------------------------------------------------------

        private static PartEvent Evt(double ut, PartEventType type, float value = 0f)
            => new PartEvent { ut = ut, partPersistentId = Pid, moduleIndex = Midx, eventType = type, partName = "RCSBlock.v2", value = value };

        [Fact]
        public void SplitSeeds_AFiringModule_SeedsItsLatestMaskFirst()
        {
            var events = new List<PartEvent>
            {
                Evt(10, PartEventType.RCSNozzles, 3f),
                Evt(10, PartEventType.RCSActivated, 0.4f),
                Evt(15, PartEventType.RCSNozzles, 12f),
                Evt(16, PartEventType.RCSThrottle, 0.6f),
            };
            var seeds = RecordingOptimizer.BuildTransientStateSeeds(events, 20.0);
            Assert.Equal(new[] { PartEventType.RCSNozzles, PartEventType.RCSActivated }, seeds.Select(e => e.eventType).ToArray());
            Assert.Equal(12f, seeds[0].value);
            Assert.Equal(0.6f, seeds[1].value);
            Assert.All(seeds, s => Assert.Equal(20.0, s.ut));
        }

        [Fact]
        public void SplitSeeds_AStoppedModule_SeedsNoMask()
        {
            var seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Evt(10, PartEventType.RCSNozzles, 3f),
                Evt(10, PartEventType.RCSActivated, 0.4f),
                Evt(12, PartEventType.RCSStopped),
            }, 20.0);
            Assert.Empty(seeds);

            // A later span with no mask of its own (an older recording's shape) seeds none.
            seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Evt(10, PartEventType.RCSNozzles, 3f),
                Evt(10, PartEventType.RCSActivated, 0.4f),
                Evt(12, PartEventType.RCSStopped),
                Evt(14, PartEventType.RCSActivated, 0.4f),
            }, 20.0);
            Assert.Equal(new[] { PartEventType.RCSActivated }, seeds.Select(e => e.eventType).ToArray());
        }

        private static TrajectoryPoint PointAt(double ut) => new TrajectoryPoint
        {
            ut = ut, altitude = 50000.0, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero,
        };

        private static Recording SplittableRecording(params PartEvent[] events)
        {
            var rec = new Recording { RecordingId = "rcs-nozzles-split" };
            foreach (double ut in new[] { 8.0, 34.0, 53.0 }) rec.Points.Add(PointAt(ut));
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 8.0,
                endUT = 53.0,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint> { PointAt(8.0), PointAt(34.0), PointAt(53.0) },
            });
            rec.PartEvents.AddRange(events);
            return rec;
        }

        [Fact]
        public void Split_TheTailStartsWithTheMaskThenTheActivation()
        {
            var rec = SplittableRecording(Evt(20, PartEventType.RCSNozzles, 3f), Evt(20, PartEventType.RCSActivated, 0.4f));
            var tip = RecordingOptimizer.SplitAtUT(rec, 34.0);
            Assert.NotNull(tip);
            var rcs = tip.PartEvents.Where(e => e.partPersistentId == Pid).ToList();
            Assert.Equal(new[] { PartEventType.RCSNozzles, PartEventType.RCSActivated }, rcs.Select(e => e.eventType).ToArray());
            Assert.Equal(3f, rcs[0].value);
            Assert.All(rcs, e => Assert.Equal(34.0, e.ut));
        }

        [Fact]
        public void Split_ABoundaryMaskCoversTheMaskSeed()
        {
            var rec = SplittableRecording(
                Evt(20, PartEventType.RCSNozzles, 3f), Evt(20, PartEventType.RCSActivated, 0.4f),
                Evt(34, PartEventType.RCSNozzles, 12f));
            var tip = RecordingOptimizer.SplitAtUT(rec, 34.0);
            Assert.NotNull(tip);
            var masks = tip.PartEvents.Where(e => e.eventType == PartEventType.RCSNozzles).ToList();
            Assert.Single(masks);
            Assert.Equal(12f, masks[0].value);
            Assert.Contains(tip.PartEvents, e => e.eventType == PartEventType.RCSActivated);
        }

        [Fact]
        public void TheMask_IsInertForTheTailTrim_AndNotMeaningfulForANoOpSegment()
        {
            var mask = Evt(10, PartEventType.RCSNozzles, 5f);
            Assert.True(RecordingOptimizer.IsInertPartEventForTailTrim(mask));
            Assert.False(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(mask));
            Assert.True(GhostingTriggerClassifier.IsGhostingTrigger(PartEventType.RCSNozzles));
            Assert.False(RecordingOptimizer.IsPermanentVisualStateEvent(PartEventType.RCSNozzles));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.RCSNozzles));

            var rec = new Recording();
            rec.PartEvents.Add(Evt(10, PartEventType.RCSActivated, 0.4f));
            rec.PartEvents.Add(Evt(40, PartEventType.RCSNozzles, 5f));
            Assert.Equal(10.0, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        // --- the codecs ------------------------------------------------------------------------

        private static Recording WithMasks()
        {
            var rec = new Recording
            {
                RecordingId = "rcs-nozzle-codec",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration
            };
            rec.Points.Add(PointAt(100));
            rec.Points.Add(PointAt(110));
            rec.PartEvents.Add(Evt(101, PartEventType.RCSNozzles, 5f));
            rec.PartEvents.Add(Evt(101, PartEventType.RCSActivated, 0.25f));
            rec.PartEvents.Add(Evt(102, PartEventType.RCSNozzles, (1 << 23) | 1));
            return rec;
        }

        private static void AssertMasks(Recording restored)
        {
            var masks = restored.PartEvents.Where(e => e.eventType == PartEventType.RCSNozzles).ToList();
            Assert.Equal(new[] { 5f, (float)((1 << 23) | 1) }, masks.Select(e => e.value).ToArray());
            Assert.Equal((1 << 23) | 1, (int)masks[1].value);
            Assert.All(masks, e => Assert.Equal(Midx, e.moduleIndex));
            Assert.Equal(PartEventType.RCSActivated, restored.PartEvents[1].eventType);
        }

        [Fact]
        public void BinarySidecar_RoundTripsTheMask()
        {
            string path = Path.Combine(tempDir, "rcs-nozzles.prec");
            TrajectorySidecarBinary.Write(path, WithMasks(), sidecarEpoch: 1);
            Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
            var restored = new Recording();
            TrajectorySidecarBinary.Read(path, restored, probe);
            AssertMasks(restored);
        }

        [Fact]
        public void TextSidecar_RoundTripsTheMask()
        {
            var node = new ConfigNode("TRAJ");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, WithMasks());
            var restored = new Recording();
            TrajectoryTextSidecarCodec.DeserializePartEvents(node, restored);
            AssertMasks(restored);
        }

        [Fact]
        public void RecordingBuilder_WritesTheMask()
        {
            ConfigNode node = new RecordingBuilder("Block")
                .AddPartEvent(101, Pid, (int)PartEventType.RCSNozzles, "RCSBlock.v2", 5f, Midx)
                .Build();
            var restored = new Recording();
            TrajectoryTextSidecarCodec.DeserializePartEvents(node, restored);
            Assert.Single(restored.PartEvents);
            Assert.Equal(PartEventType.RCSNozzles, restored.PartEvents[0].eventType);
            Assert.Equal(5f, restored.PartEvents[0].value);
        }
    }
}
