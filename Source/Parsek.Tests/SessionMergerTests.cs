using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class SessionMergerTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SessionMergerTests()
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

        #region Helpers

        /// <summary>
        /// Creates a TrackSection with trajectory frames at start and end UT.
        /// Position is specified as (lat, lon, alt) for boundary discontinuity testing.
        /// </summary>
        private static TrackSection MakeSection(
            double startUT, double endUT,
            TrackSectionSource source = TrackSectionSource.Active,
            double lat = 0.0, double lon = 0.0, double alt = 70000.0,
            double endLat = double.NaN, double endLon = double.NaN, double endAlt = double.NaN,
            string bodyName = "Kerbin",
            ReferenceFrame referenceFrame = ReferenceFrame.Absolute)
        {
            if (double.IsNaN(endLat)) endLat = lat;
            if (double.IsNaN(endLon)) endLon = lon;
            if (double.IsNaN(endAlt)) endAlt = alt;

            var frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = startUT,
                    latitude = lat, longitude = lon, altitude = alt,
                    bodyName = bodyName,
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                },
                new TrajectoryPoint
                {
                    ut = endUT,
                    latitude = endLat, longitude = endLon, altitude = endAlt,
                    bodyName = bodyName,
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                }
            };

            return new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = referenceFrame,
                startUT = startUT,
                endUT = endUT,
                source = source,
                sampleRateHz = 10f,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };
        }

        /// <summary>
        /// Creates a TrackSection with no trajectory frames (checkpoint-only).
        /// </summary>
        private static TrackSection MakeSectionNoFrames(
            double startUT, double endUT,
            TrackSectionSource source = TrackSectionSource.Checkpoint)
        {
            return new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = startUT,
                endUT = endUT,
                source = source,
                sampleRateHz = 0f,
                frames = null,
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };
        }

        private static PartEvent MakePartEvent(
            double ut, uint pid, PartEventType eventType, string partName = "part")
        {
            return new PartEvent
            {
                ut = ut,
                partPersistentId = pid,
                eventType = eventType,
                partName = partName,
                value = 0f,
                moduleIndex = 0
            };
        }

        private static OrbitSegment MakeOrbitSegment(double startUT, double endUT, bool isPredicted)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                inclination = 28.5,
                eccentricity = 0.01,
                semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 90.0,
                argumentOfPeriapsis = 45.0,
                meanAnomalyAtEpoch = 0.2,
                epoch = startUT,
                bodyName = "Kerbin",
                isPredicted = isPredicted,
                orbitalFrameRotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f),
                angularVelocity = new Vector3(0.4f, 0.5f, 0.6f)
            };
        }

        private static Recording MakeRecording(
            string id, string vesselName, List<TrackSection> sections,
            List<PartEvent> events = null)
        {
            var rec = new Recording();
            rec.RecordingId = id;
            rec.VesselName = vesselName;
            rec.TreeId = "test-tree";
            rec.VesselPersistentId = 12345;
            rec.TrackSections = sections ?? new List<TrackSection>();
            rec.PartEvents = events ?? new List<PartEvent>();
            return rec;
        }

        private static RecordingTree MakeTree(
            string name, params Recording[] recordings)
        {
            var tree = new RecordingTree();
            tree.Id = "tree-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            tree.TreeName = name;
            for (int i = 0; i < recordings.Length; i++)
            {
                tree.Recordings[recordings[i].RecordingId] = recordings[i];
            }
            if (recordings.Length > 0)
            {
                tree.RootRecordingId = recordings[0].RecordingId;
                tree.ActiveRecordingId = recordings[0].RecordingId;
            }
            return tree;
        }

        #endregion

        #region ResolveOverlaps — no overlap

        [Fact]
        public void ResolveOverlaps_NoOverlap_ThreeSections_OutputUnchanged()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(100, 200, TrackSectionSource.Background),
                MakeSection(200, 300, TrackSectionSource.Checkpoint)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(3, result.Count);
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(100, result[0].endUT);
            Assert.Equal(TrackSectionSource.Active, result[0].source);

            Assert.Equal(100, result[1].startUT);
            Assert.Equal(200, result[1].endUT);
            Assert.Equal(TrackSectionSource.Background, result[1].source);

            Assert.Equal(200, result[2].startUT);
            Assert.Equal(300, result[2].endUT);
            Assert.Equal(TrackSectionSource.Checkpoint, result[2].source);
        }

        [Fact]
        public void ResolveOverlaps_ZeroDurationSection_Dropped()
        {
            // The endUT <= startUT skip: a degenerate section must never reach merged
            // output (a zero-length section has no frames to render and corrupts the
            // overlap walk). No other cell here feeds one - the classifier fixtures
            // widen explicitly because of this guard.
            var sections = new List<TrackSection>
            {
                MakeSection(100, 100, TrackSectionSource.Active),
                MakeSection(100, 200, TrackSectionSource.Background)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            TrackSection only = Assert.Single(result);
            Assert.Equal(TrackSectionSource.Background, only.source);
            Assert.Equal(100, only.startUT);
            Assert.Equal(200, only.endUT);
        }

        #endregion

        #region ResolveOverlaps — Active beats Background

        [Fact]
        public void ResolveOverlaps_ActiveBeatsBackground()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(50, 150, TrackSectionSource.Background)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            // Active [0-100] preserved
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(100, result[0].endUT);
            Assert.Equal(TrackSectionSource.Active, result[0].source);
            // Background trimmed to [100-150]
            Assert.Equal(100, result[1].startUT);
            Assert.Equal(150, result[1].endUT);
            Assert.Equal(TrackSectionSource.Background, result[1].source);
        }

        #endregion

        #region ResolveOverlaps — Active beats Checkpoint

        [Fact]
        public void ResolveOverlaps_ActiveBeatsCheckpoint()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(0, 200, TrackSectionSource.Checkpoint)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(100, result[0].endUT);
            Assert.Equal(TrackSectionSource.Active, result[0].source);

            Assert.Equal(100, result[1].startUT);
            Assert.Equal(200, result[1].endUT);
            Assert.Equal(TrackSectionSource.Checkpoint, result[1].source);
        }

        #endregion

        #region ResolveOverlaps — Background beats Checkpoint

        [Fact]
        public void ResolveOverlaps_BackgroundBeatsCheckpoint()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Background),
                MakeSection(0, 200, TrackSectionSource.Checkpoint)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(100, result[0].endUT);
            Assert.Equal(TrackSectionSource.Background, result[0].source);

            Assert.Equal(100, result[1].startUT);
            Assert.Equal(200, result[1].endUT);
            Assert.Equal(TrackSectionSource.Checkpoint, result[1].source);
        }

        #endregion

        #region ResolveOverlaps — Active island in Background

        [Fact]
        public void ResolveOverlaps_ActiveIslandInBackground()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 200, TrackSectionSource.Background),
                MakeSection(50, 150, TrackSectionSource.Active)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(3, result.Count);

            // Background [0-50]
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(50, result[0].endUT);
            Assert.Equal(TrackSectionSource.Background, result[0].source);

            // Active [50-150]
            Assert.Equal(50, result[1].startUT);
            Assert.Equal(150, result[1].endUT);
            Assert.Equal(TrackSectionSource.Active, result[1].source);

            // Background [150-200]
            Assert.Equal(150, result[2].startUT);
            Assert.Equal(200, result[2].endUT);
            Assert.Equal(TrackSectionSource.Background, result[2].source);
        }

        [Fact]
        public void ResolveOverlaps_TrimsRelativeBodyFixedPrimaryWithFrames()
        {
            TrackSection background = MakeSection(
                0, 200, TrackSectionSource.Background,
                referenceFrame: ReferenceFrame.Relative);
            background.anchorVesselId = 1234u;
            background.frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 0, latitude = 0, longitude = 0, altitude = 0, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 50, latitude = 1, longitude = 0, altitude = 0, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 150, latitude = 2, longitude = 0, altitude = 0, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 200, latitude = 3, longitude = 0, altitude = 0, bodyName = "Kerbin" }
            };
            background.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 0, latitude = -0.1, longitude = -74.6, altitude = 70000, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 50, latitude = -0.2, longitude = -74.5, altitude = 71000, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 150, latitude = -0.3, longitude = -74.4, altitude = 72000, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 200, latitude = -0.4, longitude = -74.3, altitude = 73000, bodyName = "Kerbin" }
            };

            var sections = new List<TrackSection>
            {
                background,
                MakeSection(50, 150, TrackSectionSource.Active)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(3, result.Count);
            Assert.Equal(new[] { 0.0, 50.0 }, result[0].bodyFixedFrames.Select(p => p.ut).ToArray());
            Assert.Equal(new[] { 150.0, 200.0 }, result[2].bodyFixedFrames.Select(p => p.ut).ToArray());
        }

        #endregion

        #region ResolveOverlaps — gap between sections

        [Fact]
        public void ResolveOverlaps_GapBetweenSections_Preserved()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(200, 300, TrackSectionSource.Background)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(100, result[0].endUT);
            Assert.Equal(200, result[1].startUT);
            Assert.Equal(300, result[1].endUT);
        }

        #endregion

        #region ResolveOverlaps — empty input

        [Fact]
        public void ResolveOverlaps_EmptyInput_EmptyOutput()
        {
            var result = SessionMerger.ResolveOverlaps(new List<TrackSection>());
            Assert.Empty(result);
        }

        [Fact]
        public void ResolveOverlaps_NullInput_EmptyOutput()
        {
            var result = SessionMerger.ResolveOverlaps(null);
            Assert.Empty(result);
        }

        #endregion

        #region ResolveOverlaps — single section

        [Fact]
        public void ResolveOverlaps_SingleSection_OutputUnchanged()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(17000, 17100, TrackSectionSource.Active)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Single(result);
            Assert.Equal(17000, result[0].startUT);
            Assert.Equal(17100, result[0].endUT);
            Assert.Equal(TrackSectionSource.Active, result[0].source);
        }

        #endregion

        #region Boundary discontinuity computation

        [Fact]
        public void ComputeBoundaryDiscontinuity_DifferentPositions_CorrectMeters()
        {
            // Two sections with different end/start positions
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 70000,
                endLat: 0.0, endLon: 0.0, endAlt: 70000);
            var next = MakeSection(100, 200, TrackSectionSource.Background,
                lat: 0.0, lon: 0.0, alt: 70100);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            // Altitude difference of 100m — should be ~100m
            Assert.True(disc > 90f && disc < 110f,
                $"Expected ~100m discontinuity, got {disc}m");
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_AcrossAntimeridian_WrapsLongitude()
        {
            // MERGER-BDISC-LONGITUDE-WRAP: lon 179.72 -> -179.60 over the Mun is a 0.68 degree
            // step (about 2.5 km at 10 km altitude), not a 359.32 degree one (about 1300 km).
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0.0, lon: 179.0, alt: 10000,
                endLat: 0.0, endLon: 179.72, endAlt: 10000, bodyName: "Mun");
            var next = MakeSection(100, 200, TrackSectionSource.Background,
                lat: 0.0, lon: -179.60, alt: 10000, bodyName: "Mun");

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            Assert.True(disc > 2400f && disc < 2600f,
                $"Expected ~2492m across the meridian, got {disc}");
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_SamePosition_ZeroMeters()
        {
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 70000,
                endLat: 0.0, endLon: 0.0, endAlt: 70000);
            var next = MakeSection(100, 200, TrackSectionSource.Background,
                lat: 0.0, lon: 0.0, alt: 70000);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            Assert.Equal(0f, disc);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_NoFramesPrev_ReturnsZero()
        {
            var prev = MakeSectionNoFrames(0, 100);
            var next = MakeSection(100, 200, TrackSectionSource.Active);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            Assert.Equal(0f, disc);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_NoFramesNext_ReturnsZero()
        {
            var prev = MakeSection(0, 100, TrackSectionSource.Active);
            var next = MakeSectionNoFrames(100, 200);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            Assert.Equal(0f, disc);
        }

        #endregion

        #region ResolveOverlaps — boundary discontinuity set at junctions

        [Fact]
        public void ResolveOverlaps_ComputesDiscontinuityAtJunctions()
        {
            // Two adjacent sections with different positions → discontinuity computed
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active,
                    lat: 0.0, lon: 0.0, alt: 70000,
                    endLat: 0.0, endLon: 0.0, endAlt: 70000),
                MakeSection(100, 200, TrackSectionSource.Background,
                    lat: 0.0, lon: 0.0, alt: 70500)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            Assert.Equal(0f, result[0].boundaryDiscontinuityMeters); // First section: no prior
            Assert.True(result[1].boundaryDiscontinuityMeters > 400f,
                $"Expected >400m discontinuity, got {result[1].boundaryDiscontinuityMeters}m");
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_SharedBoundaryPoint_ZeroGap()
        {
            // When the last frame of section N and first frame of section N+1 are
            // the same point (boundary seeding fix #283), discontinuity should be 0.
            var sharedPoint = new TrajectoryPoint
            {
                ut = 100.0,
                latitude = -0.0972, longitude = -74.5575, altitude = 70000,
                bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            };
            var prev = MakeSection(0, 100);
            prev.frames[prev.frames.Count - 1] = sharedPoint;

            var next = MakeSection(100, 200);
            next.frames[0] = sharedPoint;

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);
            Assert.Equal(0f, disc);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_CrossReferenceFrame_ReturnsZero()
        {
            // ABSOLUTE→RELATIVE boundary: lat/lon/alt have different semantics,
            // so comparison is skipped (#283).
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: -0.0972, lon: -74.5575, alt: 70000,
                referenceFrame: ReferenceFrame.Absolute);
            var next = MakeSection(100, 200, TrackSectionSource.Active,
                lat: 50.0, lon: 20.0, alt: 100.0,  // relative offsets (meters)
                referenceFrame: ReferenceFrame.Relative);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);
            Assert.Equal(0f, disc);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_SameReferenceFrame_ComputesDistance()
        {
            // Same reference frame (both ABSOLUTE) with real position gap → non-zero.
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0, lon: 0, alt: 70000,
                endLat: 0, endLon: 0, endAlt: 70000);
            var next = MakeSection(100, 200, TrackSectionSource.Active,
                lat: 0, lon: 0, alt: 70500);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);
            Assert.True(disc > 400f,
                $"Expected >400m for 500m altitude gap, got {disc}m");
        }

        [Fact]
        public void ResolveOverlaps_CrossReferenceFrameBoundary_ZeroDiscontinuity()
        {
            // ABSOLUTE section followed by RELATIVE section — discontinuity should be 0
            // without an aligned bodyFixedFrames shadow because raw Relative fields are
            // anchor-local metres, not body-fixed lat/lon/alt.
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active,
                    lat: -0.0972, lon: -74.5575, alt: 70000,
                    referenceFrame: ReferenceFrame.Absolute),
                MakeSection(100, 200, TrackSectionSource.Active,
                    lat: 50.0, lon: 20.0, alt: 100.0,
                    referenceFrame: ReferenceFrame.Relative)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Equal(2, result.Count);
            Assert.Equal(0f, result[1].boundaryDiscontinuityMeters);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_CrossReferenceFrameWithShadow_ComputesDistance()
        {
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 100.0,
                endLat: 0.0, endLon: 0.0, endAlt: 100.0,
                referenceFrame: ReferenceFrame.Absolute);
            var next = MakeSection(100, 200, TrackSectionSource.Active,
                lat: 144.77, lon: 0.0, alt: 0.0,
                referenceFrame: ReferenceFrame.Relative);
            next.anchorRecordingId = "anchor-rec";
            next.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(100.0, 0.0, 0.0, 244.77)
            };

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.InRange(disc, 144.0f, 145.5f);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_RelativeToAbsoluteWithShadow_ComputesDistance()
        {
            var prev = MakeSectionWithFrame(
                100.0, lat: 144.77, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            prev.startUT = 0.0;
            prev.endUT = 100.0;
            prev.anchorRecordingId = "anchor-rec";
            prev.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(100.0, 0.0, 0.0, 244.77)
            };
            var next = MakeSection(100, 200, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 100.0,
                referenceFrame: ReferenceFrame.Absolute);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.InRange(disc, 144.0f, 145.5f);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_RelativeCrossAnchorWithShadows_ComputesDistance()
        {
            var prev = MakeSectionWithFrame(
                10.0, lat: 1000.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            prev.anchorRecordingId = "anchor-a";
            prev.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(10.0, 0.0, 0.0, 100.0)
            };
            var next = MakeSectionWithFrame(
                15.0, lat: -1000.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            next.anchorRecordingId = "anchor-b";
            next.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(15.0, 0.0, 0.0, 130.0)
            };

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.InRange(disc, 29.0f, 31.0f);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_RelativeShadowUtMismatch_ReturnsZero()
        {
            var prev = MakeSectionWithFrame(
                100.0, lat: 144.77, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            prev.startUT = 0.0;
            prev.endUT = 100.0;
            prev.anchorRecordingId = "anchor-rec";
            prev.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(99.9, 0.0, 0.0, 244.77)
            };
            var next = MakeSection(100, 200, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 100.0,
                referenceFrame: ReferenceFrame.Absolute);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.Equal(0f, disc);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_RelativeSameAnchorSmallDt_UsesAnchorLocalMeters()
        {
            var prev = MakeSectionWithFrame(
                10.0, lat: 0.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            prev.anchorRecordingId = "anchor-rec";
            var next = MakeSectionWithFrame(
                10.0005, lat: 6.85, lon: -1.07, alt: 0.85,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            next.anchorRecordingId = "anchor-rec";

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.InRange(disc, 6.9f, 7.1f);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_RelativeSameAnchorFiftyMsWithoutShadow_ReturnsZero()
        {
            var prev = MakeSectionWithFrame(
                10.0, lat: 0.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            prev.anchorRecordingId = "anchor-rec";
            var next = MakeSectionWithFrame(
                10.05, lat: 144.77, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            next.anchorRecordingId = "anchor-rec";

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.Equal(0f, disc);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_RelativeSameAnchorLargeDt_UsesAlignedShadows()
        {
            var prev = MakeSectionWithFrame(
                10.0, lat: 0.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            prev.anchorRecordingId = "anchor-rec";
            prev.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(10.0, 0.0, 0.0, 100.0)
            };
            var next = MakeSectionWithFrame(
                15.0, lat: 30.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            next.anchorRecordingId = "anchor-rec";
            next.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(15.0, 0.0, 0.0, 130.0)
            };

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.InRange(disc, 29.0f, 31.0f);
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_RelativeUsesCurrentAnchorLocalContract()
        {
            var prev = MakeSectionWithFrame(
                10.0, lat: 0.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            prev.anchorVesselId = 42u;
            var next = MakeSectionWithFrame(
                10.0005, lat: 30.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative);
            next.anchorVesselId = 42u;

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(
                prev, next, RecordingStore.CurrentRecordingFormatVersion);

            Assert.InRange(disc, 29.0f, 31.0f);
        }

        [Fact]
        public void MergeTree_SameAnchorRelativeBoundary_MeasuresAnchorLocalDiscontinuity()
        {
            // Renamed from ..._RelativeThreadsCurrentRecordingFormatThroughProductionCallers,
            // which overclaimed: MergeTree only forwards the format version to
            // MeasureRelativeAwareBoundary / TryGetBodyFixedBoundaryPoint, and
            // neither body reads it, so no fixture here can witness the
            // "threading". What this cell DOES cover is the anchor-local
            // measurement path: two same-anchor Relative sections whose
            // boundary dt is sub-millisecond, measured at ~30 m. The merged
            // recording's own format version is asserted below - that one IS
            // a real copy (SessionMerger copies it onto the merge result).
            // Revisit only if a per-version gate ever lands in the
            // measurement path.
            var background = MakeSectionWithFrame(
                10.0, lat: 0.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = 10.0;
            background.anchorVesselId = 42u;

            var active = MakeSectionWithFrame(
                10.0005, lat: 30.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Active);
            active.startUT = 10.0;
            active.endUT = 11.0;
            active.anchorVesselId = 42u;

            var rec = MakeRecording("rec-current-relative", "Current Relative",
                new List<TrackSection> { background, active });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            var tree = MakeTree("Current Relative Merge", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-current-relative"];

            Assert.InRange(merged.TrackSections[1].boundaryDiscontinuityMeters, 29.0f, 31.0f);
            Assert.DoesNotContain(logLines, l => l.Contains("boundary discontinuity skipped"));
            Assert.Equal(rec.RecordingFormatVersion, merged.RecordingFormatVersion);
        }

        [Fact]
        public void MergeTree_CopiesTheSourceRecordingFormatVersion_NotTheFieldDefault()
        {
            // Recording.RecordingFormatVersion is initialised to
            // RecordingSchema.CurrentRecordingFormatVersion, so asserting the
            // merge result carries the CURRENT version is a tautology - the
            // fresh Recording SessionMerger builds would carry it with the
            // copy deleted. Stamp a version the default cannot be, so the copy
            // itself is the term under test.
            int stamped = RecordingStore.CurrentRecordingFormatVersion + 7;
            var section = MakeSectionWithFrame(
                10.0, lat: 0.0, lon: 0.0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Absolute,
                source: TrackSectionSource.Active);
            section.startUT = 0.0;
            section.endUT = 10.0;
            var rec = MakeRecording("rec-stamped-format", "Stamped Format",
                new List<TrackSection> { section });
            rec.RecordingFormatVersion = stamped;
            Assert.NotEqual(RecordingStore.CurrentRecordingFormatVersion,
                rec.RecordingFormatVersion);

            var merged = SessionMerger.MergeTree(MakeTree("Stamped Format Merge", rec))[
                "rec-stamped-format"];

            Assert.Equal(stamped, merged.RecordingFormatVersion);
        }

        #endregion

        #region PartEvent deduplication

        [Fact]
        public void MergePartEvents_DuplicateEvent_Deduplicated()
        {
            var evA = new List<PartEvent>
            {
                MakePartEvent(100.0, 42, PartEventType.EngineIgnited),
                MakePartEvent(200.0, 42, PartEventType.EngineShutdown)
            };
            var evB = new List<PartEvent>
            {
                MakePartEvent(100.0, 42, PartEventType.EngineIgnited), // duplicate
                MakePartEvent(300.0, 43, PartEventType.Decoupled)
            };

            var result = SessionMerger.MergePartEvents(evA, evB);

            Assert.Equal(3, result.Count); // 4 input - 1 duplicate = 3
        }

        [Fact]
        public void MergePartEvents_SameUtDifferentParts_BothKept()
        {
            var evA = new List<PartEvent>
            {
                MakePartEvent(100.0, 42, PartEventType.EngineIgnited)
            };
            var evB = new List<PartEvent>
            {
                MakePartEvent(100.0, 43, PartEventType.EngineIgnited) // different pid
            };

            var result = SessionMerger.MergePartEvents(evA, evB);

            Assert.Equal(2, result.Count);
        }

        [Fact]
        public void MergePartEvents_SameUtSamePartDifferentType_BothKept()
        {
            var evA = new List<PartEvent>
            {
                MakePartEvent(100.0, 42, PartEventType.EngineIgnited)
            };
            var evB = new List<PartEvent>
            {
                MakePartEvent(100.0, 42, PartEventType.EngineShutdown) // different type
            };

            var result = SessionMerger.MergePartEvents(evA, evB);

            Assert.Equal(2, result.Count);
        }

        [Fact]
        public void MergePartEvents_SameUtSamePartSameTypeDifferentModuleIndex_BothKept()
        {
            // The moduleIndex component of the dedup key: one part carries up to 256
            // engine modules (key = pid<<8 | moduleIndex), so two modules igniting at
            // the same UT on the same part are distinct events. The other dedup cells
            // vary only ut, pid and eventType.
            var a = MakePartEvent(100.0, 42, PartEventType.EngineIgnited);
            a.moduleIndex = 0;
            var b = MakePartEvent(100.0, 42, PartEventType.EngineIgnited);
            b.moduleIndex = 1;

            var result = SessionMerger.MergePartEvents(
                new List<PartEvent> { a }, new List<PartEvent> { b });

            Assert.Equal(2, result.Count);
            Assert.Contains(result, e => e.moduleIndex == 0);
            Assert.Contains(result, e => e.moduleIndex == 1);
        }

        #endregion

        #region PartEvent ordering

        [Fact]
        public void MergePartEvents_Ordering_SortedByUT()
        {
            var evA = new List<PartEvent>
            {
                MakePartEvent(300.0, 42, PartEventType.EngineShutdown),
                MakePartEvent(100.0, 42, PartEventType.EngineIgnited)
            };
            var evB = new List<PartEvent>
            {
                MakePartEvent(200.0, 43, PartEventType.Decoupled)
            };

            var result = SessionMerger.MergePartEvents(evA, evB);

            Assert.Equal(3, result.Count);
            Assert.True(result[0].ut <= result[1].ut);
            Assert.True(result[1].ut <= result[2].ut);
            Assert.Equal(100.0, result[0].ut);
            Assert.Equal(200.0, result[1].ut);
            Assert.Equal(300.0, result[2].ut);
        }

        #endregion

        #region MergeTree — two recordings

        [Fact]
        public void MergeTree_TwoRecordings_BothMerged()
        {
            var rec1 = MakeRecording("rec-1", "Vessel Alpha",
                new List<TrackSection> { MakeSection(0, 100, TrackSectionSource.Active) },
                new List<PartEvent> { MakePartEvent(50, 42, PartEventType.EngineIgnited) });

            var rec2 = MakeRecording("rec-2", "Vessel Beta",
                new List<TrackSection> { MakeSection(0, 200, TrackSectionSource.Background) },
                new List<PartEvent> { MakePartEvent(100, 43, PartEventType.Decoupled) });

            var tree = MakeTree("Test Mission", rec1, rec2);

            var result = SessionMerger.MergeTree(tree);

            Assert.Equal(2, result.Count);
            Assert.True(result.ContainsKey("rec-1"));
            Assert.True(result.ContainsKey("rec-2"));

            Assert.Single(result["rec-1"].TrackSections);
            Assert.Single(result["rec-1"].PartEvents);
            Assert.Single(result["rec-2"].TrackSections);
            Assert.Single(result["rec-2"].PartEvents);
        }

        #endregion

        #region MergeTree — null and empty

        [Fact]
        public void MergeTree_NullTree_EmptyResult()
        {
            var result = SessionMerger.MergeTree(null);
            Assert.Empty(result);
        }

        [Fact]
        public void MergeTree_EmptyTree_EmptyResult()
        {
            var tree = new RecordingTree();
            tree.Id = "empty";
            tree.TreeName = "Empty";

            var result = SessionMerger.MergeTree(tree);
            Assert.Empty(result);
        }

        #endregion

        #region MergeTree — preserves recording metadata

        [Fact]
        public void MergeTree_PreservesVesselNameAndId()
        {
            var rec = MakeRecording("rec-x", "My Rocket",
                new List<TrackSection> { MakeSection(0, 100) });
            rec.VesselPersistentId = 99999;
            rec.TreeId = "tree-abc";
            rec.TerminalStateValue = TerminalState.Orbiting;

            var tree = MakeTree("Metadata Test", rec);

            var result = SessionMerger.MergeTree(tree);

            Assert.Single(result);
            var merged = result["rec-x"];
            Assert.Equal("My Rocket", merged.VesselName);
            Assert.Equal("rec-x", merged.RecordingId);
            Assert.Equal((uint)99999, merged.VesselPersistentId);
            Assert.Equal("tree-abc", merged.TreeId);
            Assert.Equal(TerminalState.Orbiting, merged.TerminalStateValue);
        }

        [Fact]
        public void MergeTree_RebuildsFlatTrajectoryFromAbsoluteTrackSections()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active, lat: 0.0, lon: 0.0, alt: 1000.0),
                MakeSection(150, 200, TrackSectionSource.Background, lat: 0.1, lon: 0.1, alt: 1200.0)
            };
            var rec = MakeRecording("rec-sync", "Sync Vessel", sections);
            rec.Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 999, latitude = 9, longitude = 9, altitude = 9, bodyName = "Kerbin" }
            };

            var tree = MakeTree("Flat Sync", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-sync"];

            Assert.Equal(4, merged.Points.Count);
            Assert.Equal(0.0, merged.Points[0].ut);
            Assert.Equal(100.0, merged.Points[1].ut);
            Assert.Equal(150.0, merged.Points[2].ut);
            Assert.Equal(200.0, merged.Points[3].ut);
        }

        [Fact]
        public void MergeTree_PreservesFlatTailWhenTrackSectionsAreStale()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 10, TrackSectionSource.Active),
                MakeSection(10, 15, TrackSectionSource.Background)
            };
            var rec = MakeRecording("rec-stale", "Tail Vessel", sections);
            rec.Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 0, latitude = 0, longitude = 0, altitude = 70000,
                    bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                },
                new TrajectoryPoint
                {
                    ut = 10, latitude = 0, longitude = 0, altitude = 70000,
                    bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                },
                new TrajectoryPoint
                {
                    ut = 15, latitude = 0, longitude = 0, altitude = 70000,
                    bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                },
                new TrajectoryPoint
                {
                    ut = 20, latitude = 0, longitude = 0, altitude = 70000,
                    bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                }
            };

            var tree = MakeTree("Stale Sections", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-stale"];

            Assert.Equal(4, merged.Points.Count);
            Assert.Equal(0.0, merged.Points[0].ut);
            Assert.Equal(10.0, merged.Points[1].ut);
            Assert.Equal(15.0, merged.Points[2].ut);
            Assert.Equal(20.0, merged.Points[3].ut);
            Assert.Equal(2, merged.TrackSections.Count);
        }

        [Fact]
        public void MergeTree_PreservesOrbitOnlyPredictedTailWhenSectionsHaveNoCheckpoints()
        {
            const double sectionEndUT = 91.426190490723116;
            const double terminalUT = 767.36510226897826;

            var section = MakeSection(
                42.500000000001044,
                sectionEndUT,
                TrackSectionSource.Active,
                lat: -0.09,
                lon: -74.97,
                alt: 2287.47,
                endLat: -0.03,
                endLon: -74.10,
                endAlt: 25000.0);
            var rec = MakeRecording("rec-orbit-tail", "Kerbal X Probe", new List<TrackSection> { section });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            rec.Points = new List<TrajectoryPoint>(section.frames);
            rec.OrbitSegments = new List<OrbitSegment>
            {
                MakeOrbitSegment(sectionEndUT, 400.0, isPredicted: true),
                MakeOrbitSegment(400.0, terminalUT, isPredicted: true)
            };
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.ExplicitEndUT = terminalUT;

            var tree = MakeTree("Orbit Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-orbit-tail"];

            Assert.Equal(2, merged.OrbitSegments.Count);
            Assert.All(merged.OrbitSegments, seg => Assert.True(seg.isPredicted));
            Assert.Equal(sectionEndUT, merged.OrbitSegments[0].startUT);
            Assert.Equal(terminalUT, merged.OrbitSegments[merged.OrbitSegments.Count - 1].endUT);
            Assert.Equal(TerminalState.Destroyed, merged.TerminalStateValue);
            Assert.Equal(terminalUT, merged.ExplicitEndUT);
            Assert.False(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(merged));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-orbit-tail'") &&
                l.Contains("flatSync=preserved-flat-copy"));
        }

        [Fact]
        public void MergeTree_PreservesOrbitOnlyPredictedTailWhenFlatPointsAreStale()
        {
            const double sectionEndUT = 729.417;
            const double terminalUT = 2421.878;

            var section = MakeSection(
                710.297,
                sectionEndUT,
                TrackSectionSource.Active,
                lat: -0.04,
                lon: -74.3,
                alt: 55000.0,
                endLat: -0.03,
                endLon: -74.0,
                endAlt: 54000.0);
            var rec = MakeRecording("rec-stale-orbit-tail", "Kerbal X", new List<TrackSection> { section });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            rec.Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 999.0,
                    latitude = 9.0,
                    longitude = 9.0,
                    altitude = 9.0,
                    bodyName = "Kerbin",
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                }
            };
            rec.OrbitSegments = new List<OrbitSegment>
            {
                MakeOrbitSegment(739.157, 1400.0, isPredicted: true),
                MakeOrbitSegment(1400.0, terminalUT, isPredicted: true)
            };
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.ExplicitEndUT = terminalUT;

            var tree = MakeTree("Stale Orbit Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-stale-orbit-tail"];

            Assert.Equal(2, merged.Points.Count);
            Assert.Equal(710.297, merged.Points[0].ut);
            Assert.Equal(sectionEndUT, merged.Points[1].ut);
            Assert.Equal(2, merged.OrbitSegments.Count);
            Assert.All(merged.OrbitSegments, seg => Assert.True(seg.isPredicted));
            Assert.Equal(739.157, merged.OrbitSegments[0].startUT);
            Assert.Equal(terminalUT, merged.OrbitSegments[merged.OrbitSegments.Count - 1].endUT);
            Assert.False(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(merged));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-stale-orbit-tail'") &&
                l.Contains("flatSync=track-sections-preserved-predicted-orbit-tail:2"));
        }

        [Fact]
        public void MergeTree_PreservesPredictedTailAfterCheckpointPrefixWithRoundTripDrift()
        {
            const double checkpointEndUT = 300.0;
            const double terminalUT = 900.0;

            var atmospheric = MakeSection(
                100.0,
                200.0,
                TrackSectionSource.Active,
                lat: -0.02,
                lon: -74.5,
                alt: 65000.0,
                endLat: -0.01,
                endLon: -74.2,
                endAlt: 72000.0);
            var checkpointSegment = MakeOrbitSegment(200.0, checkpointEndUT, isPredicted: false);
            var checkpoint = MakeSectionNoFrames(200.0, checkpointEndUT, TrackSectionSource.Checkpoint);
            checkpoint.checkpoints.Add(checkpointSegment);

            var rec = MakeRecording(
                "rec-checkpoint-tail",
                "Kerbal X",
                new List<TrackSection> { atmospheric, checkpoint });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            rec.Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 999.0,
                    latitude = 9.0,
                    longitude = 9.0,
                    altitude = 9.0,
                    bodyName = "Kerbin",
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                }
            };

            OrbitSegment sourceCheckpoint = checkpointSegment;
            sourceCheckpoint.startUT += 5e-7;
            sourceCheckpoint.endUT -= 5e-7;
            sourceCheckpoint.inclination += 5e-10;
            sourceCheckpoint.semiMajorAxis += 5e-7;
            sourceCheckpoint.orbitalFrameRotation = new Quaternion(
                sourceCheckpoint.orbitalFrameRotation.x + 5e-7f,
                sourceCheckpoint.orbitalFrameRotation.y,
                sourceCheckpoint.orbitalFrameRotation.z,
                sourceCheckpoint.orbitalFrameRotation.w);
            sourceCheckpoint.angularVelocity = new Vector3(
                sourceCheckpoint.angularVelocity.x,
                sourceCheckpoint.angularVelocity.y + 5e-7f,
                sourceCheckpoint.angularVelocity.z);
            rec.OrbitSegments = new List<OrbitSegment>
            {
                sourceCheckpoint,
                MakeOrbitSegment(320.0, 600.0, isPredicted: true),
                MakeOrbitSegment(600.0, terminalUT, isPredicted: true)
            };
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.ExplicitEndUT = terminalUT;

            var tree = MakeTree("Checkpoint Orbit Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-checkpoint-tail"];

            Assert.Equal(2, merged.Points.Count);
            Assert.Equal(3, merged.OrbitSegments.Count);
            Assert.False(merged.OrbitSegments[0].isPredicted);
            Assert.Equal(200.0, merged.OrbitSegments[0].startUT);
            Assert.Equal(checkpointEndUT, merged.OrbitSegments[0].endUT);
            Assert.All(merged.OrbitSegments.Skip(1), seg => Assert.True(seg.isPredicted));
            Assert.Equal(320.0, merged.OrbitSegments[1].startUT);
            Assert.Equal(terminalUT, merged.OrbitSegments[merged.OrbitSegments.Count - 1].endUT);
            Assert.False(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(merged));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-checkpoint-tail'") &&
                l.Contains("flatSync=track-sections-preserved-predicted-orbit-tail:2"));
        }

        [Fact]
        public void MergeTree_PreservesPredictedTailAfterClippedCheckpointPrefix()
        {
            const double checkpointStartUT = 200.0;
            const double checkpointEndUT = 320.0;
            const double physicalStartUT = 300.0;
            const double physicalEndUT = 350.0;
            const double terminalUT = 900.0;

            var atmospheric = MakeSection(
                100.0,
                checkpointStartUT,
                TrackSectionSource.Active,
                lat: -0.02,
                lon: -74.5,
                alt: 65000.0,
                endLat: -0.01,
                endLon: -74.2,
                endAlt: 72000.0);
            var checkpointSegment = MakeOrbitSegment(
                checkpointStartUT, checkpointEndUT, isPredicted: false);
            var checkpoint = MakeSectionNoFrames(
                checkpointStartUT, checkpointEndUT, TrackSectionSource.Checkpoint);
            checkpoint.checkpoints.Add(checkpointSegment);
            var resumedPhysical = MakeSection(
                physicalStartUT,
                physicalEndUT,
                TrackSectionSource.Background,
                lat: 0.5,
                lon: 1.0,
                alt: 90000.0,
                endLat: 0.6,
                endLon: 1.1,
                endAlt: 95000.0);

            var rec = MakeRecording(
                "rec-clipped-checkpoint-tail",
                "Kerbal X",
                new List<TrackSection> { atmospheric, checkpoint, resumedPhysical });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            rec.Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 999.0,
                    latitude = 9.0,
                    longitude = 9.0,
                    altitude = 9.0,
                    bodyName = "Kerbin",
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                }
            };
            rec.OrbitSegments = new List<OrbitSegment>
            {
                checkpointSegment,
                MakeOrbitSegment(360.0, terminalUT, isPredicted: true)
            };
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.ExplicitEndUT = terminalUT;

            var tree = MakeTree("Clipped Checkpoint Orbit Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-clipped-checkpoint-tail"];

            Assert.Equal(3, merged.TrackSections.Count);
            Assert.Equal(2, merged.OrbitSegments.Count);
            Assert.False(merged.OrbitSegments[0].isPredicted);
            Assert.Equal(checkpointStartUT, merged.OrbitSegments[0].startUT);
            Assert.Equal(physicalStartUT, merged.OrbitSegments[0].endUT);
            Assert.True(merged.OrbitSegments[1].isPredicted);
            Assert.Equal(360.0, merged.OrbitSegments[1].startUT);
            Assert.Equal(terminalUT, merged.OrbitSegments[1].endUT);
            Assert.False(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(merged));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-clipped-checkpoint-tail'") &&
                l.Contains("flatSync=track-sections-preserved-predicted-orbit-tail:1"));
        }

        [Fact]
        public void MergeTree_LegacyBackgroundOnRailsOrbitSegments_NormalizesCheckpointBridge()
        {
            var firstLoaded = MakeSection(
                466.23452445989165,
                477.33452445988155,
                TrackSectionSource.Background,
                lat: 0.0,
                lon: 0.0,
                alt: 85000.0,
                endLat: 0.01,
                endLon: 0.01,
                endAlt: 90000.0);
            var resumedLoaded = MakeSection(
                958.87146746423491,
                979.7714674642159,
                TrackSectionSource.Background,
                lat: 5.0,
                lon: 5.0,
                alt: 203251.0,
                endLat: 5.01,
                endLon: 5.01,
                endAlt: 204000.0);

            var rec = MakeRecording(
                "rec-legacy-bg-gap",
                "Kerbal X Probe",
                new List<TrackSection> { firstLoaded, resumedLoaded });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            rec.OrbitSegments = new List<OrbitSegment>
            {
                MakeOrbitSegment(479.25749137883366, 578.22850700383356, isPredicted: false),
                MakeOrbitSegment(578.22850700383356, 909.023508884545, isPredicted: false),
                MakeOrbitSegment(909.023508884545, 960.51459653102938, isPredicted: false)
            };

            var tree = MakeTree("Legacy BG packed coast", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-legacy-bg-gap"];

            Assert.Equal(5, merged.TrackSections.Count);
            Assert.Equal(ReferenceFrame.Absolute, merged.TrackSections[0].referenceFrame);
            Assert.Equal(ReferenceFrame.OrbitalCheckpoint, merged.TrackSections[1].referenceFrame);
            Assert.Equal(ReferenceFrame.OrbitalCheckpoint, merged.TrackSections[2].referenceFrame);
            Assert.Equal(ReferenceFrame.OrbitalCheckpoint, merged.TrackSections[3].referenceFrame);
            Assert.Equal(ReferenceFrame.Absolute, merged.TrackSections[4].referenceFrame);
            Assert.Equal(TrackSectionSource.Checkpoint, merged.TrackSections[1].source);
            Assert.Equal(TrackSectionSource.Checkpoint, merged.TrackSections[2].source);
            Assert.Equal(TrackSectionSource.Checkpoint, merged.TrackSections[3].source);
            Assert.Equal(3, merged.OrbitSegments.Count);
            Assert.Equal(479.25749137883366, merged.OrbitSegments[0].startUT);
            Assert.Equal(resumedLoaded.startUT, merged.OrbitSegments[2].endUT);
            Assert.Equal(resumedLoaded.startUT, merged.TrackSections[3].endUT);
            Assert.DoesNotContain(merged.TrackSections, s =>
                s.referenceFrame == ReferenceFrame.OrbitalCheckpoint &&
                s.startUT < resumedLoaded.startUT &&
                s.endUT > resumedLoaded.startUT);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("MergeTree: boundary discontinuity") &&
                l.Contains("prevSrc=Background nextSrc=Background"));
            Assert.Contains(logLines, l =>
                l.Contains("EnsureCheckpointSectionsForTopLevelOrbitSegments") &&
                l.Contains("recording=rec-legacy-bg-gap") &&
                l.Contains("added=3"));

            string path = Path.Combine(
                Path.GetTempPath(),
                "parsek-legacy-bg-gap-" + Guid.NewGuid().ToString("N") + ".prec");
            try
            {
                RecordingSidecarStore.WriteTrajectorySidecar(path, merged, sidecarEpoch: 11);
                TrajectorySidecarProbe probe;
                Assert.True(RecordingSidecarStore.TryProbeTrajectorySidecar(path, out probe));

                var restored = new Recording { RecordingId = merged.RecordingId };
                RecordingSidecarStore.DeserializeTrajectorySidecar(path, probe, restored);

                Assert.Equal(5, restored.TrackSections.Count);
                Assert.Equal(3, restored.TrackSections.Count(s =>
                    s.referenceFrame == ReferenceFrame.OrbitalCheckpoint));
                Assert.Equal(3, restored.OrbitSegments.Count);
                Assert.Equal(resumedLoaded.startUT, restored.OrbitSegments[2].endUT);
                Assert.DoesNotContain(restored.TrackSections, s =>
                    s.referenceFrame == ReferenceFrame.OrbitalCheckpoint &&
                    s.startUT < resumedLoaded.startUT &&
                    s.endUT > resumedLoaded.startUT);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void MergeTree_PreservesReseededPredictedTailWhenSectionEndUTExtendsPastLastRecordedPoint()
        {
            // Repro of the "ghost freezes at flat-point pair past end of recording" bug.
            // The recorder commonly extends the last TrackSection.endUT past the UT of its
            // last frame (post-recording settle tail). The finalizer's
            // TryReseedFirstPredictedTailSegmentFromRecordedAnchor then moves the first
            // predicted segment's startUT back to that last-frame UT. Before the fix the
            // merger floor was maxTrackSectionEndUT and silently dropped the reseeded
            // segment because its startUT < that floor. The merger now anchors the floor
            // on the resolved payload it is about to write to target — predictedTailFloor
            // = max(rebuiltPoints.Last().ut, rebuiltOrbitSegments.Last().endUT), falling
            // back to sectionEndUT only when both rebuilds are empty (defensively
            // unreachable given the upstream HasCompleteTrackSectionPayloadForFlatSync
            // gate). That bound is exactly the playback hand-off boundary
            // (GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment reads
            // Points[Points.Count - 1].ut after the merger writes target.Points), so a
            // predicted segment whose startUT meets the floor is a legitimate finalizer
            // suffix. In this test the section's last frame UT is 156.43 < section.endUT
            // 158.47, so rebuiltPoints.Last().ut = 156.43 (the anchor) and the reseeded
            // segment at startUT=156.43 is preserved.
            const double anchorPointUT = 156.43;
            const double sectionEndUT = 158.47; // 2.04 s settle tail past anchor frame
            const double secondPredictedStartUT = 1382.97;
            const double terminalUT = 1740.44;

            // Build a section with extra interior frames so rebuilt-from-sections produces
            // more points than the source flat Points list. That forces the merger to
            // route through TrySyncFlatTrajectoryPreservingPredictedOrbitTail rather than
            // the "preserved-flat-copy" fallback — same path as the real-world repro.
            var section = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = sectionEndUT,
                source = TrackSectionSource.Active,
                sampleRateHz = 10f,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0, latitude = -0.02, longitude = -74.5, altitude = 65000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 120.0, latitude = -0.018, longitude = -74.4, altitude = 68000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 140.0, latitude = -0.014, longitude = -74.3, altitude = 70500.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    // Last actual recorded frame — the anchor. section.endUT extends past
                    // this UT by the recorder's settle tail (158.47 - 156.43 = 2.04 s).
                    new TrajectoryPoint
                    {
                        ut = anchorPointUT, latitude = -0.01, longitude = -74.2, altitude = 72000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    }
                },
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };

            var rec = MakeRecording(
                "rec-reseeded-anchor-tail",
                "Kerbal X Probe",
                new List<TrackSection> { section });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            // Source Points list is coarser than section.frames and ends at the last
            // recorded sample (the anchor at 156.43, NOT the trailing section.endUT).
            rec.Points = new List<TrajectoryPoint>
            {
                section.frames[0],
                section.frames[section.frames.Count - 1]
            };
            rec.OrbitSegments = new List<OrbitSegment>
            {
                // Reseeded predicted segment: startUT == anchor frame UT (NOT section.endUT).
                MakeOrbitSegment(anchorPointUT, secondPredictedStartUT, isPredicted: true),
                MakeOrbitSegment(secondPredictedStartUT, terminalUT, isPredicted: true)
            };
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.ExplicitEndUT = terminalUT;

            var tree = MakeTree("Reseeded Anchor Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-reseeded-anchor-tail"];

            // Both predicted segments survive: the reseeded one anchored at the last
            // recorded point UT plus the late extrapolated tail.
            Assert.Equal(2, merged.OrbitSegments.Count);
            Assert.All(merged.OrbitSegments, seg => Assert.True(seg.isPredicted));
            Assert.Equal(anchorPointUT, merged.OrbitSegments[0].startUT);
            Assert.Equal(terminalUT, merged.OrbitSegments[merged.OrbitSegments.Count - 1].endUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-reseeded-anchor-tail'") &&
                l.Contains("flatSync=track-sections-preserved-predicted-orbit-tail:2"));
        }

        [Fact]
        public void MergeTree_PreservesPredictedTailWhenLastPointAlignsWithSectionEndUT()
        {
            // Edge case: no settle tail. section.endUT == last frame UT, so rebuiltPoints.
            // Last().ut == sectionEndUT and the resolved-payload floor collapses to the
            // same value as the old maxTrackSectionEndUT floor. To exercise the
            // TrySyncFlatTrajectoryPreservingPredictedOrbitTail helper (not the
            // preserved-flat-copy fallback) the source.Points list must be COARSER than
            // section.frames — otherwise FlatTrajectoryExtendsTrackSectionPayload returns
            // true and the merger short-circuits before reaching the helper. The
            // no-settle-tail invariant lives on the SECTION side (last frame UT ==
            // sectionEndUT); source.Points is allowed to drop interior samples.
            const double sectionStartUT = 42.500000000001044;
            const double sectionEndUT = 91.426190490723116;
            const double terminalUT = 767.36510226897826;

            var section = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = sectionStartUT,
                endUT = sectionEndUT,
                source = TrackSectionSource.Active,
                sampleRateHz = 10f,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = sectionStartUT, latitude = -0.09, longitude = -74.97, altitude = 2287.47,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 60.0, latitude = -0.07, longitude = -74.7, altitude = 12000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 75.0, latitude = -0.05, longitude = -74.4, altitude = 18500.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    // Last frame UT == section.endUT — no settle tail.
                    new TrajectoryPoint
                    {
                        ut = sectionEndUT, latitude = -0.03, longitude = -74.10, altitude = 25000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    }
                },
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };

            var rec = MakeRecording(
                "rec-no-settle-tail",
                "Kerbal X Probe",
                new List<TrackSection> { section });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            // source.Points coarser than section.frames so
            // FlatTrajectoryExtendsTrackSectionPayload returns false and the merger
            // routes through TrySyncFlatTrajectoryPreservingPredictedOrbitTail.
            // Crucially, source.Points still ends at section.endUT — the resolved-payload
            // floor comes from rebuiltPoints anyway, but this keeps the source surface
            // consistent with the no-settle-tail invariant the test is pinning.
            rec.Points = new List<TrajectoryPoint>
            {
                section.frames[0],
                section.frames[section.frames.Count - 1]
            };
            rec.OrbitSegments = new List<OrbitSegment>
            {
                MakeOrbitSegment(sectionEndUT, 400.0, isPredicted: true),
                MakeOrbitSegment(400.0, terminalUT, isPredicted: true)
            };
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.ExplicitEndUT = terminalUT;

            var tree = MakeTree("No Settle Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-no-settle-tail"];

            Assert.Equal(2, merged.OrbitSegments.Count);
            Assert.All(merged.OrbitSegments, seg => Assert.True(seg.isPredicted));
            Assert.Equal(sectionEndUT, merged.OrbitSegments[0].startUT);
            Assert.Equal(terminalUT, merged.OrbitSegments[merged.OrbitSegments.Count - 1].endUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-no-settle-tail'") &&
                l.Contains("flatSync=track-sections-preserved-predicted-orbit-tail:2"));
        }

        [Fact]
        public void MergeTree_RejectsPredictedSegmentAnchoredBelowResolvedPayloadWhenSourcePointsAreTruncated()
        {
            // P2 follow-up: the floor must come from the resolved payload (rebuilt from
            // target.TrackSections), NOT from source.Points. If source.Points is stale or
            // truncated, the playback hand-off bound is still the END of what's being
            // written to target.Points. A predicted segment anchored before that bound
            // would propagate stale orbital state past the resolved payload end at
            // playback time. Construct the scenario: target.TrackSections cover [100, 200]
            // with a final frame UT of 200, but source.Points has been truncated to a last
            // sample at UT=150. A predicted segment at startUT=150 must be REJECTED
            // because the resolved payload extends to UT=200.
            const double sectionStartUT = 100.0;
            const double sectionEndUT = 200.0;
            const double truncatedSourcePointUT = 150.0;

            // Section with many interior frames so rebuiltPoints.Count > source.Points.Count
            // and FlatTrajectoryExtendsTrackSectionPayload returns false (forcing the
            // merger through TrySyncFlatTrajectoryPreservingPredictedOrbitTail).
            var section = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = sectionStartUT,
                endUT = sectionEndUT,
                source = TrackSectionSource.Active,
                sampleRateHz = 10f,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0, latitude = 0.0, longitude = 0.0, altitude = 70000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 120.0, latitude = 0.005, longitude = 0.01, altitude = 71000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 150.0, latitude = 0.01, longitude = 0.02, altitude = 72500.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 180.0, latitude = 0.015, longitude = 0.03, altitude = 74000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = sectionEndUT, latitude = 0.02, longitude = 0.04, altitude = 75000.0,
                        bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    }
                },
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };

            var rec = MakeRecording(
                "rec-truncated-source-points",
                "Kerbal X",
                new List<TrackSection> { section });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            // Source Points truncated to the UT=150 frame (e.g. an earlier optimizer pass
            // dropped the post-150 samples) while the section still owns the full payload
            // through UT=200.
            rec.Points = new List<TrajectoryPoint>
            {
                section.frames[0],
                section.frames[2]
            };
            // Predicted segment anchored at the stale source.Points.Last().ut. Under the
            // P2-buggy min(source.Points.Last().ut, sectionEndUT) floor this would be
            // accepted (150 >= 150) and propagate stale orbital state past UT=200. Under
            // the correct max(rebuiltLastPointUT, rebuiltLastOrbitEndUT) floor this is
            // rejected (150 < 200).
            rec.OrbitSegments = new List<OrbitSegment>
            {
                MakeOrbitSegment(truncatedSourcePointUT, 400.0, isPredicted: true)
            };

            var tree = MakeTree("Truncated Source Points", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-truncated-source-points"];

            // The predicted suffix must be rejected — its startUT (150) is below the
            // resolved payload end (200). The merger falls through to the plain
            // track-sections rebuild path.
            Assert.Empty(merged.OrbitSegments);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("recording='rec-truncated-source-points'") &&
                l.Contains("flatSync=track-sections-preserved-predicted-orbit-tail"));
            Assert.Contains(logLines, l =>
                l.Contains("recording='rec-truncated-source-points'") &&
                l.Contains("flatSync=track-sections"));
        }

        [Theory]
        [InlineData("non-predicted")]
        [InlineData("non-monotonic")]
        [InlineData("starts-before-section-end")]
        public void MergeTree_RejectsUnsafePredictedOrbitTailWhenFlatPointsAreStale(
            string unsafeShape)
        {
            const double sectionEndUT = 200.0;
            var section = MakeSection(
                100.0,
                sectionEndUT,
                TrackSectionSource.Active,
                lat: -0.02,
                lon: -74.5,
                alt: 65000.0,
                endLat: -0.01,
                endLon: -74.2,
                endAlt: 72000.0);
            var rec = MakeRecording(
                "rec-unsafe-orbit-tail-" + unsafeShape,
                "Kerbal X",
                new List<TrackSection> { section });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            rec.Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 999.0,
                    latitude = 9.0,
                    longitude = 9.0,
                    altitude = 9.0,
                    bodyName = "Kerbin",
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                }
            };

            if (unsafeShape == "non-predicted")
            {
                rec.OrbitSegments = new List<OrbitSegment>
                {
                    MakeOrbitSegment(210.0, 300.0, isPredicted: true),
                    MakeOrbitSegment(300.0, 400.0, isPredicted: false)
                };
            }
            else if (unsafeShape == "non-monotonic")
            {
                rec.OrbitSegments = new List<OrbitSegment>
                {
                    MakeOrbitSegment(220.0, 300.0, isPredicted: true),
                    MakeOrbitSegment(210.0, 400.0, isPredicted: true)
                };
            }
            else
            {
                rec.OrbitSegments = new List<OrbitSegment>
                {
                    MakeOrbitSegment(199.0, 400.0, isPredicted: true)
                };
            }

            var tree = MakeTree("Unsafe Orbit Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result[rec.RecordingId];

            Assert.Equal(2, merged.Points.Count);
            Assert.Empty(merged.OrbitSegments);
            Assert.True(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(merged));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("recording='" + rec.RecordingId + "'") &&
                l.Contains("flatSync=track-sections-preserved-predicted-orbit-tail"));
            Assert.Contains(logLines, l =>
                l.Contains("recording='" + rec.RecordingId + "'") &&
                l.Contains("flatSync=track-sections"));
        }

        [Fact]
        public void MergeTree_NonMonotonicFlatTail_RebuildsFromTrackSectionsInsteadOfPreservingBadCopy()
        {
            var section = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 0.0,
                endUT = 20.0,
                source = TrackSectionSource.Background,
                sampleRateHz = 10f,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 0.0,
                        latitude = 0.0,
                        longitude = 0.0,
                        altitude = 100.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 10.0,
                        latitude = 0.1,
                        longitude = 0.1,
                        altitude = 110.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 20.0,
                        latitude = 0.2,
                        longitude = 0.2,
                        altitude = 120.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    }
                },
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };

            var rec = MakeRecording("rec-bad-tail", "Bad Tail Vessel", new List<TrackSection> { section });
            rec.Points = new List<TrajectoryPoint>(section.frames);
            rec.Points.AddRange(section.frames);

            var tree = MakeTree("Bad Tail", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-bad-tail"];

            Assert.Equal(new[] { 0.0, 10.0, 20.0 }, merged.Points.Select(p => p.ut).ToArray());
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-bad-tail'") &&
                l.Contains("flatSync=track-sections"));
        }

        #endregion

        #region Log assertions — overlap count

        [Fact]
        public void MergeTree_LogsOverlapCount()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(50, 150, TrackSectionSource.Background)
            };
            var rec = MakeRecording("rec-log", "Logger Vessel", sections);
            var tree = MakeTree("Log Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") && l.Contains("overlapsResolved="));
        }

        #endregion

        #region Log assertions — source distribution

        [Fact]
        public void MergeTree_LogsSourceDistribution()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(100, 200, TrackSectionSource.Background),
                MakeSection(200, 300, TrackSectionSource.Checkpoint)
            };
            var rec = MakeRecording("rec-dist", "Dist Vessel", sections);
            var tree = MakeTree("Distribution Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("active=1") &&
                l.Contains("background=1") &&
                l.Contains("checkpoint=1"));
        }

        #endregion

        #region Log assertions — discontinuity warning

        [Fact]
        public void MergeTree_DiscontiniutyAbove1m_LogsWarning()
        {
            // Two adjacent sections with a 500m altitude gap
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active,
                    lat: 0, lon: 0, alt: 70000,
                    endLat: 0, endLon: 0, endAlt: 70000),
                MakeSection(100, 200, TrackSectionSource.Background,
                    lat: 0, lon: 0, alt: 70500)
            };
            var rec = MakeRecording("rec-disc", "Disc Vessel", sections);
            var tree = MakeTree("Disc Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("prevRef=") && l.Contains("nextRef=") &&
                l.Contains("prevSrc=") && l.Contains("nextSrc="));
        }

        [Fact]
        public void MergeTree_CrossReferenceFrameBoundary_NoDiscontinuityWarning()
        {
            // ABSOLUTE→RELATIVE boundary with large coordinate difference.
            // Should NOT produce a warning because cross-frame comparisons are skipped (#283).
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active,
                    lat: -0.0972, lon: -74.5575, alt: 70000,
                    referenceFrame: ReferenceFrame.Absolute),
                MakeSection(100, 200, TrackSectionSource.Active,
                    lat: 999.0, lon: 999.0, alt: 999.0,
                    referenceFrame: ReferenceFrame.Relative)
            };
            var rec = MakeRecording("rec-xref", "CrossRef Vessel", sections);
            var tree = MakeTree("CrossRef Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity="));
        }

        #endregion

        #region Log assertions — no discontinuity warning for small gap

        [Fact]
        public void MergeTree_SmallDiscontinuity_NoWarning()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active,
                    lat: 0, lon: 0, alt: 70000,
                    endLat: 0, endLon: 0, endAlt: 70000),
                MakeSection(100, 200, TrackSectionSource.Background,
                    lat: 0, lon: 0, alt: 70000.5) // 0.5m gap — below threshold
            };
            var rec = MakeRecording("rec-small", "Small Gap", sections);
            var tree = MakeTree("Small Gap Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity="));
        }

        #endregion

        #region #449 — boundary discontinuity classification

        /// <summary>
        /// Builds a TrackSection with a single in-section frame at <paramref name="ut"/>
        /// carrying a velocity. Used by the #449 classifier tests so we can drive
        /// dt and expectedFromVel deterministically.
        /// </summary>
        private static TrackSection MakeSectionWithFrame(
            double ut, double lat, double lon, double alt, Vector3 velocity,
            string bodyName = "Kerbin",
            ReferenceFrame referenceFrame = ReferenceFrame.Absolute,
            TrackSectionSource source = TrackSectionSource.Active)
        {
            var frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = ut,
                    latitude = lat, longitude = lon, altitude = alt,
                    bodyName = bodyName,
                    rotation = Quaternion.identity,
                    velocity = velocity
                }
            };
            return new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = referenceFrame,
                startUT = ut,
                endUT = ut,
                source = source,
                sampleRateHz = 10f,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };
        }

        private static TrajectoryPoint MakePoint(
            double ut, double lat, double lon, double alt, string bodyName = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = lat,
                longitude = lon,
                altitude = alt,
                bodyName = bodyName,
                rotation = Quaternion.identity,
                velocity = Vector3.zero
            };
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_NoPrev_TaggedNoPrev()
        {
            var next = MakeSectionWithFrame(100, 0, 0, 70000, Vector3.zero);
            SessionMerger.ClassifyBoundaryDiscontinuity(
                default(TrackSection), next, hasPrev: false, discMeters: 50f,
                out double dt, out double expected, out string cause);
            Assert.Equal(0.0, dt);
            Assert.Equal(0.0, expected);
            Assert.Equal("no-prev", cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_ZeroDt_TaggedFrameMismatch()
        {
            // Same UT on both sides — interpolation/source-frame bug, not motion.
            var prev = MakeSectionWithFrame(100, 0, 0, 70000, new Vector3(130, 0, 0));
            var next = MakeSectionWithFrame(100, 0, 0, 70050, new Vector3(130, 0, 0));
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 50f,
                out double dt, out double expected, out string cause);
            Assert.Equal(0.0, dt);
            Assert.Equal("frame-mismatch", cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_OneTickAtSpeed_TaggedAdjacentSamples()
        {
            // Steam play test 2026-12-07: a debris Relative -> Absolute seam one physics tick
            // (0.02 s) apart at ~1000 m/s measured 20.07 m, ratio 1.00. That is two adjacent
            // samples of a moving vessel, not a frame bug.
            var prev = MakeSectionWithFrame(100.00, 0, 0, 70000, new Vector3(1003.5f, 0, 0));
            var next = MakeSectionWithFrame(100.02, 0, 0, 70020, new Vector3(1003.5f, 0, 0));
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 20.07f,
                out double dt, out double expected, out string cause);
            Assert.InRange(dt, 0.0199, 0.0201);
            Assert.InRange(expected, 20.0, 20.1);
            Assert.Equal("adjacent-samples", cause);
            Assert.True(SessionMerger.IsDesignedBoundaryDiscontinuityCause(cause));
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_OneTickJumpPastVelocity_StillFrameMismatch()
        {
            // Same tick, same speed, but a jump 3x what the velocity explains: a frame bug.
            var prev = MakeSectionWithFrame(100.00, 0, 0, 70000, new Vector3(1000f, 0, 0));
            var next = MakeSectionWithFrame(100.02, 0, 0, 70060, new Vector3(1000f, 0, 0));
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 60f,
                out double _, out double _, out string cause);
            Assert.Equal("frame-mismatch", cause);
            Assert.False(SessionMerger.IsDesignedBoundaryDiscontinuityCause(cause));
        }

        [Theory]
        [InlineData(25.9f, "adjacent-samples")]   // bound is 1.25 x 20 + 1 = 26 m
        [InlineData(26.5f, "frame-mismatch")]     // just past it
        public void ClassifyBoundaryDiscontinuity_AdjacentSamplesBound(float disc, string expectedCause)
        {
            var prev = MakeSectionWithFrame(100.00, 0, 0, 70000, new Vector3(1000f, 0, 0));
            var next = MakeSectionWithFrame(100.02, 0, 0, 70020, new Vector3(1000f, 0, 0));
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: disc,
                out double _, out double _, out string cause);
            Assert.Equal(expectedCause, cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_GapMatchesVelocity_TaggedUnrecordedGap()
        {
            // #449 reproducer: ~1s of unrecorded vessel motion at ~130 m/s after a
            // quickload-resume produces a ~130 m boundary gap. Should be classified
            // as unrecorded-gap, not as a sample-skip bug.
            var prev = MakeSectionWithFrame(4003.9, 0, 0, 70000, new Vector3(130, 0, 0));
            var next = MakeSectionWithFrame(4004.92, 0, 0.001183, 70000, Vector3.zero);
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 132.82f,
                out double dt, out double expected, out string cause);
            Assert.InRange(dt, 1.01, 1.03);
            Assert.InRange(expected, 130.0, 135.0);
            Assert.Equal("unrecorded-gap", cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_SmallGapLargeJump_TaggedSampleSkip()
        {
            // Tight time gap, but the position jumps far beyond what velocity could
            // explain — points at a dropped-sample / drift bug or src-tag mismatch.
            var prev = MakeSectionWithFrame(100, 0, 0, 70000, new Vector3(10, 0, 0));
            var next = MakeSectionWithFrame(100.5, 0, 0, 70000, Vector3.zero);
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 500f,
                out double dt, out double expected, out string cause);
            Assert.InRange(dt, 0.4, 0.6);
            Assert.InRange(expected, 4.0, 6.0);
            Assert.Equal("sample-skip", cause);
        }

        // The owner's Steam session of 2026-12-09 (todo EVA-HANDOFF-BOUNDARY-JUMP): "Mun 8 - CL"
        // at about 9946 km over Kerbin, Jeb's EVA at UT 3207212.9. These are the ship's
        // recorded samples (6e60d9b7...prec.txt): world velocity 328 m/s, body-fixed motion
        // 2753.8 m/s on every pair, in the Active section and across the Background seam.
        private static TrajectoryPoint HighOrbitShipPoint(double ut, double lat, double lon, double alt)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt,
                bodyName = "Kerbin",
                rotation = Quaternion.identity,
                velocity = new Vector3(143.84f, -6.78f, -294.76f)
            };
        }

        private static TrackSection HighOrbitSection(
            TrackSectionSource source, ReferenceFrame frame, params TrajectoryPoint[] points)
        {
            return new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = frame,
                startUT = points[0].ut,
                endUT = points[points.Length - 1].ut,
                source = source,
                sampleRateHz = 50f,
                frames = new List<TrajectoryPoint>(points),
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };
        }

        private static (TrackSection prev, TrackSection next) HighOrbitShipEvaSeam()
        {
            var prev = HighOrbitSection(TrackSectionSource.Active, ReferenceFrame.Absolute,
                HighOrbitShipPoint(3207212.8781711673, -1.6803712187432684, 85.3326062927888, 9946412.9011409562),
                HighOrbitShipPoint(3207212.8981711674, -1.6803721749726861, 85.332307047079212, 9946411.5397397466));
            var next = HighOrbitSection(TrackSectionSource.Background, ReferenceFrame.Absolute,
                HighOrbitShipPoint(3207212.9381711674, -1.6803740846488713, 85.331708556722973, 9946408.8168650344),
                HighOrbitShipPoint(3207213.1581711674, -1.6803846, 85.3284169, 9946393.8));
            return (prev, next);
        }

        [Fact]
        public void TryEstimateBodyFixedSpeed_HighOrbitShip_ReadsTheBodyFixedMotion()
        {
            var (prev, next) = HighOrbitShipEvaSeam();
            Assert.True(SessionMerger.TryEstimateBodyFixedSpeed(prev, next, out double speed));
            Assert.InRange(speed, 2745.0, 2760.0);
        }

        [Fact]
        public void TryEstimateBodyFixedSpeed_DuplicateUtPrevFallsBackToNextHead()
        {
            // Jeb's Relative section ends on two body-fixed samples at one UT: no speed there,
            // so the Active section's first two samples answer.
            var relPrev = HighOrbitSection(TrackSectionSource.Background, ReferenceFrame.Relative,
                HighOrbitShipPoint(3207212.8981711674, -0.0372690, 0.0442954, -0.75),
                HighOrbitShipPoint(3207212.8981711674, -0.0372700, 0.0442950, -0.75));
            relPrev.bodyFixedFrames = new List<TrajectoryPoint>
            {
                HighOrbitShipPoint(3207212.8981711674, -1.6803671073630821, 85.332271092355569, 9946412.9428161178),
                HighOrbitShipPoint(3207212.8981711674, -1.6803680640173173, 85.332305960632937, 9946411.58137415)
            };
            var (_, next) = HighOrbitShipEvaSeam();
            Assert.True(SessionMerger.TryEstimateBodyFixedSpeed(relPrev, next, out double speed));
            Assert.InRange(speed, 2745.0, 2760.0);
        }

        [Fact]
        public void TryEstimateBodyFixedSpeed_SingleSamplesOrWideGap_False()
        {
            var a = MakeSectionWithFrame(100.0, 0, 0, 70000, Vector3.zero);
            var b = MakeSectionWithFrame(100.5, 0, 0.001, 70000, Vector3.zero);
            Assert.False(SessionMerger.TryEstimateBodyFixedSpeed(a, b, out double speed));
            Assert.True(double.IsNaN(speed));

            var wide = HighOrbitSection(TrackSectionSource.Active, ReferenceFrame.Absolute,
                HighOrbitShipPoint(100.0, 0, 0, 70000), HighOrbitShipPoint(102.0, 0, 0.01, 70000));
            Assert.False(SessionMerger.TryEstimateBodyFixedSpeed(wide, a, out _));

            var checkpoint = wide;
            checkpoint.referenceFrame = ReferenceFrame.OrbitalCheckpoint;
            Assert.False(SessionMerger.TryEstimateBodyFixedSpeed(checkpoint, a, out _));
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_HighOrbitEvaSeam_BodyFixedSpeedExplainsTheStep()
        {
            var (prev, next) = HighOrbitShipEvaSeam();
            // Velocity alone: 328 m/s x 0.04 s = 13 m against a 110 m step, the owner's Warn.
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 110.15f,
                out double _, out double oldExpected, out string oldCause);
            Assert.InRange(oldExpected, 13.0, 13.3);
            Assert.Equal("frame-mismatch", oldCause);

            Assert.True(SessionMerger.TryEstimateBodyFixedSpeed(prev, next, out double speed));
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 110.15f,
                looksLikeSaveLoadTeleport: false, bodyFixedSpeedMps: speed,
                out double dt, out double expected, out string cause);
            Assert.InRange(dt, 0.0399, 0.0401);
            Assert.InRange(expected, 109.8, 110.4);
            Assert.Equal("adjacent-samples", cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_BodyFixedSpeedStillCatchesARealJump()
        {
            var (prev, next) = HighOrbitShipEvaSeam();
            Assert.True(SessionMerger.TryEstimateBodyFixedSpeed(prev, next, out double speed));
            // A 400 m step in 0.04 s is past 1.25 x 110 m + 1 m even at the body-fixed speed.
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 400f,
                looksLikeSaveLoadTeleport: false, bodyFixedSpeedMps: speed,
                out double _, out double _, out string cause);
            Assert.Equal("frame-mismatch", cause);
            // A slower body-fixed reading never lowers the velocity bound.
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 15f,
                looksLikeSaveLoadTeleport: false, bodyFixedSpeedMps: 1.0,
                out double _, out double expected, out string slowCause);
            Assert.InRange(expected, 13.0, 13.3);
            Assert.Equal("adjacent-samples", slowCause);
        }

        [Fact]
        public void MergeTree_AnchorLocalSeam_IgnoresTheBodyFixedSpeed()
        {
            // Same anchor, 0.5 ms apart: the jump is measured in anchor-local metres, so the
            // ground-track speed (2753 m/s) is not read for it.
            TrajectoryPoint Local(double ut, double x) => new TrajectoryPoint
            {
                ut = ut, latitude = x, longitude = 0, altitude = 0, bodyName = "Kerbin",
                rotation = Quaternion.identity, velocity = new Vector3(328f, 0, 0)
            };
            var prev = HighOrbitSection(TrackSectionSource.Background, ReferenceFrame.Relative,
                Local(3207212.8781711673, 0.0), Local(3207212.8981711674, 0.5));
            prev.anchorRecordingId = "anchor-ship";
            prev.bodyFixedFrames = new List<TrajectoryPoint>
            {
                HighOrbitShipPoint(3207212.8781711673, -1.6803712187432684, 85.3326062927888, 9946412.9011409562),
                HighOrbitShipPoint(3207212.8981711674, -1.6803721749726861, 85.332307047079212, 9946411.5397397466)
            };
            var next = HighOrbitSection(TrackSectionSource.Active, ReferenceFrame.Relative,
                Local(3207212.8986711674, 60.5), Local(3207212.9186711674, 61.0));
            next.anchorRecordingId = "anchor-ship";
            next.bodyFixedFrames = new List<TrajectoryPoint>
            {
                HighOrbitShipPoint(3207212.8986711674, -1.6803722, 85.3322996, 9946411.5),
                HighOrbitShipPoint(3207212.9186711674, -1.6803731, 85.3320003, 9946410.2)
            };
            var rec = MakeRecording("rec-anchor-local", "Jebediah Kerman",
                new List<TrackSection> { prev, next });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            SessionMerger.MergeTree(MakeTree("Anchor local seam", rec));

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") && l.Contains("MergeTree: boundary discontinuity=60.")
                && l.Contains("bodyFixedSpeed=n/a") && l.Contains("cause=frame-mismatch"));
        }

        [Fact]
        public void TryEstimateBodyFixedSpeed_WrapsLongitudeAcrossTheAntimeridian()
        {
            var a = HighOrbitSection(TrackSectionSource.Active, ReferenceFrame.Absolute,
                HighOrbitShipPoint(100.00, 0, 179.999, 100000),
                HighOrbitShipPoint(100.02, 0, -179.999, 100000));
            Assert.True(SessionMerger.TryEstimateBodyFixedSpeed(a, default(TrackSection), out double speed));
            // 0.002 deg at 700 km radius is about 24 m in 0.02 s, not a lap of the planet.
            Assert.InRange(speed, 1000.0, 1500.0);
        }

        [Fact]
        public void MergeTree_HighOrbitEvaSeam_LogsInfoNotWarn()
        {
            var (prev, next) = HighOrbitShipEvaSeam();
            var rec = MakeRecording("rec-high-orbit-eva", "Mun 8 - CL",
                new List<TrackSection> { prev, next });
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            SessionMerger.MergeTree(MakeTree("High orbit EVA", rec));

            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") && l.Contains("MergeTree: boundary discontinuity"));
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") && l.Contains("[Merger]")
                && l.Contains("MergeTree: boundary discontinuity=110.")
                && l.Contains("bodyFixedSpeed=275")
                && l.Contains("cause=adjacent-samples"));
        }

        [Fact]
        public void LooksLikeSaveLoadTeleportBoundary_OverlappingActiveSections_ReturnsTrue()
        {
            var trimmedFutureTail = MakeSection(
                100.0, 110.0, TrackSectionSource.Active,
                alt: 70000.0, endAlt: 70000.0);
            var resumedOverlap = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 105.0,
                endUT = 120.0,
                source = TrackSectionSource.Active,
                sampleRateHz = 10f,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 105.0,
                        altitude = 70005.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 110.5,
                        altitude = 70500.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 120.0,
                        altitude = 70510.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    }
                },
                checkpoints = new List<OrbitSegment>()
            };
            var mergedHead = MakeSection(
                110.0, 120.0, TrackSectionSource.Active,
                alt: 70500.0, endAlt: 70510.0);

            Assert.True(SessionMerger.LooksLikeSaveLoadTeleportBoundary(
                new List<TrackSection> { trimmedFutureTail, resumedOverlap },
                trimmedFutureTail,
                mergedHead));
        }

        [Fact]
        public void LooksLikeSaveLoadTeleportBoundary_RunwaySurfaceToAtmoBoundary_ReturnsFalse()
        {
            var runwaySurface = MakeSection(
                100.0, 107.0, TrackSectionSource.Active,
                alt: 70.0, endAlt: 70.0);
            runwaySurface.environment = SegmentEnvironment.SurfaceStationary;

            var takeoffAtmo = MakeSection(
                107.0, 130.0, TrackSectionSource.Active,
                alt: 70.0, endAlt: 1200.0);
            takeoffAtmo.environment = SegmentEnvironment.Atmospheric;

            Assert.False(SessionMerger.LooksLikeSaveLoadTeleportBoundary(
                new List<TrackSection> { runwaySurface, takeoffAtmo },
                runwaySurface,
                takeoffAtmo));
        }

        [Fact]
        public void MergeTree_DiscontinuityWarning_OverlapSeam_TaggedSaveLoadTeleport()
        {
            var futureTail = MakeSection(
                100.0, 110.0, TrackSectionSource.Active,
                alt: 70000.0, endAlt: 70000.0);
            futureTail.frames[futureTail.frames.Count - 1] = new TrajectoryPoint
            {
                ut = 110.0,
                altitude = 70000.0,
                bodyName = "Kerbin",
                rotation = Quaternion.identity,
                velocity = new Vector3(10f, 0f, 0f)
            };

            var resumed = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 105.0,
                endUT = 120.0,
                source = TrackSectionSource.Active,
                sampleRateHz = 10f,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 105.0,
                        altitude = 70005.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 110.5,
                        altitude = 70500.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 120.0,
                        altitude = 70510.0,
                        bodyName = "Kerbin",
                        rotation = Quaternion.identity,
                        velocity = Vector3.zero
                    }
                },
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };

            var rec = MakeRecording(
                "rec-486-teleport",
                "Teleport Vessel",
                new List<TrackSection> { futureTail, resumed });
            var tree = MakeTree("486 Teleport", rec);

            SessionMerger.MergeTree(tree);

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("cause=save-load-teleport"));
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_StationaryWithFloor_TaggedUnrecordedGap()
        {
            // Stationary vessel (vMag=0) with a small jump under the 5m floor:
            // the floor swallows pure quantization noise so this stays tagged
            // as unrecorded-gap instead of false-positive sample-skip.
            var prev = MakeSectionWithFrame(100, 0, 0, 70000, Vector3.zero);
            var next = MakeSectionWithFrame(101, 0, 0, 70003, Vector3.zero);
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 3f,
                out double dt, out double expected, out string cause);
            Assert.Equal(0.0, expected);
            Assert.Equal("unrecorded-gap", cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_NaNVelocity_TaggedInvalidData()
        {
            // NaN-component velocity means the boundary data itself is broken. Do not
            // fall through to a normal bucket — emit invalid-data so the WARN stays
            // clearly suspicious instead of looking like a recorder gap.
            var prev = MakeSectionWithFrame(100, 0, 0, 70000,
                new Vector3(float.NaN, 0, 0));
            var next = MakeSectionWithFrame(101, 0, 0, 70050, Vector3.zero);
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 50f,
                out double dt, out double expected, out string cause);
            Assert.InRange(dt, 0.99, 1.01);
            Assert.True(double.IsNaN(expected),
                $"Expected NaN expectedMeters with NaN velocity, got {expected}");
            Assert.Equal("invalid-data", cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_InfinityVelocity_TaggedInvalidData()
        {
            // Infinity-component velocity previously forced any discontinuity into the
            // benign unrecorded-gap bucket because the inferred tolerance became
            // Infinity. That hides corrupted boundary data as "expected motion".
            var prev = MakeSectionWithFrame(100, 0, 0, 70000,
                new Vector3(float.PositiveInfinity, 0, 0));
            var next = MakeSectionWithFrame(101, 0, 0, 70050, Vector3.zero);
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 50f,
                out double dt, out double expected, out string cause);
            Assert.InRange(dt, 0.99, 1.01);
            Assert.True(double.IsNaN(expected),
                $"Expected NaN expectedMeters with +Infinity velocity, got {expected}");
            Assert.Equal("invalid-data", cause);
        }

        [Fact]
        public void ClassifyBoundaryDiscontinuity_NonFiniteUT_TaggedInvalidData()
        {
            var prev = MakeSectionWithFrame(100, 0, 0, 70000, new Vector3(130, 0, 0));
            var next = MakeSectionWithFrame(double.NaN, 0, 0, 70050, Vector3.zero);
            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: 50f,
                out double dt, out double expected, out string cause);
            Assert.True(double.IsNaN(dt),
                $"Expected NaN dt with non-finite next.ut, got {dt}");
            Assert.True(double.IsNaN(expected),
                $"Expected NaN expectedMeters with non-finite UT, got {expected}");
            Assert.Equal("invalid-data", cause);
        }

        [Theory]
        [InlineData("nan")]
        [InlineData("infinity")]
        public void ClassifyBoundaryDiscontinuity_NonFiniteDisc_TaggedInvalidData(
            string nonFiniteDiscKind)
        {
            float discMeters = nonFiniteDiscKind == "nan"
                ? float.NaN
                : float.PositiveInfinity;
            var prev = MakeSectionWithFrame(100, 0, 0, 70000, new Vector3(130, 0, 0));
            var next = MakeSectionWithFrame(101, 0, 0, 70050, Vector3.zero);

            SessionMerger.ClassifyBoundaryDiscontinuity(
                prev, next, hasPrev: true, discMeters: discMeters,
                out double dt, out double expected, out string cause);

            Assert.InRange(dt, 0.99, 1.01);
            Assert.True(double.IsNaN(expected),
                $"Expected NaN expectedMeters with non-finite disc, got {expected}");
            Assert.Equal("invalid-data", cause);
        }

        [Theory]
        [InlineData("unrecorded-gap", true)]
        [InlineData("adjacent-samples", true)]
        [InlineData("sample-skip", false)]
        [InlineData("frame-mismatch", false)]
        [InlineData("save-load-teleport", false)]
        [InlineData("invalid-data", false)]
        [InlineData("prev-no-frames", false)]
        [InlineData(null, false)]
        public void IsDesignedBoundaryDiscontinuityCause_OnlyTheVelocityExplainedCauses(string cause, bool designed)
        {
            Assert.Equal(designed, SessionMerger.IsDesignedBoundaryDiscontinuityCause(cause));
        }

        // Parameterised so a regression that hard-codes a single cause (e.g. always
        // emits "cause=no-prev") fails for the other rows instead of slipping past
        // a substring-only assertion.
        [Theory]
        [InlineData("unrecorded-gap", 100f, 1.0, 110f, "ratio=1.10")]
        [InlineData("sample-skip",     10f, 0.5, 500f, "ratio=100.00")]
        [InlineData("frame-mismatch", 130f, 0.0,  50f, "ratio=inf")]
        public void MergeTree_DiscontinuityWarning_IncludesClassification(
            string expectedCause, float prevVelX, double dtSeconds,
            float altGapMeters, string expectedRatio)
        {
            // Two adjacent Active sections — the WARN should carry dt=,
            // expectedFromVel=, and the exact cause= value matching the scenario.
            // Boundary UT is where prev ends and next starts; prev's last frame is
            // at boundaryUT, next's first frame is at boundaryUT + dtSeconds, so the
            // computed dt between frames equals dtSeconds.
            const double boundaryUT = 1.0;
            var prev = MakeSectionWithFrame(boundaryUT, 0, 0, 70000,
                new Vector3(prevVelX, 0, 0));
            var next = MakeSectionWithFrame(boundaryUT + dtSeconds, 0, 0,
                70000 + altGapMeters, Vector3.zero, source: TrackSectionSource.Active);
            // MakeSectionWithFrame leaves startUT==endUT (zero duration). Widen each
            // so ResolveOverlaps doesn't drop them as zero-duration sections. The
            // sections must be non-overlapping and ordered (prev before next).
            var prevTail = prev;
            prevTail.startUT = 0.0;
            prevTail.endUT = boundaryUT;
            var nextHead = next;
            nextHead.startUT = boundaryUT + dtSeconds;
            nextHead.endUT = boundaryUT + dtSeconds + 1.0;
            // For dt=0 the two sections share the same boundary UT (prev.endUT ==
            // next.startUT == boundaryUT) — adjacent, not overlapping.
            var rec = MakeRecording("rec-449", "Diag Vessel",
                new List<TrackSection> { prevTail, nextHead });
            var tree = MakeTree("449 Test", rec);

            SessionMerger.MergeTree(tree);

            // Strict: substring match for the exact cause= value (not just "cause=").
            // An unrecorded gap is a designed condition (Info); every other cause is a Warn.
            string expectedLevel = expectedCause == "unrecorded-gap" ? "[INFO]" : "[WARN]";
            Assert.Contains(logLines, l =>
                l.Contains(expectedLevel) && l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("dt=") &&
                l.Contains("expectedFromVel=") &&
                l.Contains(expectedRatio) &&
                l.Contains("cause=" + expectedCause));
        }

        [Fact]
        public void MergeTree_DiscontinuityWarning_InvalidData_UsesExactCause()
        {
            const double boundaryUT = 1.0;
            var prev = MakeSectionWithFrame(boundaryUT, 0, 0, 70000,
                new Vector3(float.PositiveInfinity, 0, 0));
            var next = MakeSectionWithFrame(boundaryUT + 1.0, 0, 0, 70050, Vector3.zero);
            var prevTail = prev;
            prevTail.startUT = 0.0;
            prevTail.endUT = boundaryUT;
            var nextHead = next;
            nextHead.startUT = boundaryUT + 1.0;
            nextHead.endUT = boundaryUT + 2.0;
            var rec = MakeRecording("rec-449-invalid", "Diag Vessel",
                new List<TrackSection> { prevTail, nextHead });
            var tree = MakeTree("449 Invalid Data Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("expectedFromVel=NaN") &&
                l.Contains("ratio=NaN") &&
                l.Contains("cause=invalid-data"));
        }

        [Fact]
        public void MergeTree_DiscontinuityWarning_NonFiniteUt_SanitizesLoggedDt()
        {
            const double boundaryUT = 1.0;
            var prev = MakeSectionWithFrame(boundaryUT, 0, 0, 70000,
                new Vector3(130, 0, 0));
            var next = MakeSectionWithFrame(double.NaN, 0, 0, 70050, Vector3.zero);
            var prevTail = prev;
            prevTail.startUT = 0.0;
            prevTail.endUT = boundaryUT;
            var nextHead = next;
            nextHead.startUT = boundaryUT + 1.0;
            nextHead.endUT = boundaryUT + 2.0;
            var rec = MakeRecording("rec-449-nan-ut", "Diag Vessel",
                new List<TrackSection> { prevTail, nextHead });
            var tree = MakeTree("449 Non-Finite UT Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("dt=0.00s") &&
                l.Contains("expectedFromVel=NaN") &&
                l.Contains("ratio=NaN") &&
                l.Contains("cause=invalid-data"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") && l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("dt=NaN"));
        }

        #endregion

        #region #580 — Background to Active unrecorded-gap healing

        [Fact]
        public void MergeTree_BackgroundToActiveUnrecordedGap_InsertsSharedBoundaryPoint()
        {
            // Regresses the largest 2026-04-25 Kerbal X handoff citation:
            // section[1] ut=193985.09, dt=3.36s, discontinuity=4029.13m,
            // expectedFromVel=4128.99m, prevSrc=Background, nextSrc=Active.
            const double boundaryUT = 193985.090668523;
            const double bgTailUT = 193981.75066852474;
            const double activeHeadUT = 193985.11066852298;
            const double bgAlt = 26477.944626131211;
            const double activeAlt = bgAlt - 4029.13013;

            var background = MakeSectionWithFrame(
                bgTailUT, lat: 0, lon: 0, alt: bgAlt,
                velocity: new Vector3(1228.866f, 0f, 0f),
                source: TrackSectionSource.Background);
            background.startUT = 193981.73066852475;
            background.endUT = boundaryUT;

            var active = MakeSectionWithFrame(
                activeHeadUT, lat: 0, lon: 0, alt: activeAlt,
                velocity: Vector3.zero,
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = boundaryUT + 120.0;

            var rec = MakeRecording("rec-580", "Kerbal X",
                new List<TrackSection> { background, active });
            var tree = MakeTree("580 Handoff", rec);

            var mergedById = SessionMerger.MergeTree(tree);

            var merged = mergedById["rec-580"];
            Assert.Equal(2, merged.TrackSections.Count);
            Assert.True(merged.TrackSections[0].frames.Count >= 2);
            Assert.Equal(boundaryUT, merged.TrackSections[0].frames.Last().ut, 6);
            Assert.Equal(boundaryUT, merged.TrackSections[1].frames[0].ut, 6);
            Assert.InRange(merged.TrackSections[1].boundaryDiscontinuityMeters, 0f, 0.01f);
            Assert.Equal(3, merged.Points.Count);
            Assert.Contains(merged.Points, p => Math.Abs(p.ut - boundaryUT) <= 1e-6);

            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") &&
                l.Contains("[Merger]") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("section[1]") &&
                l.Contains("prevSrc=Background") &&
                l.Contains("nextSrc=Active") &&
                l.Contains("cause=unrecorded-gap #580"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("vessel='Kerbal X'") &&
                l.Contains("cause=unrecorded-gap"));
        }

        [Fact]
        public void MergeTree_BackgroundToActiveUnrecordedGap_PreservesValidatedFlatTail()
        {
            const double boundaryUT = 2.0;

            var background = MakeSectionWithFrame(
                0.0, lat: 0, lon: 0, alt: 100.0,
                velocity: new Vector3(50f, 0f, 0f),
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = boundaryUT;

            var active = MakeSectionWithFrame(
                3.0, lat: 0, lon: 0, alt: 250.0,
                velocity: Vector3.zero,
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = 4.0;

            var tailPoint = new TrajectoryPoint
            {
                ut = 5.0,
                latitude = 0,
                longitude = 0,
                altitude = 280.0,
                bodyName = "Kerbin",
                rotation = Quaternion.identity,
                velocity = Vector3.zero
            };

            var rec = MakeRecording("rec-580-tail", "Kerbal X",
                new List<TrackSection> { background, active });
            rec.Points = new List<TrajectoryPoint>
            {
                background.frames[0],
                active.frames[0],
                tailPoint
            };
            var tree = MakeTree("580 Handoff Tail", rec);

            var mergedById = SessionMerger.MergeTree(tree);

            var merged = mergedById["rec-580-tail"];
            Assert.Equal(new[] { 0.0, boundaryUT, 3.0, 5.0 },
                merged.Points.Select(p => p.ut).ToArray());
            Assert.Equal(2, merged.TrackSections[0].frames.Count);
            Assert.Equal(2, merged.TrackSections[1].frames.Count);
            Assert.Single(rec.TrackSections[0].frames);
            Assert.Single(rec.TrackSections[1].frames);
            Assert.Contains(logLines, l =>
                l.Contains("[INFO]") &&
                l.Contains("[Merger]") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("section[1]") &&
                l.Contains("cause=unrecorded-gap #580"));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("recording='rec-580-tail'") &&
                l.Contains("flatSync=healed-track-sections-preserved-flat-tail"));
        }

        [Fact]
        public void MergeTree_BackgroundToActiveSampleSkip_LeavesBoundaryWarningUnhealed()
        {
            const double boundaryUT = 1.0;
            var background = MakeSectionWithFrame(
                boundaryUT, lat: 0, lon: 0, alt: 100.0,
                velocity: new Vector3(1f, 0f, 0f),
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = boundaryUT;

            var active = MakeSectionWithFrame(
                2.0, lat: 0, lon: 0, alt: 1000.0,
                velocity: Vector3.zero,
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = 3.0;

            var rec = MakeRecording("rec-580-sample-skip", "Kerbal X",
                new List<TrackSection> { background, active });
            var tree = MakeTree("580 Sample Skip", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-580-sample-skip"];

            Assert.Single(merged.TrackSections[0].frames);
            Assert.Single(merged.TrackSections[1].frames);
            Assert.Equal(2.0, merged.TrackSections[1].frames[0].ut);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("rec-580-sample-skip"));
            Assert.Contains(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("vessel='Kerbal X'") &&
                l.Contains("prevSrc=Background") &&
                l.Contains("nextSrc=Active") &&
                l.Contains("cause=sample-skip"));
        }

        [Fact]
        public void MergeTree_BackgroundToActiveRelativeAnchorMismatch_SkipsHeal()
        {
            const double boundaryUT = 1.0;
            var background = MakeSectionWithFrame(
                boundaryUT, lat: 0, lon: 0, alt: 0.0,
                velocity: new Vector3(100f, 0f, 0f),
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = boundaryUT;
            background.anchorVesselId = 101;

            var active = MakeSectionWithFrame(
                2.0, lat: 0, lon: 0, alt: 50.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = 3.0;
            active.anchorVesselId = 202;

            var rec = MakeRecording("rec-580-anchor", "Anchor Vessel",
                new List<TrackSection> { background, active });
            var tree = MakeTree("580 Anchor Mismatch", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-580-anchor"];

            Assert.Single(merged.TrackSections[0].frames);
            Assert.Single(merged.TrackSections[1].frames);
            Assert.Equal(2.0, merged.TrackSections[1].frames[0].ut);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("rec-580-anchor"));
            Assert.Equal(0f, merged.TrackSections[1].boundaryDiscontinuityMeters);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("vessel='Anchor Vessel'"));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity skipped") &&
                l.Contains("vessel='Anchor Vessel'") &&
                l.Contains("prevRef=Relative") &&
                l.Contains("nextRef=Relative") &&
                l.Contains("reason=prev-relative-shadow-missing"));
        }

        [Fact]
        public void MergeTree_BackgroundToActiveRelativeAnchorRecordingMismatch_SkipsHeal()
        {
            const double boundaryUT = 1.0;
            var background = MakeSectionWithFrame(
                boundaryUT, lat: 0, lon: 0, alt: 0.0,
                velocity: new Vector3(100f, 0f, 0f),
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = boundaryUT;
            background.anchorRecordingId = "anchor-background";

            var active = MakeSectionWithFrame(
                2.0, lat: 0, lon: 0, alt: 50.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = 3.0;
            active.anchorRecordingId = "anchor-active";

            Assert.Equal(0u, background.anchorVesselId);
            Assert.Equal(0u, active.anchorVesselId);

            var rec = MakeRecording("rec-580-anchor-rec", "Anchor Recording Vessel",
                new List<TrackSection> { background, active });
            var tree = MakeTree("580 Anchor Recording Mismatch", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-580-anchor-rec"];

            Assert.Single(merged.TrackSections[0].frames);
            Assert.Single(merged.TrackSections[1].frames);
            Assert.Equal(2.0, merged.TrackSections[1].frames[0].ut);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("rec-580-anchor-rec"));
            Assert.Equal(0f, merged.TrackSections[1].boundaryDiscontinuityMeters);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("vessel='Anchor Recording Vessel'"));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity skipped") &&
                l.Contains("vessel='Anchor Recording Vessel'") &&
                l.Contains("prevRef=Relative") &&
                l.Contains("nextRef=Relative") &&
                l.Contains("reason=prev-relative-shadow-missing"));
        }

        [Fact]
        public void MergeTree_BackgroundToActiveRelativeWithShadows_DefersHeal()
        {
            const double boundaryUT = 1.0;
            var background = MakeSectionWithFrame(
                boundaryUT, lat: 0, lon: 0, alt: 0.0,
                velocity: new Vector3(100f, 0f, 0f),
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = boundaryUT;
            background.anchorRecordingId = "anchor-rec";
            background.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(boundaryUT, 0.0, 0.0, 100.0)
            };

            var active = MakeSectionWithFrame(
                2.0, lat: 50.0, lon: 0, alt: 0.0,
                velocity: Vector3.zero,
                referenceFrame: ReferenceFrame.Relative,
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = 3.0;
            active.anchorRecordingId = "anchor-rec";
            active.bodyFixedFrames = new List<TrajectoryPoint>
            {
                MakePoint(2.0, 0.0, 0.0, 150.0)
            };

            var rec = MakeRecording("rec-580-relative-shadow", "Relative Shadow Vessel",
                new List<TrackSection> { background, active });
            var tree = MakeTree("580 Relative Shadow", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-580-relative-shadow"];

            Assert.Single(merged.TrackSections[0].frames);
            Assert.Single(merged.TrackSections[1].frames);
            Assert.InRange(merged.TrackSections[1].boundaryDiscontinuityMeters, 49f, 51f);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("rec-580-relative-shadow"));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("skipped unrecorded-gap heal") &&
                l.Contains("recId=rec-580-relative-shadow") &&
                l.Contains("reason=relative-healer-deferred"));
        }

        [Fact]
        public void MergeTree_StalePersistedBoundaryDiscontinuity_RecomputesBeforeHealer()
        {
            const double boundaryUT = 1.0;
            var background = MakeSectionWithFrame(
                boundaryUT, lat: 0, lon: 0, alt: 100.0,
                velocity: new Vector3(100f, 0f, 0f),
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = boundaryUT;

            var active = MakeSectionWithFrame(
                2.0, lat: 0, lon: 0, alt: 100.0,
                velocity: Vector3.zero,
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = 3.0;
            active.boundaryDiscontinuityMeters = 16000000f;

            var rec = MakeRecording("rec-stale-bdisc", "Stale Bdisc",
                new List<TrackSection> { background, active });
            var tree = MakeTree("Stale Bdisc", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-stale-bdisc"];

            Assert.Equal(0f, merged.TrackSections[1].boundaryDiscontinuityMeters);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Merger]") &&
                l.Contains("vessel='Stale Bdisc'") &&
                l.Contains("boundary discontinuity="));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("rec-stale-bdisc"));
        }

        [Fact]
        public void MergeTree_BackgroundToActiveUnrecordedGap_HealsMultipleBoundaries()
        {
            var background1 = MakeSectionWithFrame(
                0.0, lat: 0, lon: 0, alt: 100.0,
                velocity: new Vector3(100f, 0f, 0f),
                source: TrackSectionSource.Background);
            background1.startUT = 0.0;
            background1.endUT = 1.0;

            var active1 = MakeSectionWithFrame(
                2.0, lat: 0, lon: 0, alt: 200.0,
                velocity: Vector3.zero,
                source: TrackSectionSource.Active);
            active1.startUT = 1.0;
            active1.endUT = 3.0;

            var background2 = MakeSectionWithFrame(
                3.0, lat: 0, lon: 0, alt: 200.0,
                velocity: new Vector3(100f, 0f, 0f),
                source: TrackSectionSource.Background);
            background2.startUT = 3.0;
            background2.endUT = 4.0;

            var active2 = MakeSectionWithFrame(
                5.0, lat: 0, lon: 0, alt: 350.0,
                velocity: Vector3.zero,
                source: TrackSectionSource.Active);
            active2.startUT = 4.0;
            active2.endUT = 6.0;

            var rec = MakeRecording("rec-580-multi", "Multi Vessel",
                new List<TrackSection> { background1, active1, background2, active2 });
            var tree = MakeTree("580 Multiple Handoffs", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-580-multi"];

            Assert.Equal(4, merged.TrackSections.Count);
            Assert.Equal(1.0, merged.TrackSections[0].frames.Last().ut);
            Assert.Equal(1.0, merged.TrackSections[1].frames[0].ut);
            Assert.Equal(4.0, merged.TrackSections[2].frames.Last().ut);
            Assert.Equal(4.0, merged.TrackSections[3].frames[0].ut);
            Assert.InRange(merged.TrackSections[1].boundaryDiscontinuityMeters, 0f, 0.01f);
            Assert.InRange(merged.TrackSections[3].boundaryDiscontinuityMeters, 0f, 0.01f);
            Assert.Contains(merged.Points, p => Math.Abs(p.ut - 1.0) <= 1e-6);
            Assert.Contains(merged.Points, p => Math.Abs(p.ut - 4.0) <= 1e-6);
            Assert.Equal(2, logLines.Count(l =>
                l.Contains("[INFO]") &&
                l.Contains("[Merger]") &&
                l.Contains("recId=rec-580-multi") &&
                l.Contains("healed unrecorded-gap") &&
                l.Contains("cause=unrecorded-gap #580")));
        }

        [Fact]
        public void MergeTree_CrossBodyBoundary_SkipsDiscontinuity()
        {
            const double boundaryUT = 1.0;
            var background = MakeSectionWithFrame(
                boundaryUT, lat: 0, lon: 0, alt: 100.0,
                velocity: new Vector3(100f, 0f, 0f),
                bodyName: "Kerbin",
                source: TrackSectionSource.Background);
            background.startUT = 0.0;
            background.endUT = boundaryUT;

            var active = MakeSectionWithFrame(
                2.0, lat: 0, lon: 0, alt: 150.0,
                velocity: Vector3.zero,
                bodyName: "Mun",
                source: TrackSectionSource.Active);
            active.startUT = boundaryUT;
            active.endUT = 3.0;

            var rec = MakeRecording("rec-580-body-mismatch", "Body Mismatch",
                new List<TrackSection> { background, active });
            var tree = MakeTree("580 Body Mismatch", rec);

            var merged = SessionMerger.MergeTree(tree)["rec-580-body-mismatch"];

            Assert.Single(merged.TrackSections[0].frames);
            Assert.Single(merged.TrackSections[1].frames);
            Assert.Equal(0f, merged.TrackSections[1].boundaryDiscontinuityMeters);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[INFO]") &&
                l.Contains("[Merger]") &&
                l.Contains("rec-580-body-mismatch") &&
                l.Contains("healed unrecorded-gap"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") &&
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity=") &&
                l.Contains("vessel='Body Mismatch'"));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") &&
                l.Contains("boundary discontinuity skipped") &&
                l.Contains("vessel='Body Mismatch'") &&
                l.Contains("recId=rec-580-body-mismatch") &&
                l.Contains("reason=body-mismatch"));
        }

        #endregion

        #region ResolveOverlaps — frame trimming

        [Fact]
        public void ResolveOverlaps_FramesTrimmedToResultBoundaries()
        {
            // Background section [0-200] with frames at 0, 25, 50, 75, 100, 125, 150, 175, 200
            var bgFrames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 8; i++)
            {
                bgFrames.Add(new TrajectoryPoint
                {
                    ut = i * 25.0,
                    latitude = 0, longitude = 0, altitude = 70000,
                    bodyName = "Kerbin",
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                });
            }
            var bgSection = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 0,
                endUT = 200,
                source = TrackSectionSource.Background,
                sampleRateHz = 10f,
                frames = bgFrames,
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };

            // Active section [50-150] with frames at 50, 75, 100, 125, 150
            var activeFrames = new List<TrajectoryPoint>();
            for (int i = 2; i <= 6; i++)
            {
                activeFrames.Add(new TrajectoryPoint
                {
                    ut = i * 25.0,
                    latitude = 0, longitude = 0, altitude = 71000,
                    bodyName = "Kerbin",
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero
                });
            }
            var activeSection = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 50,
                endUT = 150,
                source = TrackSectionSource.Active,
                sampleRateHz = 10f,
                frames = activeFrames,
                checkpoints = new List<OrbitSegment>(),
                boundaryDiscontinuityMeters = 0f
            };

            var sections = new List<TrackSection> { bgSection, activeSection };

            var result = SessionMerger.ResolveOverlaps(sections);

            // Expected: Background[0-50] + Active[50-150] + Background[150-200]
            Assert.Equal(3, result.Count);

            // Background [0-50]: frames at 0, 25, 50
            Assert.Equal(TrackSectionSource.Background, result[0].source);
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(50, result[0].endUT);
            Assert.NotNull(result[0].frames);
            Assert.Equal(3, result[0].frames.Count);
            Assert.Equal(0, result[0].frames[0].ut);
            Assert.Equal(50, result[0].frames[result[0].frames.Count - 1].ut);

            // Active [50-150]: all 5 frames preserved
            Assert.Equal(TrackSectionSource.Active, result[1].source);
            Assert.Equal(50, result[1].startUT);
            Assert.Equal(150, result[1].endUT);
            Assert.NotNull(result[1].frames);
            Assert.Equal(5, result[1].frames.Count);
            Assert.Equal(50, result[1].frames[0].ut);
            Assert.Equal(150, result[1].frames[result[1].frames.Count - 1].ut);

            // Background [150-200]: frames at 150, 175, 200
            Assert.Equal(TrackSectionSource.Background, result[2].source);
            Assert.Equal(150, result[2].startUT);
            Assert.Equal(200, result[2].endUT);
            Assert.NotNull(result[2].frames);
            Assert.Equal(3, result[2].frames.Count);
            Assert.Equal(150, result[2].frames[0].ut);
            Assert.Equal(200, result[2].frames[result[2].frames.Count - 1].ut);
        }

        #endregion

        #region ResolveOverlaps — equal priority (same source)

        [Fact]
        public void ResolveOverlaps_SameSourceOverlap_FirstOneWins()
        {
            // Two Active sections overlapping — first one (earlier start) takes precedence
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(50, 150, TrackSectionSource.Active)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            // First Active keeps [0-100], second trimmed to [100-150]
            Assert.Equal(2, result.Count);
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(100, result[0].endUT);
            Assert.Equal(100, result[1].startUT);
            Assert.Equal(150, result[1].endUT);
        }

        #endregion

        #region ResolveOverlaps — complete coverage by higher priority

        [Fact]
        public void ResolveOverlaps_LowerPriorityFullyCovered_Dropped()
        {
            // Checkpoint [0-100] entirely covered by Active [0-100]
            var sections = new List<TrackSection>
            {
                MakeSection(0, 100, TrackSectionSource.Active),
                MakeSection(0, 100, TrackSectionSource.Checkpoint)
            };

            var result = SessionMerger.ResolveOverlaps(sections);

            Assert.Single(result);
            Assert.Equal(TrackSectionSource.Active, result[0].source);
            Assert.Equal(0, result[0].startUT);
            Assert.Equal(100, result[0].endUT);
        }

        #endregion

        #region MergePartEvents — empty inputs

        [Fact]
        public void MergePartEvents_BothEmpty_EmptyOutput()
        {
            var result = SessionMerger.MergePartEvents(
                new List<PartEvent>(), new List<PartEvent>());
            Assert.Empty(result);
        }

        [Fact]
        public void MergePartEvents_OneEmpty_CopiesOther()
        {
            var events = new List<PartEvent>
            {
                MakePartEvent(100, 42, PartEventType.EngineIgnited)
            };
            var result = SessionMerger.MergePartEvents(events, new List<PartEvent>());
            Assert.Single(result);
        }

        #endregion

        #region MergeTree — with overlapping sections in recording

        [Fact]
        public void MergeTree_WithOverlappingSections_ResolvesCorrectly()
        {
            var sections = new List<TrackSection>
            {
                MakeSection(0, 200, TrackSectionSource.Checkpoint),
                MakeSection(50, 150, TrackSectionSource.Background),
                MakeSection(80, 120, TrackSectionSource.Active)
            };
            var rec = MakeRecording("rec-complex", "Complex Vessel", sections);
            var tree = MakeTree("Complex Test", rec);

            var result = SessionMerger.MergeTree(tree);
            var merged = result["rec-complex"];

            // Expected: Checkpoint[0-50] + Background[50-80] + Active[80-120] +
            //           Background[120-150] + Checkpoint[150-200]
            Assert.Equal(5, merged.TrackSections.Count);

            Assert.Equal(TrackSectionSource.Checkpoint, merged.TrackSections[0].source);
            Assert.Equal(0, merged.TrackSections[0].startUT);
            Assert.Equal(50, merged.TrackSections[0].endUT);

            Assert.Equal(TrackSectionSource.Background, merged.TrackSections[1].source);
            Assert.Equal(50, merged.TrackSections[1].startUT);
            Assert.Equal(80, merged.TrackSections[1].endUT);

            Assert.Equal(TrackSectionSource.Active, merged.TrackSections[2].source);
            Assert.Equal(80, merged.TrackSections[2].startUT);
            Assert.Equal(120, merged.TrackSections[2].endUT);

            Assert.Equal(TrackSectionSource.Background, merged.TrackSections[3].source);
            Assert.Equal(120, merged.TrackSections[3].startUT);
            Assert.Equal(150, merged.TrackSections[3].endUT);

            Assert.Equal(TrackSectionSource.Checkpoint, merged.TrackSections[4].source);
            Assert.Equal(150, merged.TrackSections[4].startUT);
            Assert.Equal(200, merged.TrackSections[4].endUT);
        }

        #endregion

        #region Log assertion — MergeTree start/completion

        [Fact]
        public void MergeTree_LogsStartAndCompletion()
        {
            var rec = MakeRecording("rec-lifecycle", "Lifecycle Vessel",
                new List<TrackSection> { MakeSection(0, 100) });
            var tree = MakeTree("Lifecycle Test", rec);

            SessionMerger.MergeTree(tree);

            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") && l.Contains("starting merge"));
            Assert.Contains(logLines, l =>
                l.Contains("[Merger]") && l.Contains("completed merge"));
        }

        #endregion

        #region ComputeBoundaryDiscontinuity — body radius (#48)

        [Fact]
        public void ComputeBoundaryDiscontinuity_MunFrames_UsesMunRadius()
        {
            // Mun radius = 200,000m. A 1-degree latitude difference on Mun should
            // produce roughly (pi/180)*200000 = ~3491m, not the ~10472m that Kerbin
            // (600,000m) would give.
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 0.0,
                endLat: 0.0, endLon: 0.0, endAlt: 0.0,
                bodyName: "Mun");
            var next = MakeSection(100, 200, TrackSectionSource.Background,
                lat: 1.0, lon: 0.0, alt: 0.0,
                bodyName: "Mun");

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            // Expected ~3491m for Mun, would be ~10472m with Kerbin radius
            Assert.True(disc > 3000f && disc < 4000f,
                $"Expected Mun-scaled distance ~3491m, got {disc}m");
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_NullBodyName_FallsBackToKerbin()
        {
            // Null bodyName should fall back to Kerbin radius (600,000m)
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 0.0,
                endLat: 0.0, endLon: 0.0, endAlt: 0.0,
                bodyName: null);
            var next = MakeSection(100, 200, TrackSectionSource.Background,
                lat: 1.0, lon: 0.0, alt: 0.0,
                bodyName: null);

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            // Expected ~10472m using Kerbin radius fallback
            Assert.True(disc > 10000f && disc < 11000f,
                $"Expected Kerbin-fallback distance ~10472m, got {disc}m");
        }

        [Fact]
        public void ComputeBoundaryDiscontinuity_CrossBodyBoundary_ReturnsZero()
        {
            // Body-fixed lat/lon/alt coordinates are not comparable across bodies.
            var prev = MakeSection(0, 100, TrackSectionSource.Active,
                lat: 0.0, lon: 0.0, alt: 0.0,
                endLat: 0.0, endLon: 0.0, endAlt: 0.0,
                bodyName: "Mun");
            var next = MakeSection(100, 200, TrackSectionSource.Background,
                lat: 1.0, lon: 0.0, alt: 0.0,
                bodyName: "Kerbin");

            float disc = SessionMerger.ComputeBoundaryDiscontinuity(prev, next);

            Assert.Equal(0f, disc);
        }

        #endregion
    }
}
