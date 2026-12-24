using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <c>SessionMerger.MergeTree</c> skips the recordings a commit keeps as they are committed
    /// (GAP3-3 of PROJECT-REVIEW-2026-12-22): nothing touches them, not even the checkpoint
    /// ensure that marks a recording dirty. A caller with no kept ids gets the old result.
    /// </summary>
    [Collection("Sequential")]
    public class SessionMergerKeptRecordingsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SessionMergerKeptRecordingsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Orbital(string id)
        {
            var rec = new Recording { RecordingId = id, VesselName = id, TreeId = "kept" };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 80000.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 400.0, altitude = 80000.0, bodyName = "Kerbin" });
            rec.OrbitSegments = new List<OrbitSegment>
            {
                new OrbitSegment
                {
                    startUT = 150.0, endUT = 350.0, eccentricity = 0.01,
                    semiMajorAxis = 700000.0, epoch = 150.0, bodyName = "Kerbin",
                },
            };
            rec.FilesDirty = false;
            return rec;
        }

        private static RecordingTree Tree(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "kept", TreeName = "Kept", RootRecordingId = recs[0].RecordingId };
            foreach (var r in recs)
                tree.AddOrReplaceRecording(r);
            return tree;
        }

        [Fact]
        public void KeptRecording_IsNotMergedOrTouched_TheOthersAre()
        {
            Recording kept = Orbital("kept-coast");
            Recording other = Orbital("new-coast");
            RecordingTree tree = Tree(kept, other);

            Dictionary<string, Recording> result = SessionMerger.MergeTree(
                tree, new HashSet<string>(StringComparer.Ordinal) { "kept-coast" });

            Assert.False(result.ContainsKey("kept-coast"));
            Assert.True(result.ContainsKey("new-coast"));
            Assert.False(kept.FilesDirty);
            Assert.Empty(kept.TrackSections);
            // The merged one got its checkpoint section and dirty mark, as before.
            Assert.True(other.FilesDirty);
            Assert.NotEmpty(other.TrackSections);
            Assert.Contains(logLines, l => l.Contains("[Merger]")
                && l.Contains("merged=1 recordings keptUnchanged=1"));
        }

        // A caller with no kept ids (or an empty set) gets exactly the old behaviour.
        [Fact]
        public void NoKeptIds_MergesEveryRecording_AsBefore()
        {
            Recording a = Orbital("a");
            Recording b = Orbital("b");
            Dictionary<string, Recording> withNull = SessionMerger.MergeTree(Tree(a, b));
            Assert.Equal(2, withNull.Count);
            Assert.True(a.FilesDirty);
            Assert.True(b.FilesDirty);

            Recording c = Orbital("c");
            Dictionary<string, Recording> withEmpty = SessionMerger.MergeTree(
                Tree(c), new HashSet<string>(StringComparer.Ordinal));
            Assert.Single(withEmpty);
            Assert.True(c.FilesDirty);
            Assert.Equal(withNull["a"].TrackSections.Count, withEmpty["c"].TrackSections.Count);
            Assert.DoesNotContain(logLines, l => l.Contains("keptUnchanged="));
        }
    }
}
