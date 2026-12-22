using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The optimizer merge leaves the target at the newer layout of its two inputs
    /// (design-recorder-format-step.md 4.1, 4.5, 10.2, owner ruling R8): v1 + v1 -> v1, any pair
    /// with a v2 piece -> v2, the merged samples written in v2 bit for bit as the v1 + v1 merge
    /// of the same pieces reads back; a refused merge moves nothing; a route source is never
    /// merged, so its number and its proof of source never move.
    /// </summary>
    [Collection("Sequential")]
    public class MergeLayoutLiftTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public MergeLayoutLiftTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            SaveFormat.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-merge-lift-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            SaveFormat.ResetForTesting();
            MilestoneStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.SuppressLogging = false;
            try { Directory.Delete(tempDir, true); } catch { }
        }

        private static Recording Piece(string id, int layout, double startUT)
        {
            Recording rec = RecordingLayoutKeptTests.BuildRecording(id, layout, startUT);
            rec.ChainId = "chain-lift";
            rec.ChainBranch = 0;
            return rec;
        }

        private static Recording Merged(int targetLayout, int absorbedLayout)
        {
            Recording target = Piece("lift-target", targetLayout, 1000.0);
            Recording absorbed = Piece("lift-absorbed", absorbedLayout, 1012.0);
            target.ChainIndex = 0;
            absorbed.ChainIndex = 1;
            Assert.Equal("lift-absorbed", RecordingOptimizer.MergeInto(target, absorbed));
            return target;
        }

        private string Write(Recording rec, string name)
        {
            string path = Path.Combine(tempDir, name + ".prec");
            TrajectorySidecarBinary.Write(path, rec, 3);
            return path;
        }

        private static Recording ReadAny(string path)
        {
            SaveFormat.SetCurrentForTesting(SaveFormat.TrajectoryBinary, 2);
            SaveFormat.RegisterStepForTesting(SaveFormat.TrajectoryBinary,
                new SaveFormatUpgradeStep { From = 1, Description = "test: column trajectory layout" });
            try
            {
                Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
                Assert.True(probe.Supported, probe.FailureReason);
                var rec = new Recording();
                TrajectorySidecarBinary.Read(path, rec, probe);
                return rec;
            }
            finally
            {
                SaveFormat.ResetForTesting();
            }
        }

        // catches (mutation 5): the lift removed, or Math.Min in place of Math.Max.
        [Fact]
        public void V1PlusV2_LiftsTheTargetToTwo_AndItsSamplesComeBackBitForBit()
        {
            Recording lifted = Merged(1, 2);
            Assert.Equal(2, lifted.RecordingFormatVersion);
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("MergeInto: layout lifted 1 -> 2 for 'lift-target' (absorbed 'lift-absorbed' is 2)"));

            string v2Path = Write(lifted, "lifted");
            Assert.True(TrajectorySidecarBinary.TryProbe(v2Path, out TrajectorySidecarProbe v2Probe));
            Assert.Equal(2, v2Probe.FormatVersion);

            Recording reference = Merged(1, 1);
            Assert.Equal(1, reference.RecordingFormatVersion);
            string v1Path = Write(reference, "reference");

            TrajectorySidecarV2Tests.AssertSameTrajectory(ReadAny(v1Path), ReadAny(v2Path));
        }

        [Fact]
        public void V2PlusV1_StaysTwo_WithNoLiftLine()
        {
            Recording merged = Merged(2, 1);
            Assert.Equal(2, merged.RecordingFormatVersion);
            Assert.DoesNotContain(logLines, l => l.Contains("layout lifted"));
        }

        [Fact]
        public void V2PlusV2_StaysTwo()
        {
            Assert.Equal(2, Merged(2, 2).RecordingFormatVersion);
            Assert.DoesNotContain(logLines, l => l.Contains("layout lifted"));
        }

        [Fact]
        public void V1PlusV1_StaysOne_AndIsWrittenByTheV1Writer()
        {
            Recording merged = Merged(1, 1);
            Assert.Equal(1, merged.RecordingFormatVersion);
            Assert.DoesNotContain(logLines, l => l.Contains("layout lifted"));

            string path = Write(merged, "v1v1");
            Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
            Assert.Equal(1, probe.FormatVersion);
            // The v1 writer is deterministic: writing the merged recording again gives the
            // same bytes, and they are the bytes the v1 path writes for any v1 recording.
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(Write(merged, "v1v1-again")));
        }

        [Fact]
        public void ARefusedMerge_LeavesBothNumbers()
        {
            Recording target = Piece("refused-target", 1, 1000.0);
            Recording absorbed = Piece("refused-absorbed", 2, 1012.0);
            target.VesselDestroyed = true;

            Assert.Null(RecordingOptimizer.MergeInto(target, absorbed));
            Assert.Equal(1, target.RecordingFormatVersion);
            Assert.Equal(2, absorbed.RecordingFormatVersion);
            Assert.DoesNotContain(logLines, l => l.Contains("layout lifted"));
        }

        private static Recording ChainSegment(string id, int chainIndex, double startUT, double endUT, int layout)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Chain",
                ChainId = "chain-route",
                ChainIndex = chainIndex,
                ChainBranch = 0,
                SegmentPhase = "exo",
                SegmentBodyName = "Mun",
                PlaybackEnabled = true,
                LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel,
                RecordingFormatVersion = layout,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, altitude = 50000, bodyName = "Mun" });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 50000, bodyName = "Mun" });
            return rec;
        }

        private static RouteSourceRef SourceRefOf(Recording rec)
        {
            return new RouteSourceRef
            {
                RecordingId = rec.RecordingId,
                TreeId = rec.TreeId,
                TreeOrder = rec.TreeOrder,
                RecordingFormatVersion = rec.RecordingFormatVersion,
                RecordingSchemaGeneration = rec.RecordingSchemaGeneration,
                SidecarEpoch = rec.SidecarEpoch,
                StartUT = rec.StartUT,
                EndUT = rec.EndUT,
                RouteProofHash = RouteProofHasher.ComputeRouteProofHashFromRecording(rec),
            };
        }

        [Fact]
        public void AMergeablePair_IsMergedAndLifted_UnlessOneIsARouteSource()
        {
            // The pair merges (and lifts) when no route names it ...
            RecordingStore.AddRecordingWithTreeForTesting(ChainSegment("pair-head", 0, 17000, 17030, 1));
            RecordingStore.AddRecordingWithTreeForTesting(ChainSegment("pair-tip", 1, 17030, 17060, 2));
            CommittedListOptimizer.RunMergeSplitToFixedPoint(
                RecordingStore.CommittedRecordings, new HashSet<string>(StringComparer.Ordinal),
                out int merges, out _);
            Assert.Equal(1, merges);
            Recording survivor = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == "pair-head");
            Assert.Equal(2, survivor.RecordingFormatVersion);

            // ... and is never merged when its v1 head is a route source (4.5).
            RecordingStore.ResetForTesting();
            Recording source = ChainSegment("route-head", 0, 17000, 17030, 1);
            Recording neighbour = ChainSegment("route-tip", 1, 17030, 17060, 2);
            RecordingStore.AddRecordingWithTreeForTesting(source);
            RecordingStore.AddRecordingWithTreeForTesting(neighbour);
            RouteSourceRef before = SourceRefOf(source);

            CommittedListOptimizer.RunMergeSplitToFixedPoint(
                RecordingStore.CommittedRecordings, new HashSet<string>(StringComparer.Ordinal) { "route-head" },
                out merges, out _);

            Assert.Equal(0, merges);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
            Assert.Equal(1, source.RecordingFormatVersion);
            Assert.Equal(2, neighbour.RecordingFormatVersion);
            Assert.Equal(before, SourceRefOf(source));
        }
    }
}
