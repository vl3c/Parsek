using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo POST-SWITCH-BASELINE-SEED-BACKDATED: a post-switch attitude promotion seeds the
    /// baseline point captured at the switch, while the background recorder kept sampling the
    /// vessel until the promotion. The seed must never land at or before the recording's last
    /// recorded point, or the recording's time runs backwards.
    /// </summary>
    [Collection("Sequential")]
    public class PostSwitchSeedOrderTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public PostSwitchSeedOrderTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static TrajectoryPoint Point(double ut)
        {
            return new TrajectoryPoint { ut = ut, bodyName = "Minmus" };
        }

        // A promoted background recording as the 2026-12-09 play test held it: flat points
        // and a closed Background section sampled up to the promotion UT.
        private static Recording BackgroundTail(double firstUT, double lastUT)
        {
            var rec = new Recording { RecordingId = "rec-bg", VesselName = "Minmus 7 - CL2 Lander" };
            var frames = new List<TrajectoryPoint>();
            for (double ut = firstUT; ut <= lastUT + 1e-9; ut += 1.0)
            {
                rec.Points.Add(Point(ut));
                frames.Add(Point(ut));
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Background,
                startUT = firstUT,
                endUT = lastUT,
                frames = frames,
            });
            return rec;
        }

        [Fact]
        public void BackgroundTailNewerThanBaseline_Skipped()
        {
            Recording rec = BackgroundTail(3345130.0, 3345162.0);
            double latest = FlightRecorder.LatestRecordedUTForSeed(rec, null, null);

            Assert.Equal(3345162.0, latest);
            Assert.True(FlightRecorder.ShouldSkipSeedBehindRecordedTail(3345146.35, latest));
        }

        [Fact]
        public void BaselineNewerThanTail_Seeded()
        {
            Recording rec = BackgroundTail(3345130.0, 3345140.0);
            double latest = FlightRecorder.LatestRecordedUTForSeed(rec, null, null);

            Assert.False(FlightRecorder.ShouldSkipSeedBehindRecordedTail(3345146.35, latest));
        }

        [Fact]
        public void EmptyRecording_Seeded()
        {
            var rec = new Recording { RecordingId = "rec-fresh" };
            double latest = FlightRecorder.LatestRecordedUTForSeed(
                rec, new List<TrajectoryPoint>(), new List<TrajectoryPoint>());

            Assert.True(double.IsNaN(latest));
            Assert.False(FlightRecorder.ShouldSkipSeedBehindRecordedTail(3345146.35, latest));
            Assert.False(FlightRecorder.ShouldSkipSeedBehindRecordedTail(
                3345146.35, FlightRecorder.LatestRecordedUTForSeed(null, null, null)));
        }

        [Fact]
        public void EqualUT_Skipped()
        {
            Recording rec = BackgroundTail(3345140.0, 3345146.0);
            double latest = FlightRecorder.LatestRecordedUTForSeed(rec, null, null);

            Assert.True(FlightRecorder.ShouldSkipSeedBehindRecordedTail(3345146.0, latest));
        }

        [Fact]
        public void LatestUT_ReadsSectionsSegmentsAndBuffers_IgnoresPredicted()
        {
            var rec = new Recording { RecordingId = "rec-mixed" };
            rec.Points.Add(Point(100.0));
            // Section frames newer than the flat points (a background section whose points
            // were not mirrored), and an on-rails segment that closed later still.
            rec.TrackSections.Add(new TrackSection
            {
                source = TrackSectionSource.Background,
                startUT = 100.0,
                endUT = double.NaN,
                frames = new List<TrajectoryPoint> { Point(100.0), Point(105.0) },
            });
            Assert.Equal(105.0, FlightRecorder.LatestRecordedUTForSeed(rec, null, null));

            rec.OrbitSegments.Add(new OrbitSegment { startUT = 105.0, endUT = 110.0 });
            Assert.Equal(110.0, FlightRecorder.LatestRecordedUTForSeed(rec, null, null));

            // A predicted ending is not recorded data.
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 110.0, endUT = 500.0, isPredicted = true });
            rec.TrackSections.Add(new TrackSection
            {
                source = TrackSectionSource.Predicted,
                startUT = 110.0,
                endUT = 400.0,
                frames = new List<TrajectoryPoint> { Point(400.0) },
            });
            Assert.Equal(110.0, FlightRecorder.LatestRecordedUTForSeed(rec, null, null));

            // The recorder's own unflushed buffer and open section count too.
            Assert.Equal(112.0, FlightRecorder.LatestRecordedUTForSeed(
                rec, new List<TrajectoryPoint> { Point(112.0) }, null));
            Assert.Equal(113.0, FlightRecorder.LatestRecordedUTForSeed(
                rec, null, new List<TrajectoryPoint> { Point(113.0) }));
        }

        [Fact]
        public void Recorder_PromotedBackgroundTail_SkipsBackdatedSeedAndLogs()
        {
            Recording rec = BackgroundTail(3345130.0, 3345162.0);
            var tree = new RecordingTree { Id = "tree-1", ActiveRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;
            var recorder = new FlightRecorder { ActiveTree = tree };

            Assert.True(recorder.SkipSeedBehindRecordedTail(3345146.35, "post-switch attitude baseline"));
            Assert.Contains(logLines, l => l.Contains("[Recorder]")
                && l.Contains("Seed point skipped: reason=post-switch attitude baseline")
                && l.Contains("rec=rec-bg")
                && l.Contains("seedUT=3345146.35")
                && l.Contains("lastRecordedUT=3345162.00"));
        }

        [Fact]
        public void Recorder_SeedAfterTail_KeepsRecordingMonotonic()
        {
            Recording rec = BackgroundTail(3345130.0, 3345140.0);
            var tree = new RecordingTree { Id = "tree-1", ActiveRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;
            var recorder = new FlightRecorder { ActiveTree = tree };

            // The seed the recorder accepts is appended after the flushed tail; the one it
            // refuses would have gone there too. Either way the joined list stays ordered.
            var joined = new List<TrajectoryPoint>(rec.Points);
            foreach (double seedUT in new[] { 3345135.0, 3345140.0, 3345146.35 })
            {
                if (!recorder.SkipSeedBehindRecordedTail(seedUT, "post-switch attitude baseline"))
                    joined.Add(Point(seedUT));
            }

            Assert.Equal(rec.Points.Count + 1, joined.Count);
            for (int i = 1; i < joined.Count; i++)
                Assert.True(joined[i].ut > joined[i - 1].ut,
                    $"non-monotonic at {i}: {joined[i - 1].ut} -> {joined[i].ut}");
            Assert.DoesNotContain(logLines, l => l.Contains("seedUT=3345146.35"));
        }

        // SeedTrajectoryPoint needs a live Vessel, so the call-site wiring is pinned on the
        // source: the order guard runs before the point is committed.
        [Fact]
        public void SeedTrajectoryPoint_ChecksTheRecordedTailBeforeCommitting()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                root, "Source", "Parsek", "Recording", "FlightRecorder.PointCommit.cs")));
            int start = text.IndexOf("internal void SeedTrajectoryPoint(", StringComparison.Ordinal);
            Assert.True(start >= 0, "SeedTrajectoryPoint not found");
            int end = text.IndexOf("ParsekLog.Verbose(\"Recorder\",", start, StringComparison.Ordinal);
            Assert.True(end > start, "SeedTrajectoryPoint commit log not found");
            string body = text.Substring(start, end - start);
            int guard = body.IndexOf("if (SkipSeedBehindRecordedTail(point.ut, reason))", StringComparison.Ordinal);
            int commit = body.IndexOf("CommitRecordedPoint(point, v);", StringComparison.Ordinal);
            Assert.True(guard >= 0, "seed order guard missing from SeedTrajectoryPoint");
            Assert.True(commit > guard, "seed order guard must run before CommitRecordedPoint");
        }
    }
}
