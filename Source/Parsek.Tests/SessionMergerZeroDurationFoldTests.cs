using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SessionMerger.ResolveOverlaps and a zero-duration section whose frames continue
    /// the section before it (todo MERGE-ZERO-DURATION-FINAL-SAMPLE-DROPPED): a save
    /// closes the open section at the save UT and reopens a continuation seeded with the
    /// last frame; a stop in the same frame then takes the final sample at that UT and
    /// closes the continuation with zero duration. The final sample must stay in the
    /// sections, or the flat list keeps one point the sections lack and the recording
    /// is written twice on disk (sectionAuthoritative=False).
    /// </summary>
    [Collection("Sequential")]
    public class SessionMergerZeroDurationFoldTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SessionMergerZeroDurationFoldTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static TrajectoryPoint Point(double ut, double alt, string body = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = 1.0 + ut * 1e-4,
                longitude = 2.0 + ut * 1e-4,
                altitude = alt,
                bodyName = body,
                rotation = Quaternion.identity,
                velocity = new Vector3(10f, 0f, 0f)
            };
        }

        private static TrackSection Section(
            double startUT, double endUT, List<TrajectoryPoint> frames,
            TrackSectionSource source = TrackSectionSource.Active,
            ReferenceFrame referenceFrame = ReferenceFrame.Absolute,
            string anchorRecordingId = null,
            List<TrajectoryPoint> bodyFixedFrames = null,
            SegmentEnvironment environment = SegmentEnvironment.ExoBallistic)
        {
            return new TrackSection
            {
                environment = environment,
                referenceFrame = referenceFrame,
                startUT = startUT,
                endUT = endUT,
                source = source,
                sampleRateHz = 5f,
                anchorRecordingId = anchorRecordingId,
                frames = frames,
                bodyFixedFrames = bodyFixedFrames,
                checkpoints = new List<OrbitSegment>(),
                minAltitude = float.NaN,
                maxAltitude = float.NaN
            };
        }

        // The shape measured on a real career: previous section [100,130] whose last
        // frame is at 129.74, then the save-seam continuation [130,130] holding the seed
        // (a copy of the 129.74 frame) and the stop's final sample at 130.
        private static Recording SaveSeamThenStopRecording()
        {
            var p100 = Point(100.0, 70000);
            var p110 = Point(110.0, 70100);
            var p120 = Point(120.0, 70200);
            var p129 = Point(129.74, 70300);
            var p130 = Point(130.0, 70310);

            var rec = new Recording
            {
                RecordingId = "rec-final-sample",
                VesselName = "Final Sample Vessel",
                TreeId = "test-tree",
                VesselPersistentId = 4242,
                TrackSections = new List<TrackSection>
                {
                    Section(100.0, 130.0, new List<TrajectoryPoint> { p100, p110, p120, p129 }),
                    Section(130.0, 130.0, new List<TrajectoryPoint> { p129, p130 }),
                },
                Points = new List<TrajectoryPoint> { p100, p110, p120, p129, p130 },
                PartEvents = new List<PartEvent>()
            };
            return rec;
        }

        private static RecordingTree TreeOf(Recording rec)
        {
            var tree = new RecordingTree
            {
                Id = "tree-final-sample",
                TreeName = "Final Sample",
                RootRecordingId = rec.RecordingId,
                ActiveRecordingId = rec.RecordingId
            };
            tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        [Fact]
        public void MergeTree_SaveSeamFinalSample_StaysInSectionsAndRecordingIsSectionAuthoritative()
        {
            Recording src = SaveSeamThenStopRecording();

            Dictionary<string, Recording> merged = SessionMerger.MergeTree(TreeOf(src));
            Recording rec = merged[src.RecordingId];

            TrackSection only = Assert.Single(rec.TrackSections);
            Assert.Equal(100.0, only.startUT);
            Assert.Equal(130.0, only.endUT);
            Assert.Equal(5, only.frames.Count);
            Assert.Equal(130.0, only.frames[only.frames.Count - 1].ut);

            Assert.True(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(rec));
            Assert.Equal(5, rec.Points.Count);
            Assert.Equal(130.0, rec.Points[rec.Points.Count - 1].ut);

            // The source recording's section list is not mutated by the fold.
            Assert.Equal(4, src.TrackSections[0].frames.Count);

            Assert.Contains(logLines, l => l.Contains("[Merger]")
                && l.Contains("ResolveOverlaps: folded zero-duration section at ut=130.00")
                && l.Contains("source=Active ref=Absolute")
                && l.Contains("into section [100.00,130.00] frames=+1 bodyFixedFrames=+0"));
            Assert.DoesNotContain(logLines, l => l.Contains("skipping zero-duration section"));
            Assert.Contains(logLines, l => l.Contains("[Merger]")
                && l.Contains("recording='rec-final-sample' flatSync=track-sections"));
            Assert.DoesNotContain(logLines, l => l.Contains("flatSync=preserved-flat-copy"));
        }

        [Fact]
        public void ResolveOverlaps_SeedOnlyZeroDurationSection_StillDropped()
        {
            var p100 = Point(100.0, 70000);
            var p129 = Point(129.74, 70300);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { p100, p129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { p129 }),
            };

            List<TrackSection> result = SessionMerger.ResolveOverlaps(sections);

            TrackSection only = Assert.Single(result);
            Assert.Equal(2, only.frames.Count);
            Assert.Contains(logLines, l => l.Contains("[Merger]")
                && l.Contains("ResolveOverlaps: skipping zero-duration section at ut=130.00 source=Active"));
            Assert.DoesNotContain(logLines, l => l.Contains("folded zero-duration section"));
        }

        [Fact]
        public void ResolveOverlaps_FramelessZeroDurationSection_StillDropped()
        {
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), Point(129.74, 70300) }),
                Section(130.0, 130.0, new List<TrajectoryPoint>()),
            };

            List<TrackSection> result = SessionMerger.ResolveOverlaps(sections);

            TrackSection only = Assert.Single(result);
            Assert.Equal(2, only.frames.Count);
            Assert.Contains(logLines, l => l.Contains("skipping zero-duration section at ut=130.00"));
        }

        [Fact]
        public void ResolveOverlaps_RelativeZeroDurationSection_FoldsFramesAndBodyFixedFramesInStep()
        {
            var rel100 = Point(100.0, 5.0);
            var rel129 = Point(129.74, 6.0);
            var rel130 = Point(130.0, 6.5);
            var bf100 = Point(100.0, 70000);
            var bf129 = Point(129.74, 70300);
            var bf130 = Point(130.0, 70310);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { rel100, rel129 },
                    referenceFrame: ReferenceFrame.Relative, anchorRecordingId: "anchor-a",
                    bodyFixedFrames: new List<TrajectoryPoint> { bf100, bf129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { rel129, rel130 },
                    referenceFrame: ReferenceFrame.Relative, anchorRecordingId: "anchor-a",
                    bodyFixedFrames: new List<TrajectoryPoint> { bf129, bf130 }),
            };

            List<TrackSection> result = SessionMerger.ResolveOverlaps(sections);

            TrackSection only = Assert.Single(result);
            Assert.Equal(3, only.frames.Count);
            Assert.Equal(130.0, only.frames[2].ut);
            Assert.Equal(3, only.bodyFixedFrames.Count);
            Assert.Equal(130.0, only.bodyFixedFrames[2].ut);
            Assert.Equal(70310.0, only.bodyFixedFrames[2].altitude);
            Assert.Contains(logLines, l => l.Contains("folded zero-duration section at ut=130.00")
                && l.Contains("ref=Relative") && l.Contains("frames=+1 bodyFixedFrames=+1"));
        }

        [Fact]
        public void ResolveOverlaps_RelativeZeroDurationSectionOnOtherAnchor_StillDropped()
        {
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 5.0), Point(129.74, 6.0) },
                    referenceFrame: ReferenceFrame.Relative, anchorRecordingId: "anchor-a"),
                Section(130.0, 130.0, new List<TrajectoryPoint> { Point(130.0, 6.5) },
                    referenceFrame: ReferenceFrame.Relative, anchorRecordingId: "anchor-b"),
            };

            List<TrackSection> result = SessionMerger.ResolveOverlaps(sections);

            TrackSection only = Assert.Single(result);
            Assert.Equal(2, only.frames.Count);
            Assert.Contains(logLines, l => l.Contains("skipping zero-duration section at ut=130.00"));
        }

        // The background debris shape from the same session: a Relative section closes at
        // an environment change, a one-frame Absolute section opens and closes at the same
        // UT (seeded with a frame older than its start) and a Relative section follows.
        // The Absolute section continues no section of its own frame, so it is dropped as
        // before; its frame is never folded into a Relative section.
        [Fact]
        public void ResolveOverlaps_BackgroundAbsoluteZeroDurationBetweenRelativeSections_StillDropped()
        {
            var sections = new List<TrackSection>
            {
                Section(88.0, 100.0, new List<TrajectoryPoint> { Point(88.0, 4.0), Point(99.92, 5.0) },
                    source: TrackSectionSource.Background,
                    referenceFrame: ReferenceFrame.Relative, anchorRecordingId: "parent"),
                Section(100.0, 100.0, new List<TrajectoryPoint> { Point(99.92, 70000) },
                    source: TrackSectionSource.Background),
                Section(100.0, 140.0, new List<TrajectoryPoint> { Point(100.0, 5.5), Point(140.0, 9.0) },
                    source: TrackSectionSource.Background,
                    referenceFrame: ReferenceFrame.Relative, anchorRecordingId: "parent"),
            };

            List<TrackSection> result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            Assert.Equal(2, result[0].frames.Count);
            Assert.Equal(2, result[1].frames.Count);
            Assert.Contains(logLines, l => l.Contains("skipping zero-duration section at ut=100.00 source=Background"));
            Assert.DoesNotContain(logLines, l => l.Contains("folded zero-duration section"));
        }

        [Fact]
        public void ResolveOverlaps_BoundarySeamZeroDurationSection_NeverFolded()
        {
            var seam = Section(130.0, 130.0, new List<TrajectoryPoint> { Point(130.0, 70310) },
                source: TrackSectionSource.Background);
            seam.isBoundarySeam = true;
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), Point(129.74, 70300) },
                    source: TrackSectionSource.Background),
                seam,
            };

            List<TrackSection> result = SessionMerger.ResolveOverlaps(sections);

            TrackSection only = Assert.Single(result);
            Assert.Equal(2, only.frames.Count);
            Assert.Contains(logLines, l => l.Contains("skipping zero-duration section at ut=130.00 source=Background"));
        }

        // Each of the next five cells differs from the folding shape in ONE field, so only
        // the guard that reads that field stops the fold.
        private void AssertNotFolded(List<TrackSection> result)
        {
            TrackSection only = Assert.Single(result);
            Assert.Equal(2, only.frames.Count);
            Assert.Equal(129.74, only.frames[1].ut);
            Assert.DoesNotContain(logLines, l => l.Contains("folded zero-duration section"));
            Assert.Contains(logLines, l => l.Contains("skipping zero-duration section at ut=130.00"));
        }

        [Fact]
        public void ResolveOverlaps_ZeroDurationFrameOnAnotherBody_NotFolded()
        {
            var p129 = Point(129.74, 70300);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), p129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { p129, Point(130.0, 70310, body: "Mun") }),
            };

            AssertNotFolded(SessionMerger.ResolveOverlaps(sections));
        }

        [Fact]
        public void ResolveOverlaps_ZeroDurationSectionInAnotherEnvironment_NotFolded()
        {
            var p129 = Point(129.74, 70300);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), p129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { p129, Point(130.0, 70310) },
                    environment: SegmentEnvironment.Atmospheric),
            };

            AssertNotFolded(SessionMerger.ResolveOverlaps(sections));
        }

        [Fact]
        public void ResolveOverlaps_ZeroDurationSectionOfAnotherSource_NotFolded()
        {
            var p129 = Point(129.74, 70300);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), p129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { p129, Point(130.0, 70310) },
                    source: TrackSectionSource.Background),
            };

            AssertNotFolded(SessionMerger.ResolveOverlaps(sections));
        }

        [Fact]
        public void ResolveOverlaps_ZeroDurationFramePastTheTargetEnd_NotFolded()
        {
            var p129 = Point(129.74, 70300);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), p129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { p129, Point(130.5, 70310) }),
            };

            AssertNotFolded(SessionMerger.ResolveOverlaps(sections));
        }

        [Fact]
        public void ResolveOverlaps_ZeroDurationSectionInAnotherReferenceFrame_NotFolded()
        {
            var p129 = Point(129.74, 70300);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), p129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { p129, Point(130.0, 70310) },
                    referenceFrame: ReferenceFrame.Relative),
            };

            AssertNotFolded(SessionMerger.ResolveOverlaps(sections));
        }

        // A Background tail, a Background zero-duration section holding the sample at 130,
        // and an Active section starting at 130. The Background -> Active boundary is an
        // unrecorded gap that MergeTree heals with one seam point at 130; folding the
        // Background sample would leave two samples at 130 and a frame-mismatch boundary
        // the heal skips. The fold is refused, so the heal runs as before.
        [Fact]
        public void MergeTree_ZeroDurationSectionWhereAnotherSourceStarts_NotFolded_HealStillRuns()
        {
            var b90 = Point(90.0, 70000);
            var b129 = Point(129.8, 70000);
            b129.velocity = new Vector3(100f, 0f, 0f);
            var b130 = Point(130.0, 70010);
            var a130 = Point(130.0, 70020);
            var a160 = Point(160.0, 70500);
            var src = new Recording
            {
                RecordingId = "rec-bg-active-seam",
                VesselName = "Seam Vessel",
                TreeId = "test-tree",
                VesselPersistentId = 4343,
                TrackSections = new List<TrackSection>
                {
                    Section(90.0, 130.0, new List<TrajectoryPoint> { b90, b129 },
                        source: TrackSectionSource.Background),
                    Section(130.0, 130.0, new List<TrajectoryPoint> { b129, b130 },
                        source: TrackSectionSource.Background),
                    Section(130.0, 160.0, new List<TrajectoryPoint> { a130, a160 }),
                },
                Points = new List<TrajectoryPoint> { b90, b129, b130, a130, a160 },
                PartEvents = new List<PartEvent>()
            };

            Recording rec = SessionMerger.MergeTree(TreeOf(src))[src.RecordingId];

            Assert.Equal(2, rec.TrackSections.Count);
            Assert.Single(rec.Points, p => p.ut == 130.0);
            Assert.Contains(logLines, l => l.Contains("[Merger]")
                && l.Contains("healed unrecorded-gap") && l.Contains("cause=unrecorded-gap"));
            Assert.Contains(logLines, l => l.Contains("[Merger]")
                && l.Contains("skipping zero-duration section at ut=130.00 source=Background")
                && l.Contains("reason=other-source-section-starts-here"));
            Assert.DoesNotContain(logLines, l => l.Contains("folded zero-duration section"));
        }

        // The mirror: an Active zero-duration section at the UT a Background section
        // starts. No heal runs in this direction, but the Background section's first
        // sample covers the instant, so the fold is refused the same way.
        [Fact]
        public void ResolveOverlaps_ActiveZeroDurationWhereBackgroundStarts_NotFolded()
        {
            var p129 = Point(129.74, 70300);
            var sections = new List<TrackSection>
            {
                Section(100.0, 130.0, new List<TrajectoryPoint> { Point(100.0, 70000), p129 }),
                Section(130.0, 130.0, new List<TrajectoryPoint> { p129, Point(130.0, 70310) }),
                Section(130.0, 160.0, new List<TrajectoryPoint> { Point(130.0, 70320), Point(160.0, 70500) },
                    source: TrackSectionSource.Background),
            };

            List<TrackSection> result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            Assert.Equal(2, result[0].frames.Count);
            Assert.Contains(logLines, l => l.Contains("skipping zero-duration section at ut=130.00 source=Active")
                && l.Contains("reason=other-source-section-starts-here"));
        }
    }
}
