using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Display;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unit tests for <see cref="GhostTrajectoryPolylineRenderer"/>'s pure
    /// builder + cache helpers (design plan
    /// docs/dev/plans/map-trajectory-polyline.md §3 / §5.1). The Driver
    /// MonoBehaviour + Vectrosity submission live in commit 2 and are
    /// covered by §5.2 / in-game tests.
    /// </summary>
    [Collection("Sequential")]
    public class GhostTrajectoryPolylineBuildTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostTrajectoryPolylineBuildTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostTrajectoryPolylineRenderer.Clear();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostTrajectoryPolylineRenderer.Clear();
            ParsekSettings.CurrentOverrideForTesting = null;
        }

        // --- BuildLegsForRecording: per-section dispatch ---

        [Fact]
        public void BuildLegs_NoTrackSections_OneLegCoveringRecordingPoints()
        {
            // Pure flat Recording.Points recording -> one fallback leg.
            var rec = new Recording { RecordingId = "rec-flat" };
            rec.Points.Add(MakePoint(100.0, -0.1, -74.5, 70.0));
            rec.Points.Add(MakePoint(200.0, -0.05, -74.5, 20000.0));
            rec.Points.Add(MakePoint(300.0, 0.0, -74.5, 100000.0));

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal(3, legs[0].PointCount);
            Assert.Equal("Kerbin", legs[0].bodyName);
            Assert.Equal(100.0, legs[0].startUT);
            Assert.Equal(300.0, legs[0].endUT);
            // The builder caches the recorded body-fixed (lat, lon, alt)
            // triples verbatim -- no geometry conversion happens in the pure
            // builder; the Driver converts via GetWorldSurfacePosition per
            // frame. Verify the triples match the source points index-wise.
            Assert.Equal(new[] { -0.1, -0.05, 0.0 }, legs[0].lats);
            Assert.Equal(new[] { -74.5, -74.5, -74.5 }, legs[0].lons);
            Assert.Equal(new[] { 70.0, 20000.0, 100000.0 }, legs[0].alts);
        }

        [Fact]
        public void BuildLegs_SingleAbsoluteSection_OneLegFromSectionFrames()
        {
            var rec = new Recording { RecordingId = "rec-abs" };
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100.0, -0.1, -74.5, 70.0),
                MakePoint(150.0, -0.05, -74.5, 5000.0),
                MakePoint(200.0, 0.0, -74.5, 30000.0)
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 100.0, endUT = 200.0,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 10f
            });

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal(3, legs[0].PointCount);
            Assert.Equal("Kerbin", legs[0].bodyName);
        }

        [Fact]
        public void BuildLegs_OrbitSegmentOnly_NoLegs()
        {
            var rec = new Recording { RecordingId = "rec-orbit-only" };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 0.0,
                endUT = 600.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0
            });
            // Flat Points entirely inside the orbital cover.
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 100000.0));
            rec.Points.Add(MakePoint(500.0, 0.0, 0.0, 100000.0));

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Empty(legs);
        }

        [Fact]
        public void BuildLegs_AbsoluteSectionThenOrbitSegment_OneLegBeforeOrbit()
        {
            // Ascent leg [0,200] followed by parking orbit [200,1000].
            var rec = new Recording { RecordingId = "rec-ascent-then-orbit" };
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(0.0, -0.1, -74.5, 70.0),
                MakePoint(100.0, -0.05, -74.5, 30000.0),
                MakePoint(200.0, 0.0, -74.5, 90000.0)
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 0.0, endUT = 200.0,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 10f
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 200.0, endUT = 1000.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0
            });

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal("Kerbin", legs[0].bodyName);
            // Section endUT lands exactly at the orbital interval start -- the
            // filter excludes UT >= orbitalStart, so the trailing point at
            // ut=200 is suppressed. The leg should have the first two frames.
            Assert.Equal(2, legs[0].PointCount);
        }

        [Fact]
        public void BuildLegs_TwoOrbitSegmentsWithGap_OneLegBetween()
        {
            // Two parking orbits with a capture-burn gap in between covered
            // by an Absolute section, plus flat Points across all three
            // intervals.
            var rec = new Recording { RecordingId = "rec-capture" };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 0.0, endUT = 200.0,
                bodyName = "Kerbin", semiMajorAxis = 700000.0
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 300.0, endUT = 500.0,
                bodyName = "Kerbin", semiMajorAxis = 850000.0
            });
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(210.0, 0.0, 0.0, 100000.0),
                MakePoint(250.0, 0.0, 0.0, 105000.0),
                MakePoint(290.0, 0.0, 0.0, 110000.0)
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 200.0, endUT = 300.0,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 10f
            });

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal(3, legs[0].PointCount);
        }

        [Fact]
        public void BuildLegs_RelativeSectionWithBodyFixedFrames_UsesBodyFixed()
        {
            // RELATIVE section with full bodyFixedFrames coverage -- the
            // builder MUST source from bodyFixedFrames, NOT frames (which in
            // a real RELATIVE section carry anchor-local metre offsets, not
            // lat/lon/alt).
            var rec = new Recording { RecordingId = "rec-rel-bodyfixed" };
            var relativeFramesBogusInterpretation = new List<TrajectoryPoint>
            {
                MakePoint(100.0, 1.5e6, -2.3e6, 3.4e6),  // metres, NOT lat/lon/alt
                MakePoint(150.0, 1.4e6, -2.4e6, 3.5e6),
                MakePoint(200.0, 1.3e6, -2.5e6, 3.6e6)
            };
            var bodyFixed = new List<TrajectoryPoint>
            {
                MakePoint(100.0, 0.2, -74.5, 80000.0),
                MakePoint(150.0, 0.25, -74.5, 82000.0),
                MakePoint(200.0, 0.3, -74.5, 84000.0)
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                source = TrackSectionSource.Active,
                startUT = 100.0, endUT = 200.0,
                frames = relativeFramesBogusInterpretation,
                bodyFixedFrames = bodyFixed,
                checkpoints = new List<OrbitSegment>(),
                anchorRecordingId = "anchor-rec",
                sampleRateHz = 10f
            });

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal(3, legs[0].PointCount);
            // Body resolved from the body-fixed list, not the anchor-local
            // bogus list.
            Assert.Equal("Kerbin", legs[0].bodyName);
            // The cached lat/lon/alt triples MUST come from bodyFixedFrames
            // (real spherical lat/lon/alt), NOT from frames (anchor-local
            // metre offsets). Reading the metre offsets as lat/lon/alt is the
            // CLAUDE.md RELATIVE-frame footgun that puts the leg inside the
            // planet. Assert the cached lats are the body-fixed degrees.
            Assert.Equal(new[] { 0.2, 0.25, 0.3 }, legs[0].lats);
            Assert.Equal(new[] { 80000.0, 82000.0, 84000.0 }, legs[0].alts);
        }

        [Fact]
        public void BuildLegs_RelativeSectionWithoutBodyFixedFrames_SkipsLeg()
        {
            // RELATIVE section with null bodyFixedFrames -- the builder
            // MUST skip the leg rather than fall through to frames (which
            // are anchor-local metres, not lat/lon/alt). Reading them as
            // lat/lon/alt would place the leg deep inside the planet.
            var rec = new Recording { RecordingId = "rec-rel-no-bodyfixed" };
            var anchorLocalMetres = new List<TrajectoryPoint>
            {
                MakePoint(100.0, 1.5e6, -2.3e6, 3.4e6),
                MakePoint(150.0, 1.4e6, -2.4e6, 3.5e6),
                MakePoint(200.0, 1.3e6, -2.5e6, 3.6e6)
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                source = TrackSectionSource.Active,
                startUT = 100.0, endUT = 200.0,
                frames = anchorLocalMetres,
                bodyFixedFrames = null,
                checkpoints = new List<OrbitSegment>(),
                anchorRecordingId = "anchor-rec",
                sampleRateHz = 10f
            });

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Empty(legs);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]") && l.Contains("skippedRelNoBodyFixed=1"));
        }

        // --- Cache invalidation ---

        [Fact]
        public void RecordingMutates_ContentHashChanges()
        {
            var rec = new Recording { RecordingId = "rec-hash" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(200.0, 0.0, 0.0, 100.0));
            long h1 = GhostTrajectoryPolylineRenderer.ComputeContentHash(rec);

            rec.Points.Add(MakePoint(300.0, 0.0, 0.0, 150.0));
            long h2 = GhostTrajectoryPolylineRenderer.ComputeContentHash(rec);

            Assert.NotEqual(h1, h2);
        }

        [Fact]
        public void ContentHash_TrackSectionUTChange_InvalidatesEvenWhenCountsPreserved()
        {
            // A supersede-time re-cut could preserve (Points.Count,
            // OrbitSegments.Count, TrackSections.Count, EndUT) -- the XOR
            // of every TrackSection.startUT/endUT MUST catch the in-place
            // rewrite (§1.4).
            var rec = new Recording { RecordingId = "rec-section-recut" };
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0, endUT = 200.0,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>()
            });
            long h1 = GhostTrajectoryPolylineRenderer.ComputeContentHash(rec);

            // Mutate the start in place. Same count, same EndUT.
            var ts = rec.TrackSections[0];
            ts.startUT = 110.0;
            rec.TrackSections[0] = ts;
            long h2 = GhostTrajectoryPolylineRenderer.ComputeContentHash(rec);

            Assert.NotEqual(h1, h2);
        }

        [Fact]
        public void RefreshForRecording_CacheHit_DoesNotRebuild()
        {
            var rec = new Recording { RecordingId = "rec-cache-hit" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(200.0, 0.0, 0.0, 100.0));

            GhostTrajectoryPolylineRenderer.RefreshForRecording(rec);
            int firstCount = GhostTrajectoryPolylineRenderer.CacheCountForTesting;
            // The build LOG is VerboseRateLimited per recording, so a genuine second
            // build inside the window is suppressed and the log counts match either
            // way. The build-invocation counter is the instrument that separates the
            // cache hit from a rebuild (mirrors the sibling below).
            int buildsBefore = GhostTrajectoryPolylineRenderer.BuildInvocationCountForTesting;

            GhostTrajectoryPolylineRenderer.RefreshForRecording(rec);
            int buildsAfter = GhostTrajectoryPolylineRenderer.BuildInvocationCountForTesting;

            Assert.Equal(1, firstCount);
            Assert.Equal(GhostTrajectoryPolylineRenderer.CacheCountForTesting, firstCount);
            Assert.Equal(buildsBefore, buildsAfter);
        }

        [Fact]
        public void RefreshForRecording_RecordingMutates_CacheInvalidates()
        {
            var rec = new Recording { RecordingId = "rec-rebuild" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(200.0, 0.0, 0.0, 100.0));

            GhostTrajectoryPolylineRenderer.RefreshForRecording(rec);
            // The build log is now rate-limited per recording, so a same-recording
            // rebuild within the interval is suppressed. Assert the rebuild via the
            // build-invocation counter instead of the (throttled) log line.
            int buildsBefore = GhostTrajectoryPolylineRenderer.BuildInvocationCountForTesting;

            // Mutate -- append a new point. The hash flips.
            rec.Points.Add(MakePoint(300.0, 0.0, 0.0, 150.0));
            GhostTrajectoryPolylineRenderer.RefreshForRecording(rec);
            int buildsAfter = GhostTrajectoryPolylineRenderer.BuildInvocationCountForTesting;

            Assert.True(buildsAfter > buildsBefore, "expected a fresh polyline build after mutation");
        }

        [Fact]
        public void ReleaseForRecording_RemovesCachedEntryAndLogs()
        {
            var rec = new Recording { RecordingId = "rec-release" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(200.0, 0.0, 0.0, 100.0));
            GhostTrajectoryPolylineRenderer.RefreshForRecording(rec);
            Assert.Equal(1, GhostTrajectoryPolylineRenderer.CacheCountForTesting);

            GhostTrajectoryPolylineRenderer.ReleaseForRecording("rec-release");

            Assert.Equal(0, GhostTrajectoryPolylineRenderer.CacheCountForTesting);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]") && l.Contains("Polyline cache release: rec=rec-release"));
        }

        [Fact]
        public void Clear_DropsEveryCachedEntry()
        {
            for (int i = 0; i < 3; i++)
            {
                var r = new Recording { RecordingId = "rec-bulk-" + i };
                r.Points.Add(MakePoint(100.0 + i, 0.0, 0.0, 70.0));
                r.Points.Add(MakePoint(200.0 + i, 0.0, 0.0, 100.0));
                GhostTrajectoryPolylineRenderer.RefreshForRecording(r);
            }
            Assert.Equal(3, GhostTrajectoryPolylineRenderer.CacheCountForTesting);

            GhostTrajectoryPolylineRenderer.Clear();

            Assert.Equal(0, GhostTrajectoryPolylineRenderer.CacheCountForTesting);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]") && l.Contains("Polyline cache clear: dropped=3"));
        }

        // --- Downsampling ---

        [Fact]
        public void Downsample_BelowCap_ReturnsAllPoints()
        {
            var pts = MakePointList(0, 50);
            var down = GhostTrajectoryPolylineRenderer.DownsamplePreservingEndpoints(pts, 200);
            Assert.Equal(50, down.Count);
            Assert.Equal(pts[0].ut, down[0].ut);
            Assert.Equal(pts[49].ut, down[49].ut);
        }

        [Fact]
        public void Downsample_AboveCap_PreservesEndpointsAndReturnsCapCount()
        {
            var pts = MakePointList(0, 1000);
            int cap = 200;
            var down = GhostTrajectoryPolylineRenderer.DownsamplePreservingEndpoints(pts, cap);
            Assert.Equal(cap, down.Count);
            Assert.Equal(pts[0].ut, down[0].ut);
            Assert.Equal(pts[999].ut, down[cap - 1].ut);
        }

        [Fact]
        public void BuildLegs_AbsoluteSectionAboveCap_CapsPointCount()
        {
            var frames = MakePointList(0, 1000);
            var rec = new Recording { RecordingId = "rec-cap" };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 0.0, endUT = 999.0,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null
            });

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal(GhostTrajectoryPolylineRenderer.MaxPolylinePointsPerLeg,
                legs[0].PointCount);
            // Endpoints preserved at the cap.
            Assert.Equal(frames[0].ut, legs[0].startUT);
            Assert.Equal(frames[999].ut, legs[0].endUT);
        }

        // --- Body grouping (SOI fallback path) ---

        [Fact]
        public void GroupByBody_SOICrossing_EmitsSeparateLegs()
        {
            // Flat Recording.Points crossing Kerbin->Mun outside any section.
            var rec = new Recording { RecordingId = "rec-soi" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 100000.0, "Kerbin"));
            rec.Points.Add(MakePoint(150.0, 0.1, 0.0, 200000.0, "Kerbin"));
            rec.Points.Add(MakePoint(200.0, 0.2, 0.0, 5000.0, "Mun"));
            rec.Points.Add(MakePoint(250.0, 0.3, 0.0, 4000.0, "Mun"));

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Equal(2, legs.Count);
            Assert.Equal("Kerbin", legs[0].bodyName);
            Assert.Equal("Mun", legs[1].bodyName);
        }

        // --- RecordingBuilder path (per §5.3 plan) ---

        [Fact]
        public void BuildLegs_ViaRecordingBuilder_AbsoluteAscent_BuildsLegThroughPoints()
        {
            // The plan's §5.3 in-game test pattern. Verifies the builder
            // works end-to-end via the RecordingBuilder generator, which is
            // the same surface the in-game test uses.
            var builder = new RecordingBuilder("test-polyline-1")
                .WithRecordingId("test-polyline-1");
            // Add the TrackSection through the structured AddTrackSection
            // path so the section's list fields are populated; mirror the
            // recorder's body-fixed frames.
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100.0, -0.1, -74.5, 70.0),
                MakePoint(200.0, -0.05, -74.5, 20000.0),
                MakePoint(600.0, 0.0, -74.5, 100000.0)
            };
            builder.AddTrackSection(
                SegmentEnvironment.Atmospheric, ReferenceFrame.Absolute, TrackSectionSource.Active,
                100.0, 600.0, frames: frames, sampleRateHz: 10f);

            var rec = new Recording { RecordingId = "test-polyline-1" };
            foreach (var ts in builder.GetTrackSections())
                rec.TrackSections.Add(ts);

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal(3, legs[0].PointCount);
            Assert.Equal("Kerbin", legs[0].bodyName);
        }

        // --- Contiguous-span merge (burn fragmented into many env-class sections) ---

        [Fact]
        public void BuildLegs_ContiguousAbsoluteSections_MergeIntoOneLeg()
        {
            // The recorder fragments a burn into several short same-body Absolute
            // sections (env-class flip-flop). They must MERGE into one leg so the
            // whole burn renders continuously, not one stub per fragment under the
            // head-UT draw gate.
            var builder = new RecordingBuilder("rec-burn").WithRecordingId("rec-burn");
            builder.AddTrackSection(SegmentEnvironment.ExoPropulsive, ReferenceFrame.Absolute, TrackSectionSource.Active,
                100.0, 110.0, frames: new List<TrajectoryPoint> { MakePoint(100.0, 0.0, 0.0, 100000.0), MakePoint(110.0, 0.1, 0.0, 101000.0) }, sampleRateHz: 10f);
            builder.AddTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, TrackSectionSource.Active,
                110.0, 120.0, frames: new List<TrajectoryPoint> { MakePoint(110.0, 0.1, 0.0, 101000.0), MakePoint(120.0, 0.2, 0.0, 102000.0) }, sampleRateHz: 10f);
            builder.AddTrackSection(SegmentEnvironment.ExoPropulsive, ReferenceFrame.Absolute, TrackSectionSource.Active,
                120.0, 130.0, frames: new List<TrajectoryPoint> { MakePoint(120.0, 0.2, 0.0, 102000.0), MakePoint(130.0, 0.3, 0.0, 103000.0) }, sampleRateHz: 10f);
            var rec = new Recording { RecordingId = "rec-burn" };
            foreach (var ts in builder.GetTrackSections()) rec.TrackSections.Add(ts);

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Single(legs);
            Assert.Equal("Kerbin", legs[0].bodyName);
        }

        [Fact]
        public void BuildLegs_NonOrbitalSpansSplitByOrbit_SeparateLegs()
        {
            // Two non-orbital spans separated by an orbital coast stay separate
            // legs (the orbit arc owns the gap; the polyline must not chord it).
            var builder = new RecordingBuilder("rec-split").WithRecordingId("rec-split");
            builder.AddTrackSection(SegmentEnvironment.ExoPropulsive, ReferenceFrame.Absolute, TrackSectionSource.Active,
                100.0, 118.0, frames: new List<TrajectoryPoint> { MakePoint(100.0, 0.0, 0.0, 100000.0), MakePoint(118.0, 0.1, 0.0, 101000.0) }, sampleRateHz: 10f);
            builder.AddTrackSection(SegmentEnvironment.ExoPropulsive, ReferenceFrame.Absolute, TrackSectionSource.Active,
                302.0, 320.0, frames: new List<TrajectoryPoint> { MakePoint(302.0, 0.2, 0.0, 102000.0), MakePoint(320.0, 0.3, 0.0, 103000.0) }, sampleRateHz: 10f);
            var rec = new Recording { RecordingId = "rec-split" };
            foreach (var ts in builder.GetTrackSections()) rec.TrackSections.Add(ts);
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 120.0, endUT = 300.0, bodyName = "Kerbin", semiMajorAxis = 700000.0 });

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Equal(2, legs.Count);
        }

        [Fact]
        public void OrbitalIntervalBetween_IntervalInGap_True()
        {
            var iv = new List<(double startUT, double endUT)> { (120.0, 300.0) };
            Assert.True(GhostTrajectoryPolylineRenderer.OrbitalIntervalBetween(110.0, 310.0, iv));
        }

        [Fact]
        public void OrbitalIntervalBetween_NoIntervalInGap_False()
        {
            var iv = new List<(double startUT, double endUT)> { (120.0, 300.0) };
            Assert.False(GhostTrajectoryPolylineRenderer.OrbitalIntervalBetween(305.0, 310.0, iv));
        }

        [Fact]
        public void OrbitalIntervalBetween_TouchingEndpoint_False()
        {
            // A burn sample exactly at the orbit-arc boundary is contiguous, not split.
            var iv = new List<(double startUT, double endUT)> { (120.0, 300.0) };
            Assert.False(GhostTrajectoryPolylineRenderer.OrbitalIntervalBetween(300.0, 320.0, iv));
        }

        // --- Static visibility filter (MAJOR fix: polyline is a static
        //     full-path bridge; it must NOT inherit the per-head-UT gates
        //     OrbitSegmentActive / NativeIconActive) ---

        [Fact]
        public void StaticSkip_NormalRecording_NotSkipped()
        {
            var rec = new Recording { RecordingId = "rec-static-ok" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(200.0, 0.0, 0.0, 100.0));

            var reason = GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(rec, null);

            Assert.Equal(GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.None, reason);
        }

        [Fact]
        public void StaticSkip_WithOrbitSegments_StillNotSkipped()
        {
            // The polyline must remain visible even when the recording has
            // OrbitSegments (i.e. the playback head could be in an orbital
            // phase). The OLD code routed through ClassifyAtmosphericMarkerSkip
            // which returned OrbitSegmentActive and blinked the whole polyline
            // out. The static filter ignores orbital cover entirely.
            var rec = new Recording { RecordingId = "rec-has-orbit" };
            rec.Points.Add(MakePoint(0.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(1000.0, 0.0, 0.0, 100000.0));
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 0.0, endUT = 1000.0,
                bodyName = "Kerbin", semiMajorAxis = 700000.0
            });

            var reason = GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(rec, null);

            Assert.Equal(GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.None, reason);
        }

        [Fact]
        public void StaticSkip_DebrisRecording_Skipped()
        {
            var rec = new Recording { RecordingId = "rec-debris", IsDebris = true };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(200.0, 0.0, 0.0, 100.0));

            var reason = GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(rec, null);

            Assert.Equal(GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.Debris, reason);
        }

        [Fact]
        public void StaticSkip_NoTrajectoryPoints_Skipped()
        {
            var rec = new Recording { RecordingId = "rec-empty" };

            var reason = GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(rec, null);

            Assert.Equal(
                GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.NoTrajectoryPoints,
                reason);
        }

        [Fact]
        public void StaticSkip_Suppressed_Skipped()
        {
            var rec = new Recording { RecordingId = "rec-suppressed" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(200.0, 0.0, 0.0, 100.0));
            var suppressed = new HashSet<string> { "rec-suppressed" };

            var reason = GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(rec, suppressed);

            Assert.Equal(
                GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.SuppressedByChainFilter,
                reason);
        }

        [Fact]
        public void StaticSkip_NullRecording_Skipped()
        {
            var reason = GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(null, null);
            Assert.Equal(
                GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.NullRecording,
                reason);
        }

        // --- Deactivation sweep predicate (stale-mesh hide) ---

        [Fact]
        public void ShouldDeactivateLeg_ActiveAndNotDrawnThisFrame_Deactivates()
        {
            // Drawn on frame 41, sweep running on frame 42: hide the stale mesh.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDeactivateLeg(
                currentlyActive: true, lastDrawnFrame: 41, drawFrame: 42));
        }

        [Fact]
        public void ShouldDeactivateLeg_ActiveAndDrawnThisFrame_StaysVisible()
        {
            // Drawn this very frame: keep it visible.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDeactivateLeg(
                currentlyActive: true, lastDrawnFrame: 42, drawFrame: 42));
        }

        [Fact]
        public void ShouldDeactivateLeg_AlreadyInactive_NoOp()
        {
            // Already hidden: nothing to do even though it was not drawn.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDeactivateLeg(
                currentlyActive: false, lastDrawnFrame: 10, drawFrame: 42));
        }

        [Fact]
        public void ShouldDeactivateLeg_NeverDrawn_ActiveLineHidden()
        {
            // lastDrawnFrame default 0 (never stamped) with an active line is the
            // recording-removed / first-hidden case: hide it.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDeactivateLeg(
                currentlyActive: true, lastDrawnFrame: 0, drawFrame: 42));
        }

        // --- Per-leg head-UT gate (line follows the ghost) ---

        [Fact]
        public void ShouldDrawLegAtHeadUT_HeadInsideSpan_Draws()
        {
            // Ghost is currently flying this leg's window: show it.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(
                legStartUT: 100.0, legEndUT: 200.0, headUT: 150.0));
        }

        [Fact]
        public void ShouldDrawLegAtHeadUT_HeadBeforeSpan_Hidden()
        {
            // Ghost has not reached this leg yet (e.g. a later phase): hide.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(
                legStartUT: 100.0, legEndUT: 200.0, headUT: 50.0));
        }

        [Fact]
        public void ShouldDrawLegAtHeadUT_HeadAfterSpan_Hidden()
        {
            // Ghost has moved past this leg (e.g. into an orbital phase): hide.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(
                legStartUT: 100.0, legEndUT: 200.0, headUT: 250.0));
        }

        [Fact]
        public void ShouldDrawLegAtHeadUT_HeadOnBoundaries_Draws()
        {
            // Inclusive at both ends so the leg does not flicker off for a frame
            // exactly at its first / last recorded sample.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(
                legStartUT: 100.0, legEndUT: 200.0, headUT: 100.0));
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(
                legStartUT: 100.0, legEndUT: 200.0, headUT: 200.0));
        }

        // --- Phase 8b.1: TracedPath treatment ownership routing (no double-draw) ---

        [Fact]
        public void ShouldDrawLegOwnedByTreatment_DirectorOwns_RoutesThroughTreatment()
        {
            // The Director owns this ghost's active leg as a fresh TracedPath this frame, so the Driver
            // routes the draw through the treatment (and stands down on its own direct TryDrawLeg).
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawLegOwnedByTreatment(
                directorOwnsTracedPath: true));
        }

        [Fact]
        public void ShouldDrawLegOwnedByTreatment_DirectorDoesNotOwn_DriverDrawsDirect()
        {
            // Gate off / no fresh TracedPath intent / no ghost pid: the Driver draws directly,
            // byte-identical to today.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawLegOwnedByTreatment(
                directorOwnsTracedPath: false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TreatmentOwnership_DriverAndTreatmentAgreeOnTheSameBoolean(bool directorActive)
        {
            // No-double-draw guarantee: the Driver's "route through the treatment" decision and the
            // treatment's "I own this leg" decision are the SAME boolean, so for any frame exactly one of
            // {treatment-draw, Driver-direct-draw} runs - the leg can never be drawn twice.
            Assert.Equal(
                GhostTrajectoryPolylineRenderer.ShouldDrawLegOwnedByTreatment(directorActive),
                Parsek.MapRender.TracedPathTreatment.ShouldOwnLeg(directorActive));
        }

        // --- Phase 4a/5b: the Driver routes the owned-draw decision on the shared intent selector ---

        [Fact]
        public void Driver_RoutesOwnedDrawOnFlagAwareSignal_NotRawSideChannel_SourceGate()
        {
            // Phase 4a re-homed the TracedPath owned-draw decision to the intent; Phase 5b collapsed the
            // selector onto the single intent source (the legacy side-channel is deleted). The Driver's
            // per-recording routing must read the shared IsTracedPathOwnedThisFrame selector - the same
            // one the marker decision + the proto icon/line suppress patches read - so a regression that
            // re-introduced a second source (desyncing the consumers) is caught here.
            string normalized = CollapseWhitespace(StripLineComments(ReadPolylineRendererSource()));
            Assert.Contains(
                "bool directorOwnsTracedPath = Parsek.MapRender.ShadowRenderDriver"
                + ".IsTracedPathOwnedThisFrame(ghostPid, drawFrame);",
                normalized);
        }

        private static string ReadPolylineRendererSource()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = System.IO.Path.Combine(
                root, "Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.cs");
            if (!System.IO.File.Exists(path))
                path = System.IO.Path.Combine(
                    root, "Parsek", "Display", "GhostTrajectoryPolylineRenderer.cs");
            Assert.True(System.IO.File.Exists(path), $"Source file not found at {path}");
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        private static string StripLineComments(string source)
        {
            var sb = new System.Text.StringBuilder(source.Length);
            foreach (string line in source.Split('\n'))
            {
                int idx = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(idx >= 0 ? line.Substring(0, idx) : line);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string CollapseWhitespace(string source)
        {
            var sb = new System.Text.StringBuilder(source.Length);
            bool inWs = false;
            foreach (char c in source)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!inWs) { sb.Append(' '); inWs = true; }
                }
                else { sb.Append(c); inWs = false; }
            }
            return sb.ToString();
        }

        // --- Phase 8b.2 / 8e S3b / 8e S4: ownership-signal authority (sole actual-draw set) ---

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ResolveOwnership_ReturnsDrewMembership(bool inDrewSet)
        {
            // 8e S3b: the legacy set is gone - the drew set is the single ownership source (it was a proven
            // superset of the old legacy set, so collapsing to it preserves the exact pre-S3b membership).
            // 8e S4: the director-drive gate param is gone too, so the predicate is now an identity over the
            // drew membership (any leg that actually drew - owned-treatment OR Driver-direct, the 8e S3a.1
            // decouple).
            Assert.Equal(inDrewSet,
                GhostTrajectoryPolylineRenderer.ResolveNonOrbitalLegOwnership(inDrewSet));
        }

        [Fact]
        public void IsRenderingNonOrbitalLeg_EndToEnd_Dispatches()
        {
            // End-to-end (the dispatch IsPolylineOwningGhostPhase ultimately calls): post-S3b the drew set
            // is the SOLE source, and 8e S4 made it unconditional, so a drew-set recording is owned and a
            // non-drew recording is not.
            const string recDrew = "rec-drew-set";
            const string recNotDrawn = "rec-not-drawn";
            GhostTrajectoryPolylineRenderer.SetOwnershipPublishForTesting(recDrew, inDrewSet: true);

            Assert.True(GhostTrajectoryPolylineRenderer.IsRenderingNonOrbitalLeg(recDrew));
            Assert.False(GhostTrajectoryPolylineRenderer.IsRenderingNonOrbitalLeg(recNotDrawn));

            // Null recordingId is never owned.
            Assert.False(GhostTrajectoryPolylineRenderer.IsRenderingNonOrbitalLeg(null));
        }

        // --- FIX #27: below-SURFACE degenerate-segment cover exclusion ---
        //
        // Duna-like geometry: radius 320000, atmosphere top 50000 above radius.
        // The exclusion boundary is the SURFACE (CHANGE 2), not the atmosphere
        // top: only a DEGENERATE segment whose conic plunges below the ground is
        // claimed by the polyline. A valid orbit that merely grazes the
        // atmosphere at periapsis but stays above the surface is still drawn by
        // the orbit line, so it must NOT be excluded (the latent in-space
        // eccentric-orbit double-draw the review flagged).

        private const double DunaRadius = 320000.0;
        private const double DunaAtmoTop = 50000.0;

        // Synthetic surface provider keyed by body name (the pure-builder seam
        // the Driver fills from FlightGlobals at runtime). Only the radius is
        // needed under the surface boundary.
        private static GhostTrajectoryPolylineRenderer.BodySurfaceProvider DunaSurface()
        {
            return (string body,
                out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info) =>
            {
                if (body == "Duna")
                {
                    info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo
                    {
                        radius = DunaRadius
                    };
                    return true;
                }
                info = default(GhostTrajectoryPolylineRenderer.BodySurfaceInfo);
                return false;
            };
        }

        // A clean Duna segment whose periapsis is ~58 km, above BOTH the surface
        // and the atmosphere top: orbit-owned, never excluded.
        // A clean Duna segment on a distinct orbit (a raised semi-major axis), so neighbouring
        // segments read as different orbits rather than one continuing orbit.
        private static OrbitSegment RaisedDunaSegment(double startUT, double endUT, double smaRaise)
        {
            OrbitSegment seg = CleanDunaSegment(startUT, endUT);
            seg.semiMajorAxis += smaRaise;
            return seg;
        }

        private static OrbitSegment CleanDunaSegment(double startUT, double endUT)
        {
            return new OrbitSegment
            {
                startUT = startUT, endUT = endUT,
                bodyName = "Duna",
                eccentricity = 0.004,
                // peri = sma*(1-ecc) - radius ; aim ~58 km
                semiMajorAxis = (DunaRadius + 58000.0) / (1.0 - 0.004)
            };
        }

        // A GRAZING Duna segment: periapsis ~12 km, BELOW the 50 km atmosphere
        // top but ABOVE the surface, with a high apoapsis. The orbit line draws
        // this correctly, so the polyline must NOT exclude it (this is the
        // CHANGE-2 case: the OLD below-atmosphere boundary would have wrongly
        // excluded it). Mirrors the recording's Kerbin seg#00/01 shape.
        private static OrbitSegment GrazingDunaSegment(double startUT, double endUT)
        {
            double peri = DunaRadius + 12000.0; // 12 km: below atmo top (50 km), above surface
            double ecc = 0.30;                  // high apoapsis
            return new OrbitSegment
            {
                startUT = startUT, endUT = endUT,
                bodyName = "Duna",
                eccentricity = ecc,
                semiMajorAxis = peri / (1.0 - ecc)
            };
        }

        // A degenerate Duna descent segment: periapsis well BELOW the surface
        // (matches the real recording's seg#20/21, periapsis ~-17 km).
        private static OrbitSegment DegenerateDunaSegment(double startUT, double endUT)
        {
            return new OrbitSegment
            {
                startUT = startUT, endUT = endUT,
                bodyName = "Duna",
                eccentricity = 0.11,
                semiMajorAxis = 340660.0 // peri = 340660*0.89 - 320000 = ~-17 km
            };
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_DegenerateSegment_True()
        {
            var seg = DegenerateDunaSegment(100.0, 200.0);
            Assert.True(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                seg, DunaSurface()));
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_CleanSegment_False()
        {
            var seg = CleanDunaSegment(100.0, 200.0);
            Assert.False(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                seg, DunaSurface()));
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_GrazingOrbit_NotExcluded()
        {
            // CHANGE 2: an in-space eccentric orbit whose periapsis dips below the
            // atmosphere top but stays ABOVE the surface (high apoapsis) is drawn
            // correctly by the orbit line and must NOT be claimed by the polyline
            // (the latent double-draw the review flagged). The OLD
            // below-atmosphere boundary would have excluded it.
            var seg = GrazingDunaSegment(100.0, 200.0);
            Assert.False(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                seg, DunaSurface()));
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_NullProvider_False()
        {
            // No provider -> never excluded (byte-identical pre-fix behaviour).
            var seg = DegenerateDunaSegment(100.0, 200.0);
            Assert.False(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                seg, null));
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_UnknownBody_False()
        {
            // Provider does not know the body -> not excluded.
            var seg = new OrbitSegment
            {
                startUT = 100.0, endUT = 200.0,
                bodyName = "Eve",
                eccentricity = 0.11,
                semiMajorAxis = 340660.0
            };
            Assert.False(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                seg, DunaSurface()));
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_HyperbolicBelowSurface_True()
        {
            // Hyperbolic arrival (sma < 0, ecc > 1) with periapsis below the
            // surface: sma*(1-ecc) stays a positive periapsis radius. Aim peri
            // ~-10 km (below the surface).
            double peri = DunaRadius - 10000.0;
            double ecc = 1.4;
            double sma = peri / (1.0 - ecc); // negative
            var seg = new OrbitSegment
            {
                startUT = 100.0, endUT = 200.0,
                bodyName = "Duna",
                eccentricity = ecc,
                semiMajorAxis = sma
            };
            Assert.True(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                seg, DunaSurface()));
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_HyperbolicGrazingAtmosphere_NotExcluded()
        {
            // A hyperbolic arrival whose periapsis grazes the atmosphere but stays
            // above the surface (peri ~+5 km): the orbit line draws it, so it is
            // NOT excluded under the surface boundary.
            double peri = DunaRadius + 5000.0;
            double ecc = 1.4;
            double sma = peri / (1.0 - ecc);
            var seg = new OrbitSegment
            {
                startUT = 100.0, endUT = 200.0,
                bodyName = "Duna",
                eccentricity = ecc,
                semiMajorAxis = sma
            };
            Assert.False(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                seg, DunaSurface()));
        }

        [Fact]
        public void ComputeOrbitalCoverIntervals_ExcludesDegenerateKeepsGrazing()
        {
            var segments = new List<OrbitSegment>
            {
                CleanDunaSegment(100.0, 200.0),
                GrazingDunaSegment(200.0, 300.0),     // below atmo top, above surface: KEEP
                DegenerateDunaSegment(300.0, 400.0)   // below surface: EXCLUDE
            };
            var intervals = GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                segments, DunaSurface());

            // The clean + grazing segments stay; only the degenerate one drops.
            Assert.Equal(2, intervals.Count);
            Assert.Equal(100.0, intervals[0].startUT);
            Assert.Equal(200.0, intervals[0].endUT);
            Assert.Equal(200.0, intervals[1].startUT);
            Assert.Equal(300.0, intervals[1].endUT);
        }

        [Fact]
        public void ComputeOrbitalCoverIntervals_NullProvider_KeepsAllSegments()
        {
            var segments = new List<OrbitSegment>
            {
                CleanDunaSegment(100.0, 200.0),
                DegenerateDunaSegment(200.0, 300.0)
            };
            var intervals = GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                segments, null);
            Assert.Equal(2, intervals.Count);
        }

        [Fact]
        public void BuildLegs_RealDunaDescentSectionGeometry_MergesAcrossExcludedGaps()
        {
            // CHANGE 3: reproduces the ACTUAL final-descent geometry from the
            // recording 61e9177... (the region the user sees as the broken "last
            // segment"): ref=0 Absolute section FRAME clusters separated by
            // frameless ref=2 OrbitalCheckpoint gaps that the two degenerate
            // below-surface Duna segments (seg#20/21) span. The playback head
            // 70963566 lands INSIDE the seg#21 frameless gap.
            //
            // Pre-fix: the [70963441,70963444] cluster ends at 70963444 < head ->
            // activeLeg=-1 -> hole. After excluding seg#20/21 from the cover,
            // OrbitalIntervalBetween returns false across them, so all the Duna
            // ref=0 clusters MERGE into ONE continuous Duna leg spanning the tail
            // that ShouldDrawLegAtHeadUT selects for head 70963566.
            var rec = new Recording { RecordingId = "rec-duna-real-descent" };

            // The clean arrival orbit ending exactly where the first frame cluster
            // starts (seg#19: periapsis ~58 km, above surface, NOT excluded).
            rec.OrbitSegments.Add(CleanDunaSegment(70962515.846912, 70963373.370910));
            // The two degenerate descent segments spanning the frameless gaps.
            rec.OrbitSegments.Add(DegenerateDunaSegment(70963396.390905, 70963441.181716)); // seg#20
            rec.OrbitSegments.Add(DegenerateDunaSegment(70963444.461716, 70963652.559612)); // seg#21

            // ref=0 Absolute frame clusters (the real section boundaries).
            AddAbsoluteDunaSection(rec, 70963373.370910, 70963381.030908, 20);
            AddAbsoluteDunaSection(rec, 70963381.030908, 70963383.330908, 2);
            AddAbsoluteDunaSection(rec, 70963383.330908, 70963391.150906, 3);
            AddAbsoluteDunaSection(rec, 70963391.150906, 70963396.390905, 4);
            // frameless ref=2 gap [70963396.390905, 70963441.181716] spanned by seg#20
            AddOrbitalCheckpointSection(rec, 70963396.390905, 70963441.181716);
            AddAbsoluteDunaSection(rec, 70963441.181716, 70963444.461716, 12);
            // frameless ref=2 gap [70963444.461716, 70963652.559612] spanned by seg#21
            AddOrbitalCheckpointSection(rec, 70963444.461716, 70963652.559612);
            AddAbsoluteDunaSection(rec, 70963652.559612, 70963652.639612, 2);

            var withProvider = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                rec, DunaSurface());
            var withoutProvider = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            // WITHOUT the provider: the degenerate segments stay in the cover, so
            // OrbitalIntervalBetween breaks the clusters into fragmented legs and
            // the [70963441,70963444] cluster ends before the head -> the head
            // (70963566) lands in no leg (the hole the user saw).
            const double headUT = 70963566.0;
            bool anyLegCoversHeadWithout = withoutProvider.Exists(l =>
                GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(l.startUT, l.endUT, headUT));
            Assert.False(anyLegCoversHeadWithout);

            // WITH the provider: the degenerate segments are excluded, so the Duna
            // clusters MERGE into ONE continuous leg spanning ~[70963373,70963652].
            Assert.Single(withProvider);
            var merged = withProvider[0];
            Assert.Equal("Duna", merged.bodyName);
            // Start is the first kept frame after seg#19's inclusive endUT
            // (the exact-boundary frame at 70963373.371 is orbit-owned).
            Assert.True(merged.startUT >= 70963373.0 && merged.startUT < 70963382.0,
                "merged leg startUT was " + merged.startUT.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(merged.endUT >= 70963652.0 && merged.endUT <= 70963653.0,
                "merged leg endUT was " + merged.endUT.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));

            // The head 70963566 (inside the seg#21 frameless gap) now lands inside
            // the merged leg.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawLegAtHeadUT(
                merged.startUT, merged.endUT, headUT));

            // Two below-surface segments excluded; one-shot summary logged.
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("excluded 2 below-surface orbit segments from cover")
                && l.Contains("rec=rec-duna-real-descent"));
        }

        [Fact]
        public void BuildLegs_ShortCheckpointBridge_StaysOneLegAcrossIt()
        {
            // todo MAP-LINE-SHORT-CHECKPOINT-STOCKCONIC-FLASH: the recorder goes on rails for
            // 0.66 s between two Absolute sections (lane V3L, Eve). Its conic is no phase of its
            // own (ShortCheckpointBridge), so the cover leaves it out and the samples on both
            // sides stay one leg; before the fix the cover split the leg at it and the stock
            // line drew the sub-second conic.
            var rec = new Recording { RecordingId = "rec-short-checkpoint" };
            AddAbsoluteDunaSection(rec, 70963373.37, 70963381.03, 20);
            AddOrbitalCheckpointSection(rec, 70963381.40, 70963382.06);
            AddAbsoluteDunaSection(rec, 70963382.06, 70963391.15, 20);
            rec.OrbitSegments.Add(CleanDunaSegment(70963381.40, 70963382.06));

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec, DunaSurface());
            Assert.Single(legs);
            Assert.True(legs[0].startUT <= 70963373.4 && legs[0].endUT >= 70963391.1,
                "leg [" + legs[0].startUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + ", " + legs[0].endUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "]");
            Assert.Empty(GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                rec.OrbitSegments, DunaSurface(), rec.TrackSections));

            // A checkpoint longer than the bridge is a conic phase: the cover keeps it and the
            // leg splits at it, as before.
            var longRec = new Recording { RecordingId = "rec-long-checkpoint" };
            AddAbsoluteDunaSection(longRec, 70963373.37, 70963381.03, 20);
            AddOrbitalCheckpointSection(longRec, 70963381.40, 70963384.06);
            AddAbsoluteDunaSection(longRec, 70963384.06, 70963391.15, 20);
            longRec.OrbitSegments.Add(CleanDunaSegment(70963381.40, 70963384.06));
            Assert.Equal(2, GhostTrajectoryPolylineRenderer.BuildLegsForRecording(longRec, DunaSurface()).Count);
            Assert.Single(GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                longRec.OrbitSegments, DunaSurface(), longRec.TrackSections));
        }

        [Fact]
        public void BuildLegs_NoDegenerateSegments_ProviderIsByteIdenticalNoOp()
        {
            // REGRESSION GUARD: a recording with no below-surface segments must
            // produce identical legs with and without the provider, so a normal
            // in-space orbit (incl. a grazing one) is untouched and its samples
            // stay orbit-owned.
            var rec = new Recording { RecordingId = "rec-clean" };
            // A clean parking orbit (well above surface) + a grazing orbit + an
            // ascent leg.
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 0.0, endUT = 100.0,
                frames = new List<TrajectoryPoint>
                {
                    MakePoint(0.0, -0.1, -74.5, 70.0, "Duna"),
                    MakePoint(50.0, -0.05, -74.5, 20000.0, "Duna"),
                    MakePoint(100.0, 0.0, -74.5, 60000.0, "Duna")
                },
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 10f
            });
            rec.OrbitSegments.Add(CleanDunaSegment(100.0, 600.0));
            rec.OrbitSegments.Add(GrazingDunaSegment(600.0, 1200.0));

            var withProvider = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                rec, DunaSurface());
            var withoutProvider = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);

            Assert.Equal(withoutProvider.Count, withProvider.Count);
            for (int i = 0; i < withProvider.Count; i++)
            {
                Assert.Equal(withoutProvider[i].PointCount, withProvider[i].PointCount);
                Assert.Equal(withoutProvider[i].bodyName, withProvider[i].bodyName);
                Assert.Equal(withoutProvider[i].startUT, withProvider[i].startUT);
                Assert.Equal(withoutProvider[i].endUT, withProvider[i].endUT);
                Assert.Equal(withoutProvider[i].lats, withProvider[i].lats);
                Assert.Equal(withoutProvider[i].lons, withProvider[i].lons);
                Assert.Equal(withoutProvider[i].alts, withProvider[i].alts);
            }
            // No exclusion summary logged for a clean recording.
            Assert.DoesNotContain(logLines, l =>
                l.Contains("excluded") && l.Contains("below-surface orbit segments"));
        }

        // --- DecidePolylineWalkInclusion: the renderHidden gate decision table
        //     (launch->escape seam render fix). This is the pure seam the Driver's per-recording
        //     inclusion gate routes through; the playtest bug was the OLD gate skipping the whole
        //     launch recording on a hidden PRIMARY even though a boundary-overlap SECONDARY was live.

        [Fact]
        public void WalkInclusion_PrimaryRendersNoSecondary_WalkPrimaryOnly()
        {
            // The common case (every non-launch-hold member / aligned loop): primary in-window, no
            // secondary -> walk, draw the primary legs only. Byte-identical to the pre-fix gate.
            GhostTrajectoryPolylineRenderer.DecidePolylineWalkInclusion(
                ghostVisible: true, primaryRenders: true, hasSecondary: false,
                out bool skip, out bool drawPrimary, out bool drawSecondary);

            Assert.False(skip);
            Assert.True(drawPrimary);
            Assert.False(drawSecondary);
        }

        [Fact]
        public void WalkInclusion_PrimaryHiddenNoSecondary_Skip()
        {
            // The old renderHidden skip, unchanged: primary hidden (downstream orbital phase, no
            // in-window leg) and no live secondary -> skip the whole recording.
            GhostTrajectoryPolylineRenderer.DecidePolylineWalkInclusion(
                ghostVisible: true, primaryRenders: false, hasSecondary: false,
                out bool skip, out bool drawPrimary, out bool drawSecondary);

            Assert.True(skip);
            Assert.False(drawPrimary);
            Assert.False(drawSecondary);
        }

        [Fact]
        public void WalkInclusion_PrimaryHiddenSecondaryLive_WalkSecondaryOnly()
        {
            // THE FIX: the launch recording's primary head is hidden (instance N is at the destination,
            // an orbital phase outside the launch member's window) but the boundary-overlap secondary
            // (instance N+1's in-SOI ascent) is live in this member's own window. The OLD gate skipped
            // here, dropping the recording before the second-head + secondary-forward passes could run,
            // so the launch ascent polyline + escape conic ahead of the icon never drew. The new gate
            // WALKS the recording with the primary legs gated off and the secondary drawing.
            GhostTrajectoryPolylineRenderer.DecidePolylineWalkInclusion(
                ghostVisible: true, primaryRenders: false, hasSecondary: true,
                out bool skip, out bool drawPrimary, out bool drawSecondary);

            Assert.False(skip);
            Assert.False(drawPrimary); // primary genuinely has nothing in-window this frame
            Assert.True(drawSecondary); // the early-launch ascent renders
        }

        [Fact]
        public void WalkInclusion_PrimaryRendersSecondaryLive_WalkBoth()
        {
            // REACHED in the single-recording validated case (review H1): when the launch member's window
            // is the whole recording, during the borrow window the primary (instance N near the
            // destination) is still in-window (primaryRenders=true) AND the secondary (N+1 ascent) is live,
            // so BOTH passes run for the same recording in one frame. That is exactly why the forward-arc
            // cache had to be namespaced per (recording, primary/secondary) - see ForwardArcDictKey_*.
            GhostTrajectoryPolylineRenderer.DecidePolylineWalkInclusion(
                ghostVisible: true, primaryRenders: true, hasSecondary: true,
                out bool skip, out bool drawPrimary, out bool drawSecondary);

            Assert.False(skip);
            Assert.True(drawPrimary);
            Assert.True(drawSecondary);
        }

        // === Review H1: forward-arc cache namespace (primary vs boundary-overlap secondary) ===========
        // During the borrow window the Driver runs the forward pass twice for the SAME recording in one
        // frame (primary head + early-launch secondary head). The two heads select disjoint arc sets, so a
        // single recording-id cache key made the second pass overwrite the first (the primary's forward
        // conic then vanished). ForwardArcDictKey namespaces the secondary so both coexist.

        [Fact]
        public void ForwardArcDictKey_Primary_IsRecordingIdVerbatim()
        {
            // The primary pass keeps the recording id verbatim, so every non-launch-hold member / aligned
            // loop is byte-identical to the pre-fix cache key.
            Assert.Equal("rec-abc", GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec-abc", false));
        }

        [Fact]
        public void IsForwardSecondaryDictKey_InvertsForwardArcDictKey()
        {
            // The map-geometry dump's forward-arc visitor reports the recording id, not the
            // namespaced cache key; the inverse must round-trip both namespaces.
            Assert.True(GhostTrajectoryPolylineRenderer.IsForwardSecondaryDictKey(
                GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec-abc", true), out string id));
            Assert.Equal("rec-abc", id);
            Assert.False(GhostTrajectoryPolylineRenderer.IsForwardSecondaryDictKey(
                GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec-abc", false), out string id2));
            Assert.Equal("rec-abc", id2);
            Assert.False(GhostTrajectoryPolylineRenderer.IsForwardSecondaryDictKey(null, out _));
            Assert.False(GhostTrajectoryPolylineRenderer.IsForwardSecondaryDictKey(
                GhostTrajectoryPolylineRenderer.ForwardArcDictKey("", true), out _));
        }

        [Fact]
        public void ForwardArcDictKey_Secondary_IsDistinctFromPrimary()
        {
            string primary = GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec-abc", false);
            string secondary = GhostTrajectoryPolylineRenderer.ForwardArcDictKey("rec-abc", true);
            Assert.NotEqual(primary, secondary);
            // The secondary key must START with the recording id (so it is recognizably the same recording)
            // but differ, so the two ForwardArcSet entries coexist in the cache within one frame.
            Assert.StartsWith("rec-abc", secondary);
        }

        [Fact]
        public void ForwardArcDictKey_DistinctRecordings_SecondaryKeysNeverCollide()
        {
            // The secondary suffix must not let one recording's secondary key equal another recording's
            // primary key (the control-char suffix guarantees this even for prefix-related ids).
            string secAbc = GhostTrajectoryPolylineRenderer.ForwardArcDictKey("abc", true);
            Assert.NotEqual("abc", secAbc);
            Assert.NotEqual(
                GhostTrajectoryPolylineRenderer.ForwardArcDictKey("abc", true),
                GhostTrajectoryPolylineRenderer.ForwardArcDictKey("abcd", false));
        }

        [Fact]
        public void ForwardArcDictKey_NullOrEmpty_PassesThrough()
        {
            // A null/empty recording id is never namespaced (the create early-returns on it anyway).
            Assert.Null(GhostTrajectoryPolylineRenderer.ForwardArcDictKey(null, true));
            Assert.Equal("", GhostTrajectoryPolylineRenderer.ForwardArcDictKey("", true));
        }

        // Adds an Absolute (ref=0) Duna section with `count` frames evenly spaced
        // across [startUT, endUT], descending in altitude through the tail.
        private static void AddAbsoluteDunaSection(
            Recording rec, double startUT, double endUT, int count)
        {
            var frames = new List<TrajectoryPoint>(count);
            for (int i = 0; i < count; i++)
            {
                double f = count == 1 ? 0.0 : (double)i / (count - 1);
                double ut = startUT + (endUT - startUT) * f;
                double alt = 58000.0 - 8000.0 * ((ut - 70963373.0) / (70963652.6 - 70963373.0));
                frames.Add(MakePoint(ut, -2.8 + 0.001 * i, -5.4 + 0.001 * i, alt, "Duna"));
            }
            rec.TrackSections.Add(new TrackSection
            {
                // Matches the real recording's env=2 (ExoBallistic) ref=0 frames.
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = startUT, endUT = endUT,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 3f
            });
        }

        // Adds a frameless (ref=2) OrbitalCheckpoint section spanning a gap (no
        // per-frame trajectory points; the orbit-arc / excluded segment owns it).
        private static void AddOrbitalCheckpointSection(
            Recording rec, double startUT, double endUT)
        {
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Active,
                startUT = startUT, endUT = endUT,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 0f
            });
        }

        // --- Helpers ---

        private static TrajectoryPoint MakePoint(
            double ut, double lat, double lon, double alt, string body = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = lat,
                longitude = lon,
                altitude = alt,
                bodyName = body,
                rotation = Quaternion.identity,
                velocity = Vector3.zero
            };
        }

        private static List<TrajectoryPoint> MakePointList(double startUT, int count)
        {
            var list = new List<TrajectoryPoint>(count);
            for (int i = 0; i < count; i++)
                list.Add(MakePoint(startUT + i, 0.0 + 0.001 * i, 0.0, 100.0 + 10.0 * i));
            return list;
        }

        // --- FindBracketingOrbitSegments (rotation-vs-not seam-gap diagnostic) ---

        [Fact]
        public void FindBracketingOrbitSegments_PicksLoiterBeforeAndEscapeAfter()
        {
            // loiter ends at the burn start (1000), escape starts at the burn end (1114).
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 0.0,    endUT = 1000.0, bodyName = "Kerbin", eccentricity = 0.001 },
                new OrbitSegment { startUT = 1114.0, endUT = 5000.0, bodyName = "Kerbin", eccentricity = 1.19 },
            };

            GhostTrajectoryPolylineRenderer.FindBracketingOrbitSegments(
                segs, "Kerbin", 1000.0, 1114.0, out int before, out int after);

            Assert.Equal(0, before);
            Assert.Equal(1, after);
        }

        [Fact]
        public void FindBracketingOrbitSegments_IgnoresOtherBodyAndDegenerateSegments()
        {
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 0.0,   endUT = 1000.0, bodyName = "Sun" },     // wrong body
                new OrbitSegment { startUT = 500.0, endUT = 500.0,  bodyName = "Kerbin" },  // degenerate
                new OrbitSegment { startUT = 200.0, endUT = 999.0,  bodyName = "Kerbin" },  // valid before
            };

            GhostTrajectoryPolylineRenderer.FindBracketingOrbitSegments(
                segs, "Kerbin", 1000.0, 1114.0, out int before, out int after);

            Assert.Equal(2, before);
            Assert.Equal(-1, after); // no Kerbin segment starts at/after the burn end
        }

        [Fact]
        public void FindBracketingOrbitSegments_NoneWhenNoAdjacency()
        {
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 2000.0, endUT = 3000.0, bodyName = "Kerbin" }, // entirely after
            };

            GhostTrajectoryPolylineRenderer.FindBracketingOrbitSegments(
                segs, "Kerbin", 1000.0, 1114.0, out int before, out int after);

            Assert.Equal(-1, before);
            Assert.Equal(0, after);
        }

        // --- IsSeamResidualTooLarge (conic-anchor Duna/Ike regression guard) ---

        [Fact]
        public void IsSeamResidualTooLarge_KerbinEscapeZeroResidual_Anchors()
        {
            // The Kerbin escape burn seam met the leg exactly (residual 0 km) -> must NOT be rejected.
            Assert.False(GhostTrajectoryPolylineRenderer.IsSeamResidualTooLarge(0f, 0f, 730f));
        }

        [Theory]
        [InlineData(46543f, 46392f, 37000f)] // Duna leg 11 (arrival hyperbola arm)
        [InlineData(599f, 590f, 810f)]       // Ike flyby leg 12
        [InlineData(430f, 3041f, 380f)]      // alt-60km leg (elliptical-bracketed yet far off)
        public void IsSeamResidualTooLarge_DunaIkeArrivalLegs_Rejected(
            float residStartKm, float residEndKm, float legRadiusKm)
        {
            Assert.True(GhostTrajectoryPolylineRenderer.IsSeamResidualTooLarge(
                residStartKm, residEndKm, legRadiusKm));
        }

        [Fact]
        public void IsSeamResidualTooLarge_SmallAbsoluteOnLargeRadius_RejectedByAbsoluteFloor()
        {
            // 60 km residual on a huge radius: relative is tiny but the absolute floor still rejects it.
            Assert.True(GhostTrajectoryPolylineRenderer.IsSeamResidualTooLarge(60f, 10f, 1_000_000f));
        }

        [Fact]
        public void IsSeamResidualTooLarge_TinyResidualWithinTolerance_Anchors()
        {
            // A few km on a 730 km orbit (under the 50 km floor and under 5 percent) -> anchor.
            Assert.False(GhostTrajectoryPolylineRenderer.IsSeamResidualTooLarge(3f, 4f, 730f));
        }

        // --- BodyFixedLongitudeAtUT (one-sided-bracket diagnostic rotation basis) ---

        [Fact]
        public void BodyFixedLongitudeAtUT_LiveEqualsStartUT_ReturnsRecordedLonUnchanged()
        {
            // At the aligned instant (liveUT == legStartUT) there is no spin to undo, so the
            // body-fixed point is evaluated at its raw recorded longitude.
            Assert.Equal(
                50.0,
                GhostTrajectoryPolylineRenderer.BodyFixedLongitudeAtUT(50.0, 1000.0, 1000.0, 360.0),
                10);
        }

        [Fact]
        public void BodyFixedLongitudeAtUT_LiveAheadOfStartUT_CounterRotatesWest()
        {
            // period 360 s -> 1 deg/s. Live is 10 s past legStartUT, so the planet has spun +10 deg
            // east; the corrected longitude rolls back 10 deg west to undo that drift.
            Assert.Equal(
                40.0,
                GhostTrajectoryPolylineRenderer.BodyFixedLongitudeAtUT(50.0, 1000.0, 1010.0, 360.0),
                10);
        }

        [Fact]
        public void BodyFixedLongitudeAtUT_ShiftScalesWithElapsedSpin()
        {
            // A half-period of elapsed live time counter-rotates by exactly 180 deg.
            Assert.Equal(
                -130.0, // 50 - 180
                GhostTrajectoryPolylineRenderer.BodyFixedLongitudeAtUT(50.0, 1000.0, 1180.0, 360.0),
                10);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public void BodyFixedLongitudeAtUT_NonRotatingOrInvalidPeriod_ReturnsRecordedLon(double period)
        {
            // A non-rotating body (or an unavailable rotation period) has no spin drift to undo, so
            // the recorded longitude is returned verbatim regardless of the legStartUT/liveUT gap.
            Assert.Equal(
                50.0,
                GhostTrajectoryPolylineRenderer.BodyFixedLongitudeAtUT(50.0, 1000.0, 9999.0, period),
                10);
        }

        // --- ResolveAnchoredPointBasisUT + inertial-basis constancy (2026-06-12 high-warp
        // residual 3: the anchored-leg/bridge curvature morph). The conic anchor re-evaluates
        // every anchored point on its own recorded rotation basis, so the calibration rotation is
        // time-constant and the drawn bridge shape stops morphing with the planet's spin. ---

        [Fact]
        public void ResolveAnchoredPointBasisUT_MatchingRecordedUTs_ReturnsOwnUT()
        {
            var uts = new[] { 100.0, 150.0, 220.0 };
            Assert.Equal(100.0,
                GhostTrajectoryPolylineRenderer.ResolveAnchoredPointBasisUT(uts, 0, 3, 100.0), 10);
            Assert.Equal(150.0,
                GhostTrajectoryPolylineRenderer.ResolveAnchoredPointBasisUT(uts, 1, 3, 100.0), 10);
            Assert.Equal(220.0,
                GhostTrajectoryPolylineRenderer.ResolveAnchoredPointBasisUT(uts, 2, 3, 100.0), 10);
        }

        [Fact]
        public void ResolveAnchoredPointBasisUT_NullOrMismatchedUTs_FallsBackToLegStart()
        {
            // Legacy legs built before recordedUTs existed (null) and defensive length-mismatch:
            // every point uses the leg start basis (the anchor's Slerp falls back to
            // index-fraction on the same condition).
            Assert.Equal(100.0,
                GhostTrajectoryPolylineRenderer.ResolveAnchoredPointBasisUT(null, 1, 3, 100.0), 10);
            Assert.Equal(100.0,
                GhostTrajectoryPolylineRenderer.ResolveAnchoredPointBasisUT(
                    new[] { 100.0, 150.0 }, 1, 3, 100.0), 10);
        }

        [Fact]
        public void ResolveAnchoredPointBasisUT_IndexOutOfRange_FallsBackToLegStart()
        {
            var uts = new[] { 100.0, 150.0, 220.0 };
            Assert.Equal(100.0,
                GhostTrajectoryPolylineRenderer.ResolveAnchoredPointBasisUT(uts, -1, 3, 100.0), 10);
            Assert.Equal(100.0,
                GhostTrajectoryPolylineRenderer.ResolveAnchoredPointBasisUT(uts, 3, 3, 100.0), 10);
        }

        [Fact]
        public void AnchoredPointBasis_InertialEvaluationIsTimeConstant()
        {
            // The world azimuth GetWorldSurfacePosition renders is (longitude arg + the spin the
            // body accrued by liveUT). With the basis counter-rotation the spin term cancels
            // exactly: the anchored point's azimuth is the SAME at any live UT, so the anchor's
            // input endpoints — and with them the FromToRotation calibration — cannot drift with
            // the planet's rotation (the tracer-observed rotAngle 136.9->133.6 morph over ~200
            // game-s was exactly the body rotation rate).
            const double period = 21549.425; // Kerbin sidereal day
            const double basisUT = 5000.0;
            const double lon = 42.0;

            double azimuthAt(double liveUT) =>
                GhostTrajectoryPolylineRenderer.BodyFixedLongitudeAtUT(lon, basisUT, liveUT, period)
                + liveUT * 360.0 / period;

            double reference = azimuthAt(100000.0);
            Assert.Equal(reference, azimuthAt(100200.0), 6); // the tracer's ~200 game-s window
            Assert.Equal(reference, azimuthAt(100000.0 + period / 2.0), 6);
            Assert.Equal(reference, azimuthAt(2000000.0), 5);
        }

        [Fact]
        public void ConicAnchor_InertialRecapture_RunsOnlyOnAnchoredPath_SourceGate()
        {
            // Byte-identity pin for NON-anchored legs: the inertial re-capture
            // (ResolveAnchoredPointBasisUT inside TryAnchorLegToConicSeam) must sit AFTER the
            // seam-mismatch reject return, so a rejected / one-sided leg keeps the caller's live
            // body-fixed capture untouched (launch ascents and descents stay glued to the
            // rotating pad / landing site).
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string raw = SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Display", GhostTrajectoryPolylineRendererSourceFiles.Anchoring));
            string source = SourceScanText.StripCSharpComments(raw); // same length: one index serves both

            int method = source.IndexOf(
                "private static bool TryAnchorLegToConicSeam(", StringComparison.Ordinal);
            Assert.True(method >= 0, "TryAnchorLegToConicSeam must exist");

            int reject = raw.IndexOf(
                "return false; // leave the leg body-fixed", method, StringComparison.Ordinal);
            int recapture = source.IndexOf(
                "ResolveAnchoredPointBasisUT(", method, StringComparison.Ordinal);
            Assert.True(reject >= 0, "the seam-mismatch reject must keep its body-fixed comment");
            Assert.Equal("return false;", source.Substring(reject, "return false;".Length));
            Assert.True(recapture >= 0, "the anchored path must re-capture on the inertial basis");
            Assert.True(reject < recapture,
                "the inertial re-capture must run only AFTER the seam-mismatch reject, so "
                + "non-anchored legs keep the live body-fixed capture byte-identical");
        }

        // --- Pan-stability: WillLegDraw (FIX 1 decide-pass will-draw predicate) ---

        [Fact]
        public void WillLegDraw_ResolvedBodyTwoPoints_WillDraw()
        {
            // Mirrors TryDrawLeg's only non-degenerate early returns: body resolved + m>=2.
            Assert.True(GhostTrajectoryPolylineRenderer.WillLegDraw(2, true));
            Assert.True(GhostTrajectoryPolylineRenderer.WillLegDraw(200, true));
        }

        [Fact]
        public void WillLegDraw_FewerThanTwoPoints_WontDraw()
        {
            // Matches TryDrawLeg's `if (m < 2) return false`.
            Assert.False(GhostTrajectoryPolylineRenderer.WillLegDraw(1, true));
            Assert.False(GhostTrajectoryPolylineRenderer.WillLegDraw(0, true));
        }

        [Fact]
        public void WillLegDraw_BodyNotResolved_WontDraw()
        {
            // Matches the decide-pass body-null skip (the call site continues before reaching the draw).
            Assert.False(GhostTrajectoryPolylineRenderer.WillLegDraw(2, false));
            Assert.False(GhostTrajectoryPolylineRenderer.WillLegDraw(200, false));
        }

        // --- Pan-stability: IsHeadInInterLegGap (FIX 2 gap-vs-orbital-exit classifier) ---

        [Fact]
        public void IsHeadInInterLegGap_HeadInsideOverallSpan_True()
        {
            // Head between the first leg's start and the last leg's end (e.g. a connector/deorbit gap).
            Assert.True(GhostTrajectoryPolylineRenderer.IsHeadInInterLegGap(100.0, 500.0, 300.0));
        }

        [Fact]
        public void IsHeadInInterLegGap_HeadOnSpanBoundaries_True()
        {
            Assert.True(GhostTrajectoryPolylineRenderer.IsHeadInInterLegGap(100.0, 500.0, 100.0));
            Assert.True(GhostTrajectoryPolylineRenderer.IsHeadInInterLegGap(100.0, 500.0, 500.0));
        }

        [Fact]
        public void IsHeadInInterLegGap_HeadPastLastLeg_False()
        {
            // Genuine orbital-phase exit past the recorded legs: must fall through to the deep fallback.
            Assert.False(GhostTrajectoryPolylineRenderer.IsHeadInInterLegGap(100.0, 500.0, 600.0));
        }

        [Fact]
        public void IsHeadInInterLegGap_HeadBeforeFirstLeg_False()
        {
            Assert.False(GhostTrajectoryPolylineRenderer.IsHeadInInterLegGap(100.0, 500.0, 50.0));
        }

        // --- Pan-stability: TryHoldLastGood (FIX 2 held-position freshness bounds) ---

        [Fact]
        public void TryHoldLastGood_FreshNearUT_HoldsCachedPosition()
        {
            var pos = new Vector3(1f, 2f, 3f);
            GhostTrajectoryPolylineRenderer.SetLastGoodOnLineForTesting(
                "rec-hold", pos, headUT: 1000.0, frame: 100, legIndex: 2);

            // 1 frame later, head advanced 0.5s: within both bounds -> held.
            bool held = GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-hold", headUT: 1000.5, frame: 101, out Vector3 outPos, out int outLeg);

            Assert.True(held);
            Assert.Equal(pos, outPos);
            Assert.Equal(2, outLeg);
        }

        [Fact]
        public void TryHoldLastGood_NoCacheEntry_DeepFallback()
        {
            bool held = GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-absent", headUT: 1000.0, frame: 100, out _, out _);
            Assert.False(held);
        }

        [Fact]
        public void TryHoldLastGood_StaleByFrame_DeepFallback()
        {
            GhostTrajectoryPolylineRenderer.SetLastGoodOnLineForTesting(
                "rec-stale-frame", new Vector3(1f, 1f, 1f), headUT: 1000.0, frame: 100, legIndex: 0);

            // Just past the frame-age bound (MaxFrameAge + 1).
            int staleFrame = 100 + GhostTrajectoryPolylineRenderer.LastGoodMaxFrameAge + 1;
            bool held = GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-stale-frame", headUT: 1000.0, frame: staleFrame, out _, out _);
            Assert.False(held);

            // Exactly at the bound is still held.
            int edgeFrame = 100 + GhostTrajectoryPolylineRenderer.LastGoodMaxFrameAge;
            Assert.True(GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-stale-frame", headUT: 1000.0, frame: edgeFrame, out _, out _));
        }

        [Fact]
        public void TryHoldLastGood_StaleByHeadUT_DeepFallback()
        {
            GhostTrajectoryPolylineRenderer.SetLastGoodOnLineForTesting(
                "rec-stale-ut", new Vector3(1f, 1f, 1f), headUT: 1000.0, frame: 100, legIndex: 0);

            // Head advanced just past the UT-delta bound.
            double staleUT = 1000.0 + GhostTrajectoryPolylineRenderer.LastGoodMaxHeadUtDeltaSeconds + 0.1;
            bool held = GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-stale-ut", headUT: staleUT, frame: 101, out _, out _);
            Assert.False(held);

            // Exactly at the bound is still held (and works backwards in UT too).
            double edgeUT = 1000.0 + GhostTrajectoryPolylineRenderer.LastGoodMaxHeadUtDeltaSeconds;
            Assert.True(GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-stale-ut", headUT: edgeUT, frame: 101, out _, out _));
            Assert.True(GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-stale-ut", headUT: 1000.0 - GhostTrajectoryPolylineRenderer.LastGoodMaxHeadUtDeltaSeconds,
                frame: 101, out _, out _));
        }

        [Fact]
        public void TryHoldLastGood_ClearedByClear_DeepFallback()
        {
            GhostTrajectoryPolylineRenderer.SetLastGoodOnLineForTesting(
                "rec-cleared", new Vector3(1f, 1f, 1f), headUT: 1000.0, frame: 100, legIndex: 0);
            GhostTrajectoryPolylineRenderer.Clear();

            bool held = GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-cleared", headUT: 1000.0, frame: 100, out _, out _);
            Assert.False(held);
        }

        [Fact]
        public void TryHoldLastGood_ClearedByReleaseForRecording_DeepFallback()
        {
            GhostTrajectoryPolylineRenderer.SetLastGoodOnLineForTesting(
                "rec-released", new Vector3(1f, 1f, 1f), headUT: 1000.0, frame: 100, legIndex: 0);
            GhostTrajectoryPolylineRenderer.ReleaseForRecording("rec-released");

            bool held = GhostTrajectoryPolylineRenderer.TryHoldLastGoodForTesting(
                "rec-released", headUT: 1000.0, frame: 100, out _, out _);
            Assert.False(held);
        }

        // ====================================================================
        // Forward additive pass (Step 3, forward-trajectory-render plan)
        // ShouldDrawForwardLeg / BuildForwardArcKey / SelectForwardArcSegmentIndices
        // ====================================================================

        // A future leg overlapping the forward window (and NOT under the head) draws forward.
        [Fact]
        public void ShouldDrawForwardLeg_FutureLegOverlappingWindow_Draws()
        {
            // head at 50 (on the current element), window (40, 300]; a future leg [200,260] overlaps.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                legStartUT: 200.0, legEndUT: 260.0,
                forwardWindowStartUT: 40.0, forwardStopUT: 300.0, headUT: 50.0));
        }

        // The CURRENT leg (head inside its span) is drawn by the head-gated pass, never the forward pass.
        [Fact]
        public void ShouldDrawForwardLeg_CurrentLeg_NotForward()
        {
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                legStartUT: 40.0, legEndUT: 100.0,
                forwardWindowStartUT: 40.0, forwardStopUT: 300.0, headUT: 50.0));
        }

        // A leg entirely AFTER the forward stop is excluded (next-SOI / past full-loop element).
        [Fact]
        public void ShouldDrawForwardLeg_LegPastStop_NotDrawn()
        {
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                legStartUT: 320.0, legEndUT: 380.0,
                forwardWindowStartUT: 40.0, forwardStopUT: 300.0, headUT: 50.0));
        }

        // A leg entirely BEFORE the window (a completed past leg) is excluded.
        [Fact]
        public void ShouldDrawForwardLeg_PastLeg_NotDrawn()
        {
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                legStartUT: 0.0, legEndUT: 30.0,
                forwardWindowStartUT: 40.0, forwardStopUT: 300.0, headUT: 50.0));
        }

        // An empty forward range (stop <= windowStart, e.g. icon on a full-loop closed orbit) draws nothing.
        [Fact]
        public void ShouldDrawForwardLeg_EmptyRange_NeverDraws()
        {
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                legStartUT: 200.0, legEndUT: 260.0,
                forwardWindowStartUT: 40.0, forwardStopUT: 40.0, headUT: 50.0));
        }

        // The cache key changes on the SELECTED segment set or a re-aim window rollover (revised run rule:
        // keyed on the actual selected set, not currentElementIndex, since past arcs are now included).
        [Fact]
        public void BuildForwardArcKey_ChangesOnSelectedSetOrWindow()
        {
            var baseSet = new List<int> { 0, 2, 3 };
            string baseKey = GhostTrajectoryPolylineRenderer.BuildForwardArcKey(baseSet, 7);
            // Different selected set -> different key.
            Assert.NotEqual(baseKey, GhostTrajectoryPolylineRenderer.BuildForwardArcKey(new List<int> { 0, 2 }, 7));
            Assert.NotEqual(baseKey, GhostTrajectoryPolylineRenderer.BuildForwardArcKey(new List<int> { 0, 2, 4 }, 7));
            // Different re-aim window -> different key.
            Assert.NotEqual(baseKey, GhostTrajectoryPolylineRenderer.BuildForwardArcKey(baseSet, 8));
            // Same set + window -> stable key (cache hit; the selector emits ascending so order is stable).
            Assert.Equal(baseKey, GhostTrajectoryPolylineRenderer.BuildForwardArcKey(new List<int> { 0, 2, 3 }, 7));
            // Empty / null set -> stable sentinel key, distinct from any non-empty selection.
            string empty = GhostTrajectoryPolylineRenderer.BuildForwardArcKey(new List<int>(), 7);
            Assert.Equal(empty, GhostTrajectoryPolylineRenderer.BuildForwardArcKey(null, 7));
            Assert.NotEqual(baseKey, empty);
        }

        // The forward-arc selector excludes the CURRENT arc (head bracketing) so the stock current arc is
        // never double-drawn, and includes a later same-body above-surface transfer arc.
        [Fact]
        public void SelectForwardArcSegmentIndices_ExcludesCurrentArc_IncludesFutureArc()
        {
            var segs = new List<OrbitSegment>
            {
                CleanDunaSegment(0.0, 100.0),    // current: head brackets this
                CleanDunaSegment(100.0, 200.0),  // future arc (above surface)
            };
            // head=50 on seg 0; window (0, 200].
            var picked = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, forwardWindowStartUT: 0.0, forwardStopUT: 200.0, headUT: 50.0, surface: DunaSurface());
            Assert.Equal(new[] { 1 }, picked.ToArray());
        }

        // When no stock line draws the coast the head sits on (no map vessel can come, or its line
        // is held off this frame) the selector must include the current arc (predicted-tail render, R2).
        [Fact]
        public void SelectForwardArcSegmentIndices_IncludeCurrentArc_SelectsHeadSegment()
        {
            var segs = new List<OrbitSegment>
            {
                CleanDunaSegment(0.0, 100.0),    // current: head brackets this
                CleanDunaSegment(100.0, 200.0),  // future arc
            };
            var picked = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, forwardWindowStartUT: 0.0, forwardStopUT: 200.0, headUT: 50.0,
                surface: DunaSurface(), includeCurrentArc: true);
            Assert.Equal(new[] { 0, 1 }, picked.ToArray());
        }

        // Map icons step 9 (MAP-ICON-GROUND-ENDINGS) flipped the Destroyed / Landed / Splashed rows:
        // those endings now get a map vessel, so a pid of 0 is a vessel not made YET and its stock
        // line will draw the coast; only an ending the presence gate still refuses (a recovery)
        // leaves the current arc to this pass.
        [Theory]
        [InlineData(0u, TerminalState.Destroyed, false)]
        [InlineData(0u, TerminalState.Landed, false)]
        [InlineData(0u, TerminalState.Splashed, false)]
        [InlineData(0u, TerminalState.Recovered, true)]
        [InlineData(0u, TerminalState.Orbiting, false)]
        [InlineData(0u, TerminalState.SubOrbital, false)]
        [InlineData(4242u, TerminalState.Destroyed, false)]
        public void ShouldForwardDrawCurrentArc_OnlyWhenNoStockLineCanExist(
            uint ghostPid, TerminalState terminal, bool expected)
        {
            Assert.Equal(expected,
                GhostTrajectoryPolylineRenderer.ShouldForwardDrawCurrentArc(ghostPid, terminal));
        }

        [Fact]
        public void ShouldForwardDrawCurrentArc_NoTerminal_LeavesItToStock()
        {
            // An unfinished recording is map-presence eligible: a proto may still appear.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldForwardDrawCurrentArc(0u, null));
        }

        /// <summary>
        /// Map icons step 7: the current-arc key reads "the stock line is not shown this frame".
        /// No map vessel: shown never, but drawn only when no vessel can come (the ending gate).
        /// A map vessel: drawn exactly on a frame its stock line is not shown, whatever the ending.
        /// </summary>
        [Theory]
        [InlineData(0u, TerminalState.Destroyed, true, false)]   // step 9: a crash flight's vessel will come
        [InlineData(0u, TerminalState.Destroyed, false, false)]
        [InlineData(0u, TerminalState.Recovered, false, true)]   // no vessel can come
        [InlineData(0u, TerminalState.Orbiting, false, false)]
        [InlineData(0u, TerminalState.SubOrbital, true, false)]
        [InlineData(4242u, TerminalState.SubOrbital, true, false)]
        [InlineData(4242u, TerminalState.SubOrbital, false, true)]
        [InlineData(4242u, TerminalState.Orbiting, false, true)]
        [InlineData(4242u, TerminalState.Destroyed, true, false)]
        public void ShouldForwardDrawCurrentArc_ExactlyWhenTheStockLineIsNotShown(
            uint ghostPid, TerminalState terminal, bool stockLineShown, bool expected)
        {
            Assert.Equal(expected,
                GhostTrajectoryPolylineRenderer.ShouldForwardDrawCurrentArc(ghostPid, terminal, stockLineShown));
        }

        /// <summary>
        /// The draw pass reads the key from this frame's placement record: a ghost held off its
        /// conic (the stock line rule's underground hold, or any frame off the conic) draws its
        /// current arc; a Conic frame, or a ghost the pass did not see this frame, leaves it to stock.
        /// </summary>
        [Fact]
        public void ShouldForwardDrawCurrentArc_ReadsThisFramesPlacementRecord()
        {
            const uint pid = 91_007u;
            GhostIconPlacement.ResetForTesting();
            try
            {
                Assert.False(DrawKeyFromRecord(pid, 12));
                GhostIconPlacement.Record(new GhostIconPlacement
                {
                    Pid = pid, Frame = 12, Mode = GhostIconMode.Placed,
                    LineRule = GhostStockLineRule.HeldUnderground,
                });
                Assert.True(DrawKeyFromRecord(pid, 12));
                // A record of another frame is not this frame's.
                Assert.False(DrawKeyFromRecord(pid, 13));
                GhostIconPlacement.Record(new GhostIconPlacement
                {
                    Pid = pid, Frame = 13, Mode = GhostIconMode.Conic, LineRule = GhostStockLineRule.Clipped,
                });
                Assert.False(DrawKeyFromRecord(pid, 13));
                // A short orbit piece holds the stock line on a Conic frame: Parsek's line draws it.
                GhostIconPlacement.Record(new GhostIconPlacement
                {
                    Pid = pid, Frame = 14, Mode = GhostIconMode.Conic, LineRule = GhostStockLineRule.HeldShortPiece,
                });
                Assert.True(DrawKeyFromRecord(pid, 14));
            }
            finally
            {
                GhostIconPlacement.ResetForTesting();
            }
        }

        private static bool DrawKeyFromRecord(uint pid, int frame)
        {
            bool has = GhostIconPlacement.TryGetThisFrame(pid, frame, out GhostIconPlacement p);
            return GhostTrajectoryPolylineRenderer.ShouldForwardDrawCurrentArc(pid, null,
                GhostIconPlacement.IsStockLineShownByPlacement(has, p.Mode, p.LineRule));
        }

        [Theory]
        [InlineData(100.0, 200.0, 100.0, true)]
        [InlineData(100.0, 200.0, 150.0, true)]
        [InlineData(100.0, 200.0, 200.0, false)]
        [InlineData(100.0, 200.0, 99.9, false)]
        public void IsHeadOnArc_IsTheSelectionsHalfOpenCurrentTest(
            double start, double end, double head, bool expected)
        {
            Assert.Equal(expected, GhostTrajectoryPolylineRenderer.IsHeadOnArc(start, end, head));
            // The selection excludes exactly that arc when the current arc is not included.
            var segs = new List<OrbitSegment> { CleanDunaSegment(start, end) };
            var picked = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, forwardWindowStartUT: 0.0, forwardStopUT: 400.0, headUT: head,
                surface: DunaSurface(), includeCurrentArc: false);
            Assert.Equal(!expected, picked.Count == 1);
        }

        /// <summary>
        /// The run-arc site selects a map vessel's current arc and tags it for the draw pass, which
        /// reads this frame's placement record through the same key; the stay test's no-vessel read
        /// is unchanged.
        /// </summary>
        [Fact]
        public void RunArcs_TagTheCurrentArcForTheDrawPass()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(RepoRootForGates(), "Source", "Parsek", "Display",
                "GhostTrajectoryPolylineRenderer.cs")));
            Assert.Contains("uint currentArcPid = includeCurrentArc ? 0u : memberPid;", src);
            Assert.Contains("includeCurrentArc || currentArcPid != 0u,", src);
            Assert.Contains("uint pendingPid = DecidePendingCurrentArcPid(", src);
            Assert.Contains("currentArcPid = pendingPid,", src);
            Assert.Contains("if (!ShouldForwardDrawCurrentArc(fp.currentArcPid, null,", src);
            Assert.Matches(@"GhostIconPlacement\.IsStockLineShownByPlacement\(\s*hasPlacement, placement\.Mode, placement\.LineRule\)", src);
        }

        /// <summary>
        /// catches (todo MAP-TRANSFER-COAST-FORWARD-ARC-AFTER-ICONS-STEP7): the head's own arc of a
        /// map vessel counted in the run line's <c>runArcs+=</c> or clip-logged at selection, before
        /// the draw pass knows whether the stock line shows. The decide pass must skip both for it
        /// (after the pending add, before the clip log and the count) and the draw pass must log
        /// its clip only once it draws it.
        /// </summary>
        [Fact]
        public void RunArcs_TheHeadsOwnArcIsCountedAndClipLoggedOnlyWhenDrawn()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(RepoRootForGates(), "Source", "Parsek", "Display",
                "GhostTrajectoryPolylineRenderer.cs")));
            int pendingAdd = src.IndexOf("currentArcPid = pendingPid,", StringComparison.Ordinal);
            int skip = src.IndexOf("if (!decidedNow) continue;", StringComparison.Ordinal);
            int clip = src.IndexOf("LogForwardArcClipped(member.rec.RecordingId, cacheKey, a, fset.arcs[a], drawStart);",
                StringComparison.Ordinal);
            int count = src.IndexOf("frameForwardArcs++;", StringComparison.Ordinal);
            Assert.True(pendingAdd > 0 && skip > pendingAdd && clip > skip && count > clip,
                "pendingAdd=" + pendingAdd + " skip=" + skip + " clip=" + clip + " count=" + count);
            Assert.Contains("bool decidedNow = IsRunArcDecidedAtSelection(pendingPid);", src);
            // The draw pass logs the clip of the head's arc it draws on a held line.
            int drawDecide = src.IndexOf("if (!ShouldForwardDrawCurrentArc(fp.currentArcPid, null,", StringComparison.Ordinal);
            int drawClip = src.IndexOf("LogForwardArcClipped(fp.memberRecordingId, fp.arcCacheKey, fp.arcIndex, arc,",
                StringComparison.Ordinal);
            Assert.True(drawDecide > 0 && drawClip > drawDecide, "drawDecide=" + drawDecide + " drawClip=" + drawClip);
        }

        /// <summary>
        /// The mirror of todo MAP-TRANSFER-COAST-FORWARD-ARC-AFTER-ICONS-STEP7, step 7's purpose
        /// kept: the head's arc of a map vessel still waits in the draw pass, and a conic whose low
        /// point is under the ground with no clip this frame (line rule held-underground, the frame
        /// off the conic) gets it drawn by the forward pass; a conic above the surface or clipped
        /// leaves it to the stock line.
        /// </summary>
        [Fact]
        public void HeadArcOfAMapVessel_DrawnOnlyWhenTheLineRuleHoldsTheStockLine()
        {
            const uint pid = 91_011u;
            uint pending = GhostTrajectoryPolylineRenderer.DecidePendingCurrentArcPid(pid, 100.0, 200.0, 150.0);
            Assert.Equal(pid, pending);
            Assert.False(GhostTrajectoryPolylineRenderer.IsRunArcDecidedAtSelection(pending));

            GhostStockLineRule under = GhostIconPlacement.ResolveLineRule(
                conicBranch: true, lowPointAboveSurface: false, clipThisFrame: false);
            Assert.Equal(GhostStockLineRule.HeldUnderground, under);
            Assert.False(GhostIconPlacement.IsConicAfterLineRule(true, under));
            GhostStockLineRule above = GhostIconPlacement.ResolveLineRule(true, true, false);
            GhostStockLineRule clipped = GhostIconPlacement.ResolveLineRule(true, false, true);
            Assert.True(GhostIconPlacement.IsConicAfterLineRule(true, above));
            Assert.True(GhostIconPlacement.IsConicAfterLineRule(true, clipped));

            GhostIconPlacement.ResetForTesting();
            try
            {
                GhostIconPlacement.Record(new GhostIconPlacement
                {
                    Pid = pid, Frame = 30, Mode = GhostIconMode.Placed, LineRule = under,
                });
                Assert.True(DrawKeyFromRecord(pending, 30));
                GhostIconPlacement.Record(new GhostIconPlacement
                {
                    Pid = pid, Frame = 31, Mode = GhostIconMode.Conic, LineRule = above,
                });
                Assert.False(DrawKeyFromRecord(pending, 31));
                GhostIconPlacement.Record(new GhostIconPlacement
                {
                    Pid = pid, Frame = 32, Mode = GhostIconMode.Conic, LineRule = clipped,
                });
                Assert.False(DrawKeyFromRecord(pending, 32));
            }
            finally
            {
                GhostIconPlacement.ResetForTesting();
            }
        }

        /// <summary>
        /// catches (todo MAP-TRANSFER-COAST-FORWARD-ARC-AFTER-ICONS-STEP7): the pending pid and the
        /// decide-time count. Only the head's arc of a member with a map vessel waits on the draw
        /// pass; an arc ahead, and the head's arc of a member with no map vessel (pid 0 at
        /// selection), are run arcs decided at selection.
        /// </summary>
        [Theory]
        [InlineData(42u, 100.0, 200.0, 150.0, 42u, false)]
        [InlineData(42u, 100.0, 200.0, 100.0, 42u, false)]
        [InlineData(42u, 200.0, 300.0, 150.0, 0u, true)]
        [InlineData(42u, 100.0, 200.0, 200.0, 0u, true)]
        [InlineData(0u, 100.0, 200.0, 150.0, 0u, true)]
        public void DecidePendingCurrentArcPid_OnlyTheHeadsArcOfAMapVesselWaits(
            uint currentArcPid, double start, double end, double head, uint expectedPid, bool decidedAtSelection)
        {
            uint pending = GhostTrajectoryPolylineRenderer.DecidePendingCurrentArcPid(currentArcPid, start, end, head);
            Assert.Equal(expectedPid, pending);
            Assert.Equal(decidedAtSelection, GhostTrajectoryPolylineRenderer.IsRunArcDecidedAtSelection(pending));
        }

        private static string RepoRootForGates()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts")) && Directory.Exists(Path.Combine(dir, "Source")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }

        // A below-surface descent segment is NOT selected as a forward ARC (it draws as a forward LEG B').
        [Fact]
        public void SelectForwardArcSegmentIndices_BelowSurfaceSegment_ExcludedFromArcs()
        {
            var segs = new List<OrbitSegment>
            {
                CleanDunaSegment(0.0, 100.0),       // current
                DegenerateDunaSegment(100.0, 200.0) // below-surface descent -> leg, not arc
            };
            var picked = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, forwardWindowStartUT: 0.0, forwardStopUT: 200.0, headUT: 50.0, surface: DunaSurface());
            Assert.Empty(picked);
        }

        // An empty forward range selects no arcs.
        [Fact]
        public void SelectForwardArcSegmentIndices_EmptyRange_SelectsNothing()
        {
            var segs = new List<OrbitSegment>
            {
                CleanDunaSegment(0.0, 100.0),
                CleanDunaSegment(100.0, 200.0),
            };
            var picked = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, forwardWindowStartUT: 0.0, forwardStopUT: 0.0, headUT: 50.0, surface: DunaSurface());
            Assert.Empty(picked);
        }

        // The hot-path buffer overload (forward-render review finding) clears-and-fills a reused scratch
        // list with the SAME selection as the allocating overload, so the per-frame List<int> alloc is gone
        // without changing which segments are picked. Reusing the buffer across calls never carries stale
        // indices (Clear() runs first), even when a later call selects fewer or zero arcs.
        [Fact]
        public void SelectForwardArcSegmentIndices_BufferOverload_ClearsAndFills_SameAsAllocating()
        {
            var segs = new List<OrbitSegment>
            {
                CleanDunaSegment(0.0, 100.0),    // current: head brackets this
                CleanDunaSegment(100.0, 200.0),  // future arc (above surface)
            };
            var scratch = new List<int> { 99, 98 }; // pre-seeded stale entries that MUST be cleared
            GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, forwardWindowStartUT: 0.0, forwardStopUT: 200.0, headUT: 50.0,
                surface: DunaSurface(), indices: scratch);
            Assert.Equal(new[] { 1 }, scratch.ToArray()); // stale 99/98 gone, only the future arc kept

            // Re-fill the SAME buffer with an empty-range call: it must come back empty (no leftover).
            GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, forwardWindowStartUT: 0.0, forwardStopUT: 0.0, headUT: 50.0,
                surface: DunaSurface(), indices: scratch);
            Assert.Empty(scratch);

            // A null buffer is tolerated (no throw); a null segment list clears the buffer.
            GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                null, 0.0, 200.0, 50.0, DunaSurface(), null);
            var scratch2 = new List<int> { 7 };
            GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                null, 0.0, 200.0, 50.0, DunaSurface(), scratch2);
            Assert.Empty(scratch2);
        }

        // ====================================================================
        // Chain-aware run membership (playtest-4 chain-boundary fix)
        // CollectChainRunMembers
        // ====================================================================

        private static Recording MakeChainMember(string id, string chainId, double startUT)
        {
            var rec = new Recording { RecordingId = id, ChainId = chainId };
            rec.Points.Add(MakePoint(startUT, 0.0, 0.0, 70.0));
            rec.Points.Add(MakePoint(startUT + 100.0, 0.0, 0.0, 100.0));
            return rec;
        }

        // A standalone (non-chain) recording collects as a single member carrying its committed index:
        // byte-identical to the pre-chain forward pass.
        [Fact]
        public void CollectChainRunMembers_StandaloneRecording_SingleMember()
        {
            var rec = MakeChainMember("rec-solo", chainId: null, startUT: 100.0);
            var committed = new List<Recording> { MakeChainMember("rec-other", null, 0.0), rec };
            var members = new List<(int index, Recording rec)>();

            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, rec, 1, members);

            Assert.Single(members);
            Assert.Equal(1, members[0].index);
            Assert.Same(rec, members[0].rec);
        }

        // Chain members are collected from the committed list regardless of committed ORDER, returned
        // sorted by StartUT (the shared recorded-UT axis the run window is computed on), each carrying
        // its own committed index (the resolver key for ResolveEffectiveMapOrbitSegments).
        [Fact]
        public void CollectChainRunMembers_ChainMembers_SortedByStartUT_OthersExcluded()
        {
            const string chain = "chain-a";
            var launch = MakeChainMember("rec-launch", chain, startUT: 100.0);
            var middle = MakeChainMember("rec-middle", chain, startUT: 300.0);
            var tail = MakeChainMember("rec-tail", chain, startUT: 600.0);
            var otherChain = MakeChainMember("rec-other-chain", "chain-b", startUT: 200.0);
            var standalone = MakeChainMember("rec-standalone", null, startUT: 400.0);
            // Committed order deliberately scrambled relative to time order.
            var committed = new List<Recording> { tail, standalone, launch, otherChain, middle };
            var members = new List<(int index, Recording rec)>();

            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, middle, 4, members);

            Assert.Equal(3, members.Count);
            Assert.Same(launch, members[0].rec);
            Assert.Same(middle, members[1].rec);
            Assert.Same(tail, members[2].rec);
            // Committed indices preserved per member.
            Assert.Equal(2, members[0].index);
            Assert.Equal(4, members[1].index);
            Assert.Equal(0, members[2].index);
        }

        // A descent-trigger member is excluded from the chain run: it renders ONLY via its own trigger-gated
        // primary pass, so the run must not draw its body-fixed descent leg on the loop clock (the descent-line-
        // on-the-loiter desync). The non-descent siblings still run.
        [Fact]
        public void CollectChainRunMembers_DescentMember_ExcludedFromRun()
        {
            const string chain = "chain-d";
            var launch = MakeChainMember("rec-launch", chain, startUT: 100.0);   // committed index 2
            var middle = MakeChainMember("rec-middle", chain, startUT: 300.0);   // committed index 4
            var descent = MakeChainMember("rec-descent", chain, startUT: 600.0); // committed index 0 (descent member)
            var committed = new List<Recording> { descent, MakeChainMember("x", null, 0.0), launch, MakeChainMember("y", "z", 0.0), middle };
            var members = new List<(int index, Recording rec)>();

            // A re-aim unit whose descent set = committed index 0 (the descent recording).
            var plan = new Parsek.Reaim.ReaimMissionPlan { Supported = true };
            var sched = new Parsek.Reaim.ReaimWindowPlanner.ReaimWindowSchedule { Valid = true };
            var unit = new Parsek.GhostPlaybackLogic.LoopUnit(
                2, new[] { 0, 2, 4 }, 0.0, 1000.0, 2000.0, 0.0, 2000.0, null, null, plan, sched,
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: double.NaN, launchHoldEngaged: false, recordedSoiExitUT: double.NaN,
                descentMemberIndices: new[] { 0 }, recordedDeorbitUT: 500.0, descentEndUT: 600.0,
                destinationBodyRotationPeriodSeconds: 65517.86, loiterPeriodSeconds: 4000.0, captureShiftSeconds: -100000.0);
            var units = new Parsek.GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, Parsek.GhostPlaybackLogic.LoopUnit> { { 2, unit } },
                new Dictionary<int, int> { { 0, 2 }, { 2, 2 }, { 4, 2 } });

            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, middle, 4, members, units);

            // The descent member (index 0) is gone; launch + middle remain (sorted by StartUT).
            Assert.Equal(2, members.Count);
            Assert.Same(launch, members[0].rec);
            Assert.Same(middle, members[1].rec);
            Assert.DoesNotContain(members, m => ReferenceEquals(m.rec, descent));

            // Without the loop-unit set (null), the descent member is NOT excluded (byte-identical to before).
            var membersUngated = new List<(int index, Recording rec)>();
            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, middle, 4, membersUngated);
            Assert.Equal(3, membersUngated.Count);
        }

        // Builds a re-aim LoopUnit + set whose descent member set is the given committed indices, owner=2.
        private static Parsek.GhostPlaybackLogic.LoopUnitSet MakeDescentUnitSet(
            int[] descentIndices, int[] memberIndices, int transferMemberIndex = -1)
        {
            var plan = new Parsek.Reaim.ReaimMissionPlan { Supported = true };
            var sched = new Parsek.Reaim.ReaimWindowPlanner.ReaimWindowSchedule { Valid = true };
            var unit = new Parsek.GhostPlaybackLogic.LoopUnit(
                2, memberIndices, 0.0, 1000.0, 2000.0, 0.0, 2000.0, null, null, plan, sched,
                loiterCuts: null, arrivalHoldSeconds: 0.0, arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: double.NaN, launchHoldEngaged: false, recordedSoiExitUT: double.NaN,
                descentMemberIndices: descentIndices, recordedDeorbitUT: 500.0, descentEndUT: 600.0,
                destinationBodyRotationPeriodSeconds: 65517.86, loiterPeriodSeconds: 4000.0, captureShiftSeconds: -100000.0,
                transferMemberIndex: transferMemberIndex);
            var ownerByIndex = new Dictionary<int, int>();
            foreach (int mi in memberIndices) ownerByIndex[mi] = 2;
            return new Parsek.GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, Parsek.GhostPlaybackLogic.LoopUnit> { { 2, unit } }, ownerByIndex);
        }

        // DEFECT 2 regression: a chain=none descent member passed as `rec` itself must NOT be re-added.
        // CollectChainRunMembers' non-chain direct-add path (and the empty-members defensive fallback) bypass
        // the chain-member exclusion loop, so a standalone (chain=none) descent member used to leak back into
        // the run and draw its descent leg on the visible member's loop-clock head. The fix leaves the member
        // set EMPTY for it (its descent line comes only from its own trigger-gated primary pass).
        [Fact]
        public void CollectChainRunMembers_NonChainDescentMemberAsRec_NotReAdded()
        {
            // committed index 0 = a standalone (chain=none) descent member.
            var descent = MakeChainMember("rec-descent-standalone", chainId: null, startUT: 600.0);
            var committed = new List<Recording> { descent, MakeChainMember("x", null, 0.0) };
            // Descent set = committed index 0; member set includes it (owner=2 is unrelated here).
            var units = MakeDescentUnitSet(new[] { 0 }, new[] { 0, 2 });

            var members = new List<(int index, Recording rec)> { (9, descent) }; // stale entry must clear
            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, descent, 0, members, units);

            // The standalone descent member is fully excluded -> empty run (no leg/arc/bridge draws for it).
            Assert.Empty(members);

            // Without the loop-unit set the standalone member still collects as a single member (unchanged).
            var ungated = new List<(int index, Recording rec)>();
            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, descent, 0, ungated);
            Assert.Single(ungated);
            Assert.Same(descent, ungated[0].rec);
        }

        // A NON-descent standalone recording is unaffected by the descent guard (still a single-member run).
        [Fact]
        public void CollectChainRunMembers_NonChainNonDescentMember_StillSingleMember()
        {
            var visible = MakeChainMember("rec-visible-standalone", chainId: null, startUT: 600.0);
            var committed = new List<Recording> { visible, MakeChainMember("x", null, 0.0) };
            // Descent set = committed index 1 (NOT index 0); index 0 is the visible member.
            var units = MakeDescentUnitSet(new[] { 1 }, new[] { 0, 1 });

            var members = new List<(int index, Recording rec)>();
            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, visible, 0, members, units);

            Assert.Single(members);
            Assert.Same(visible, members[0].rec);
        }

        // The IsDescentTriggerMember seam (shared by the three forward-run exclusion sites) truth table.
        [Fact]
        public void IsDescentTriggerMember_TruthTable()
        {
            var units = MakeDescentUnitSet(new[] { 0 }, new[] { 0, 2 });

            // index 0 is the descent member -> true.
            Assert.True(GhostTrajectoryPolylineRenderer.IsDescentTriggerMember(0, units));
            // index 2 is a unit member but NOT in the descent set -> false.
            Assert.False(GhostTrajectoryPolylineRenderer.IsDescentTriggerMember(2, units));
            // index 5 is not a member at all -> false.
            Assert.False(GhostTrajectoryPolylineRenderer.IsDescentTriggerMember(5, units));
            // null loop-unit set -> false (byte-identical no-trigger path).
            Assert.False(GhostTrajectoryPolylineRenderer.IsDescentTriggerMember(0, null));

            // A unit with NO descent trigger -> false even for a member index.
            var noTrigger = new Parsek.GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, Parsek.GhostPlaybackLogic.LoopUnit>
                {
                    { 2, new Parsek.GhostPlaybackLogic.LoopUnit(2, new[] { 0, 2 }, 0.0, 1000.0, 2000.0, 0.0) }
                },
                new Dictionary<int, int> { { 0, 2 }, { 2, 2 } });
            Assert.False(GhostTrajectoryPolylineRenderer.IsDescentTriggerMember(0, noTrigger));
        }

        // Clamp B: the forward-run window's chainDataEndUT is capped at the SHIFTED parking-conic end
        // (RecordedDeorbitUT + CaptureShiftSeconds) for the NON-descent transfer member of a descent-trigger
        // unit, so once the loiter icon passes the shifted conic the past-end run no longer paints the member's
        // own unshifted recorded approach tail + captureShift-gap bridge. MakeDescentUnitSet sets
        // recordedDeorbitUT = 500, captureShiftSeconds = -100000 (shifted conic end = -99500), descent set = {0},
        // owner/member 2 = the non-descent transfer member.
        [Fact]
        public void ClampChainDataEndForDescentTransfer_CapsTransferMemberAtShiftedConicEnd()
        {
            const double shiftedConicEnd = 500.0 + (-100000.0); // recordedDeorbit + captureShift = -99500
            var units = MakeDescentUnitSet(new[] { 0 }, new[] { 0, 2 }, transferMemberIndex: 2);

            // index 2 = the destination transfer member, window end PAST the shifted conic end -> clamped down to it.
            double clamped = GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(
                600_000.0, 2, units);
            Assert.Equal(shiftedConicEnd, clamped, 6);

            // A window already at/before the shifted conic end is untouched (no upward clamp).
            double below = GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(
                shiftedConicEnd - 1000.0, 2, units);
            Assert.Equal(shiftedConicEnd - 1000.0, below, 6);
        }

        [Fact]
        public void ClampChainDataEndForDescentTransfer_UnchangedWhenGuardFalse()
        {
            const double endUT = 600_000.0;
            var units = MakeDescentUnitSet(new[] { 0 }, new[] { 0, 2 }, transferMemberIndex: 2);

            // index 0 is NOT the destination transfer member (it is a descent member) -> excluded by the guard,
            // returned unchanged (its descent line comes only from its own trigger-gated pass, not this clamp).
            Assert.Equal(endUT,
                GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(endUT, 0, units), 6);

            // index 5 is not a member at all -> unchanged.
            Assert.Equal(endUT,
                GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(endUT, 5, units), 6);

            // null loop-unit set -> unchanged (byte-identical no-trigger path).
            Assert.Equal(endUT,
                GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(endUT, 2, null), 6);

            // A unit with NO descent trigger -> unchanged even for the transfer member index.
            var noTrigger = new Parsek.GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, Parsek.GhostPlaybackLogic.LoopUnit>
                {
                    { 2, new Parsek.GhostPlaybackLogic.LoopUnit(2, new[] { 0, 2 }, 0.0, 1000.0, 2000.0, 0.0) }
                },
                new Dictionary<int, int> { { 0, 2 }, { 2, 2 } });
            Assert.Equal(endUT,
                GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(endUT, 2, noTrigger), 6);
        }

        // Clamp B is narrowed to the EXACT destination transfer member (TransferMemberIndex): a non-descent
        // RIDE-ALONG member in a different/unshifted frame (member 3 here, the member-40 Kerbin-probe analogue) is
        // NOT clamped - its forward-render window must not be clipped at the TRANSFER member's shifted conic end.
        // The old "every non-descent member" gate (!IsDescentTriggerMember) wrongly clamped it.
        [Fact]
        public void ClampChainDataEndForDescentTransfer_RideAlongMemberNotClamped()
        {
            const double shiftedConicEnd = 500.0 + (-100000.0); // the transfer member's shifted conic end
            // members = {0 descent, 2 transfer, 3 ride-along}; transfer = 2.
            var units = MakeDescentUnitSet(new[] { 0 }, new[] { 0, 2, 3 }, transferMemberIndex: 2);

            // Sanity: the transfer member (2) IS clamped down to the shifted conic end.
            Assert.Equal(shiftedConicEnd,
                GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(600_000.0, 2, units), 6);
            // The ride-along (3) - a non-descent, non-transfer member - is NOT clamped (unchanged), even with a
            // window end far past the transfer member's shifted conic end.
            Assert.Equal(600_000.0,
                GhostTrajectoryPolylineRenderer.ClampChainDataEndForDescentTransfer(600_000.0, 3, units), 6);
        }

        // A chain recording missing from the committed list (detached caller input) falls back to the
        // single-member run instead of an empty member set (the pass must still draw something).
        [Fact]
        public void CollectChainRunMembers_ChainRecordingNotInCommitted_FallsBackToSelf()
        {
            var rec = MakeChainMember("rec-detached", "chain-x", startUT: 100.0);
            var committed = new List<Recording> { MakeChainMember("rec-unrelated", null, 0.0) };
            var members = new List<(int index, Recording rec)>();

            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(committed, rec, 7, members);

            Assert.Single(members);
            Assert.Equal(7, members[0].index);
            Assert.Same(rec, members[0].rec);
        }

        // Null committed list / null rec are tolerated (single-member fallback / empty fill).
        [Fact]
        public void CollectChainRunMembers_NullInputs_Tolerated()
        {
            var rec = MakeChainMember("rec-null-committed", "chain-y", startUT: 100.0);
            var members = new List<(int index, Recording rec)> { (9, rec) }; // stale entry must clear

            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(null, rec, 3, members);
            Assert.Single(members);
            Assert.Equal(3, members[0].index);

            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(
                new List<Recording>(), null, 0, members);
            Assert.Empty(members);

            // Null scratch tolerated (no throw).
            GhostTrajectoryPolylineRenderer.CollectChainRunMembers(null, rec, 0, null);
        }

        // The playtest-4 scenario at the window level: the LAUNCH chain member carries ZERO
        // OrbitSegments (handoff below orbit), the NEXT member carries the suborbital ascent conic +
        // the full-loop parking ellipse. Computed over the CONCATENATED chain segments, the run window
        // spans from the trajectory start (-inf: the launch leg is included) up to the ellipse start -
        // both while the icon still rides the launch leg AND after the handoff - so the composite
        // pad-to-ellipse line draws as one run. Per-member windows could not do this: the launch member
        // alone has no segments (no run at all), and the next member alone cannot reach the launch leg.
        [Fact]
        public void ChainConcatenatedWindow_LaunchMemberInheritsRunFromNextMember()
        {
            // Next member's effective segments (the launch member contributes none).
            double muKerbin = 3.5316e12;
            var ascentConic = new OrbitSegment
            {
                startUT = 500.0, endUT = 900.0, bodyName = "Kerbin",
                eccentricity = 0.4, semiMajorAxis = 500000.0
            };
            // Parking ellipse spanning >= one period (full loop): T(700km, Kerbin) ~ 5240s.
            var parkingEllipse = new OrbitSegment
            {
                startUT = 900.0, endUT = 11000.0, bodyName = "Kerbin",
                eccentricity = 0.001, semiMajorAxis = 700000.0
            };
            var concat = new List<OrbitSegment> { ascentConic, parkingEllipse };
            Func<string, double> mu = _ => muKerbin;

            // Icon on the LAUNCH leg (before the first conic): run reaches back to -inf (launch leg
            // included) and stops at the ellipse start.
            var preHandoff = ForwardRenderWindow.ComputeForwardWindow(concat, 200.0, mu);
            Assert.True(preHandoff.HasForwardRange);
            Assert.Equal(double.NegativeInfinity, preHandoff.RunStartUT);
            Assert.Equal(900.0, preHandoff.StopUT);
            // The launch member's ascent leg [100,450] overlaps the run and is the CURRENT head leg ->
            // drawn by the head-gated pass, not the forward pass.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                100.0, 450.0, preHandoff.RunStartUT, preHandoff.StopUT, headUT: 200.0));
            // The next member's coast leg [600,700] is a run leg already pre-handoff.
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                600.0, 700.0, preHandoff.RunStartUT, preHandoff.StopUT, headUT: 200.0));

            // After the handoff (icon on the next member's ascent conic), the LAUNCH member's leg
            // still overlaps the run window (no longer under the head)...
            var postHandoff = ForwardRenderWindow.ComputeForwardWindow(concat, 600.0, mu);
            Assert.True(postHandoff.HasForwardRange);
            Assert.Equal(double.NegativeInfinity, postHandoff.RunStartUT);
            Assert.Equal(900.0, postHandoff.StopUT);
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                100.0, 450.0, postHandoff.RunStartUT, postHandoff.StopUT, headUT: 600.0));
            // ...but the body-fixed hide rule (playtest 5) DROPS it from the persistent run: the launch
            // member carries no conics, so the leg is not conic-anchorable and would rotate with the
            // planet against the inertial arcs (the observed gap-then-overlap sweep). It draws only
            // while the icon rides it (head-gated pass).
            Assert.False(GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(
                new List<OrbitSegment>(), "Kerbin", 100.0, 450.0));

            // Icon ON the parking ellipse: the run clears (stock draws the repeating ellipse) - the
            // launch leg clears with it, matching the reset-at-boundary rule.
            var onEllipse = ForwardRenderWindow.ComputeForwardWindow(concat, 1000.0, mu);
            Assert.False(onEllipse.HasForwardRange);
        }

        // ====================================================================
        // Body-fixed run-leg hide (playtest-5 rule)
        // IsRunLegAnchorCandidate
        // ====================================================================

        // A vacuum-maneuver leg bracketed by a same-body conic on BOTH sides (the escape burn / orbit
        // raise) is conic-anchorable: it participates in the persistent run (drawn in the inertial frame).
        [Fact]
        public void IsRunLegAnchorCandidate_BothSideBracket_True()
        {
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 0.0, endUT = 100.0, bodyName = "Kerbin", semiMajorAxis = 700000.0 },
                new OrbitSegment { startUT = 160.0, endUT = 400.0, bodyName = "Kerbin", semiMajorAxis = 900000.0 },
            };
            Assert.True(GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(
                segs, "Kerbin", legStartUT: 100.0, legEndUT: 160.0));
        }

        // A launch ascent (after-only bracket) stays body-fixed -> NOT a persistent run leg.
        [Fact]
        public void IsRunLegAnchorCandidate_AscentAfterOnly_False()
        {
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 200.0, endUT = 500.0, bodyName = "Kerbin", semiMajorAxis = 700000.0 },
            };
            Assert.False(GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(
                segs, "Kerbin", legStartUT: 50.0, legEndUT: 200.0));
        }

        // A descent-to-surface (before-only bracket) stays body-fixed -> NOT a persistent run leg.
        [Fact]
        public void IsRunLegAnchorCandidate_DescentBeforeOnly_False()
        {
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 0.0, endUT = 300.0, bodyName = "Duna", semiMajorAxis = 400000.0 },
            };
            Assert.False(GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(
                segs, "Duna", legStartUT: 300.0, legEndUT: 380.0));
        }

        // No conics at all (the launch chain segment, atmospheric-only recordings) -> body-fixed only.
        [Fact]
        public void IsRunLegAnchorCandidate_NoConics_False()
        {
            Assert.False(GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(
                new List<OrbitSegment>(), "Kerbin", 100.0, 200.0));
            Assert.False(GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(
                null, "Kerbin", 100.0, 200.0));
        }

        // Conics of a DIFFERENT body never bracket (the lookup is same-body by contract).
        [Fact]
        public void IsRunLegAnchorCandidate_OtherBodyConics_False()
        {
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 0.0, endUT = 100.0, bodyName = "Mun", semiMajorAxis = 300000.0 },
                new OrbitSegment { startUT = 160.0, endUT = 400.0, bodyName = "Mun", semiMajorAxis = 300000.0 },
            };
            Assert.False(GhostTrajectoryPolylineRenderer.IsRunLegAnchorCandidate(
                segs, "Kerbin", legStartUT: 100.0, legEndUT: 160.0));
        }

        // ====================================================================
        // Seam bridge (playtest-6): TryBuildSeamBridgeLocalPoints /
        // SeamBridgeAngleRad / SelectBridgeArcIndex
        // ====================================================================

        // Helper: rotate v about the +Z axis by angle (radians) - the synthetic "planet spin".
        private static Vector3d RotZ(Vector3d v, double angle)
        {
            double c = System.Math.Cos(angle), s = System.Math.Sin(angle);
            return new Vector3d(v.x * c - v.y * s, v.x * s + v.y * c, v.z);
        }

        // Synthetic arc B: a gentle curve in the XY plane starting on +X at radius 700 km.
        private static Vector3d[] MakeArcPoints(int count, double radius)
        {
            var pts = new Vector3d[count];
            for (int i = 0; i < count; i++)
            {
                double sweep = 0.002 * i; // ~0.11 deg per sample, a slow prograde arc
                pts[i] = RotZ(new Vector3d(radius, 0, 0), sweep) * (1.0 + 0.0005 * i);
            }
            return pts;
        }

        // Circle tangent at sample i of MakeArcPoints (prograde about +Z), unit length.
        private static Vector3d ArcTangent(Vector3d[] arc, int i)
        {
            int lo = System.Math.Max(i - 1, 0), hi = System.Math.Min(i + 1, arc.Length - 1);
            Vector3d d = arc[hi] - arc[lo];
            return d / d.magnitude;
        }

        [Fact]
        public void SeamBridge_EndpointsExact()
        {
            // endA = B's first sample rotated back by 10 deg about Z and 2% closer to the body: the
            // curve must START exactly on endA and END exactly on B's join sample.
            var arc = MakeArcPoints(80, 700000.0);
            const double seamAngle = 10.0 * System.Math.PI / 180.0;
            Vector3d endA = RotZ(arc[0], -seamAngle) * 0.98;
            const int join = 40;
            const int segs = 60;
            var outPts = new Vector3d[segs + 1];

            bool ok = GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                endA, RotZ(ArcTangent(arc, 0), -seamAngle), arc[join], ArcTangent(arc, join),
                floorRadius: 600000.0, segments: segs, outPoints: outPts, tangentScale: out double scale);

            Assert.True(ok);
            Assert.True(scale > 0.0);
            Assert.True((outPts[0] - endA).magnitude < 1e-6,
                "bridge start must land on the leg end (off by " + (outPts[0] - endA).magnitude + " m)");
            Assert.True((outPts[segs] - arc[join]).magnitude < 1e-6,
                "bridge end must land on B's join sample (off by " + (outPts[segs] - arc[join]).magnitude + " m)");
        }

        // === Small-gap bridge (launch->escape seam render) ===
        // The sub-5-deg launch-aligned ascent->escape gap used to be a straight chord because the
        // fixed merge slice bulged 200-370 km. The smooth curve's length now scales with the gap,
        // so a small gap draws a short curve that stays close to its chord.

        [Fact]
        public void SeamBridgeCurve_SmallGap_ShortAndNoBulge()
        {
            const double r = 700000.0;
            var arc = MakeArcPoints(80, r);
            // 2 deg behind the conic seam (a ~24 km gap): the join length scales with the gap.
            Vector3d endA = RotZ(arc[0], -2.0 * System.Math.PI / 180.0);
            double gap = (arc[0] - endA).magnitude;
            double joinLen = GhostTrajectoryPolylineRenderer.ComputeBridgeJoinLength(gap, r, 0.0, double.NaN);
            Assert.Equal(GhostTrajectoryPolylineRenderer.BridgeJoinGapFactor * gap, joinLen, 6);
            int join = GhostTrajectoryPolylineRenderer.ResolveBridgeJoinIndex(arc, 60, joinLen);
            Assert.InRange(join, 1, 60);
            var outPts = new Vector3d[61];
            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                endA, ArcTangent(arc, 0), arc[join], ArcTangent(arc, join), 600000.0, 60, outPts, out _));
            double chord = (outPts[60] - outPts[0]).magnitude;
            Assert.True(chord < 6.0 * gap, "a small gap must draw a short bridge (chord " + chord + " m)");
            // Following the conic's own curvature: the curve's sag off its chord stays a small
            // fraction of the chord (a circular arc over the same span sags chord^2 / 8r).
            double dev = GhostTrajectoryPolylineRenderer.MaxChordDeviation(outPts, 61);
            Assert.True(dev < chord * 0.05, "no bulge: deviation " + dev + " m over a " + chord + " m chord");
        }

        [Fact]
        public void SeamBridgeCurve_IsScaleInvariant()
        {
            // The draw builds in scaled space; the same curve in metres scaled down must match.
            var arc = MakeArcPoints(80, 700000.0);
            Vector3d endA = RotZ(arc[0], -0.1) * 0.99;
            var metres = new Vector3d[61];
            var scaled = new Vector3d[61];
            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                endA, ArcTangent(arc, 0), arc[30], ArcTangent(arc, 30), 600000.0, 60, metres, out _));
            const double k = 1.0 / 6000.0;
            Assert.True(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                endA * k, ArcTangent(arc, 0), arc[30] * k, ArcTangent(arc, 30), 600000.0 * k, 60, scaled, out _));
            for (int i = 0; i <= 60; i++)
                Assert.True((scaled[i] - metres[i] * k).magnitude < 1e-6, "point " + i + " not scale-invariant");
        }

        [Fact]
        public void SeamBridgeCurve_DegenerateInputs_ReturnFalse()
        {
            Vector3d a = new Vector3d(700000.0, 0, 0), b = new Vector3d(690000, 60000, 0);
            Vector3d ty = new Vector3d(0, 1, 0);
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(a, ty, b, ty, 0, 60, null, out _));
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(a, ty, b, ty, 0, 0, new Vector3d[61], out _));
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(a, ty, b, ty, 0, 60, new Vector3d[10], out _));
        }

        [Fact]
        public void ClassifySeamBridge_ThreeBands()
        {
            double deg = System.Math.PI / 180.0;
            // > 45 deg or infinite -> honest gap, no bridge.
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(double.PositiveInfinity, 0.5));
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(60.0 * deg, 1.0));
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(1.0 * deg, double.NaN));
            // Anything between the meet floor and 45 deg is one smooth curve (no chord band).
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(20.0 * deg, 20.0 * deg));
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(4.6 * deg, 4.6 * deg));
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(0.3 * deg, 0.3 * deg));
            // At or below the 0.1 deg meet floor -> the leg already meets the conic.
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipMeetsConic,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(0.05 * deg, 0.05 * deg));
            // A purely radial gap (angle 0) still bridges when the gap ratio is above the floor.
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(0.0, 0.01));
            // Boundaries: 45 deg -> curve (inclusive), the meet floor -> meets (inclusive).
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(
                    GhostTrajectoryPolylineRenderer.BridgeMaxAngleRadians, 0.5));
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipMeetsConic,
                GhostTrajectoryPolylineRenderer.ClassifySeamBridge(
                    0.0, GhostTrajectoryPolylineRenderer.BridgeMeetFloorRadians));
        }

        [Fact]
        public void SeamBridge_ZeroAngle_DegeneratesToArcLeadIn()
        {
            // Seam closed (endA == B[0], same direction): the curve follows B's lead-in, so as the
            // gap closes the bridge degenerates continuously into the conic (no pop at the handoff).
            var arc = MakeArcPoints(80, 700000.0);
            const int join = 30;
            var outPts = new Vector3d[61];

            bool ok = GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                arc[0], ArcTangent(arc, 0), arc[join], ArcTangent(arc, join), 600000.0, 60, outPts, out _);

            Assert.True(ok);
            for (int i = 0; i <= 60; i += 10)
            {
                double best = double.PositiveInfinity;
                for (int k = 0; k <= join; k++)
                    best = System.Math.Min(best, (outPts[i] - arc[k]).magnitude);
                Assert.True(best < 1500.0, "zero-gap bridge point " + i + " must ride B's lead-in (off " + best + " m)");
            }
        }

        [Fact]
        public void SeamBridge_AngleTooLarge_NoBridge()
        {
            // 90 deg seam > the 45 deg gate: no bridge (honest gap instead of a long fabricated curve).
            var arc = MakeArcPoints(80, 700000.0);
            Vector3d endA = RotZ(arc[0], -90.0 * System.Math.PI / 180.0);

            var measure = GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(endA, arc[0], arc[1] - arc[0]);

            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge, measure.Kind);
            Assert.Equal(System.Math.PI / 2.0, measure.AngleRad, 6);
        }

        [Fact]
        public void SeamBridge_DegenerateInputs_NoBridge()
        {
            var arc = MakeArcPoints(80, 700000.0);
            var outPts = new Vector3d[61];
            Vector3d t = ArcTangent(arc, 0);
            // Zero-length A end.
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                Vector3d.zero, t, arc[30], t, 0.0, 60, outPts, out _));
            // Coincident ends (no chord).
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                arc[30], t, arc[30], t, 0.0, 60, outPts, out _));
            // Zero tangent.
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                arc[0], Vector3d.zero, arc[30], t, 0.0, 60, outPts, out _));
            // Non-finite input.
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                new Vector3d(double.NaN, 0, 0), t, arc[30], t, 0.0, 60, outPts, out _));
            // A tangent pointing back across the gap (the curve would loop).
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                arc[0], -t, arc[30], t, 0.0, 60, outPts, out _));
            Assert.False(GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                arc[0], t, arc[30], -t, 0.0, 60, outPts, out _));
            // A degenerate seam measures as an infinite angle -> no bridge.
            Assert.Equal(GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge,
                GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(Vector3d.zero, arc[0], t).Kind);
        }

        [Fact]
        public void SeamBridgeAngleRad_MeasuresRayAngle_DegenerateIsInfinite()
        {
            Vector3d x = new Vector3d(1000.0, 0, 0);
            Assert.Equal(System.Math.PI / 2.0,
                GhostTrajectoryPolylineRenderer.SeamBridgeAngleRad(x, new Vector3d(0, 2000.0, 0)), 9);
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.SeamBridgeAngleRad(x, x * 5.0), 9);
            Assert.True(double.IsPositiveInfinity(
                GhostTrajectoryPolylineRenderer.SeamBridgeAngleRad(Vector3d.zero, x)));
        }

        // The seam-bridge band routing (re-aim launch-aligned-ascent render polish), asserted
        // through the production measurement MeasureDrawnSeam rather than re-implemented inline.
        // The near-meet population the design doc reports (0.31-4.59 deg) used to route to a
        // straight chord; with the gap-scaled smooth curve it is an ordinary short curve, and only
        // a seam at or below the 0.1 deg meet floor skips as already meeting the conic.
        [Fact]
        public void SeamBridge_AngleBandRouting_MeetsConicCurveAndTooLarge()
        {
            // Thresholds pinned: the 0.1 deg meet floor, comfortably below the 45 deg max.
            Assert.Equal(0.1 * System.Math.PI / 180.0,
                GhostTrajectoryPolylineRenderer.BridgeMeetFloorRadians, 9);
            Assert.Equal(45.0 * System.Math.PI / 180.0,
                GhostTrajectoryPolylineRenderer.BridgeMaxAngleRadians, 9);

            // Leg endpoint near Kerbin's surface (radius ~670 km from centre).
            const double r = 670000.0;
            Vector3d legRel = new Vector3d(r, 0.0, 0.0);

            // 0.05 deg (~0.6 km): the leg meets the conic, nothing is drawn.
            AssertSeamBand(legRel, 0.05, GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipMeetsConic);
            // 0.31 deg and 4.59 deg (the aa48920e launch near-meets): a short smooth curve.
            AssertSeamBand(legRel, 0.31, GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve);
            AssertSeamBand(legRel, 4.59, GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve);
            // 10 deg and 26.77 deg: genuine moderate misalignments draw.
            AssertSeamBand(legRel, 10.0, GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve);
            AssertSeamBand(legRel, 26.77, GhostTrajectoryPolylineRenderer.SeamBridgeKind.Curve);
            // Past the 45 deg max the bridge is an honest gap.
            AssertSeamBand(legRel, 60.0, GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge);

            // A degenerate (zero-length) endpoint yields an infinite angle -> same honest gap.
            Assert.Equal(
                GhostTrajectoryPolylineRenderer.SeamBridgeKind.SkipAngleTooLarge,
                GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(
                    Vector3d.zero, legRel, new Vector3d(0, 1, 0)).Kind);
        }

        // Rotates the seam ahead of the leg endpoint by `degrees` about Z, measures it with the
        // SAME pure helper the bridge draw calls, and asserts the production band for it.
        private static void AssertSeamBand(
            Vector3d legRel, double degrees, GhostTrajectoryPolylineRenderer.SeamBridgeKind expected)
        {
            Vector3d seam = RotZ(legRel, degrees * System.Math.PI / 180.0);
            Vector3d onward = RotZ(new Vector3d(0, 1, 0), degrees * System.Math.PI / 180.0);
            var measure = GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(legRel, seam, onward);
            Assert.Equal(expected, measure.Kind);
            Assert.True(measure.GapAhead, "the seam lies ahead of the leg end");
        }

        // The adjacency rule, both sides (playtest 7): a conic neighbours a leg seam when it shares
        // the body and ends (start-side) / starts (end-side) within [seam - maxGap, seam + 1s].
        [Fact]
        public void IsBridgeAdjacentConic_BothSides()
        {
            // END side (conic CONTINUES the leg): leg ends at 200, conic [204, 800] qualifies.
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeAdjacentConic(
                "Kerbin", 204.0, 800.0, "Kerbin", legSeamUT: 200.0, atLegStart: false,
                maxSeamGapSeconds: 120.0));
            // ...but not with a 1 s gap budget (starts 4 s after).
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeAdjacentConic(
                "Kerbin", 204.0, 800.0, "Kerbin", 200.0, false, 1.0));
            // A conic starting BEFORE the leg end (a past arc) never continues it.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeAdjacentConic(
                "Kerbin", 100.0, 195.0, "Kerbin", 200.0, false, 120.0));

            // START side (conic PRECEDES the leg): leg starts at 500, conic [100, 496] qualifies.
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeAdjacentConic(
                "Duna", 100.0, 496.0, "Duna", legSeamUT: 500.0, atLegStart: true,
                maxSeamGapSeconds: 120.0));
            // A conic ending AFTER the leg start (overlapping forward) does not precede it.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeAdjacentConic(
                "Duna", 100.0, 502.0, "Duna", 500.0, true, 120.0));
            // Other body never neighbours.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeAdjacentConic(
                "Ike", 100.0, 496.0, "Duna", 500.0, true, 120.0));
        }

        // Intervening-ascent-leg rule (launch-escape-seam render fix): a launch records across two
        // consecutive body-fixed legs (pad ascent -> continuation ascent) feeding ONE escape conic.
        // Only the body-fixed leg IMMEDIATELY adjacent to the conic may bridge to it; the earlier leg's
        // end is adjacent only in UT (the continuation leg sits between it and the conic), so its bridge
        // would shortcut over the continuation - it must skip.
        [Fact]
        public void HasInterveningContinuationLeg_LaunchAscentChain_PadLegSkips_ContinuationBridges()
        {
            // Chain: pad ascent [0, 70] (idx 0), continuation ascent [70, 200] (idx 1); escape conic
            // starts at 200. Both legs are "Kerbin" body-fixed bridge candidates.
            var legs = new[]
            {
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 0.0, endUT = 70.0, bodyName = "Kerbin" },   // pad ascent
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 70.0, endUT = 200.0, bodyName = "Kerbin" }, // continuation ascent
            };
            const double conicStartUT = 200.0;

            // PAD leg (idx 0) END side: seam = 70, conic starts at 200. The continuation leg (idx 1)
            // STARTS at 70 and ends before the conic -> it intervenes -> the pad leg's bridge SKIPS.
            Assert.True(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                legs, selfIndex: 0, candBodyName: "Kerbin",
                legSeamUT: 70.0, conicSeamUT: conicStartUT, atLegStart: false,
                seamTolSeconds: GhostTrajectoryPolylineRenderer.BridgeSeamSharedBoundaryToleranceSeconds,
                out int padIntervening, out double padInterveningSeam));
            Assert.Equal(1, padIntervening);
            Assert.Equal(70.0, padInterveningSeam, 6);

            // CONTINUATION leg (idx 1) END side: seam = 200, conic starts at 200. No other Kerbin leg
            // starts in (200, 200) -> the only other leg starts at 0, far before -> NOT intervening ->
            // the continuation leg's bridge still DRAWS (and the near-meet gate resolves it).
            Assert.False(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                legs, selfIndex: 1, candBodyName: "Kerbin",
                legSeamUT: 200.0, conicSeamUT: conicStartUT, atLegStart: false,
                seamTolSeconds: GhostTrajectoryPolylineRenderer.BridgeSeamSharedBoundaryToleranceSeconds,
                out int contIntervening, out _));
            Assert.Equal(-1, contIntervening);
        }

        // A single body-fixed leg immediately followed by a conic (no intervening same-body leg) must
        // NOT be flagged - the conic IS its immediate next segment, so the legitimate leg->conic bridge
        // is preserved.
        [Fact]
        public void HasInterveningContinuationLeg_SingleLegThenConic_DoesNotSkip()
        {
            var legs = new[]
            {
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 0.0, endUT = 100.0, bodyName = "Kerbin" },
            };
            Assert.False(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                legs, selfIndex: 0, candBodyName: "Kerbin",
                legSeamUT: 100.0, conicSeamUT: 100.0, atLegStart: false,
                seamTolSeconds: GhostTrajectoryPolylineRenderer.BridgeSeamSharedBoundaryToleranceSeconds,
                out int intervening, out _));
            Assert.Equal(-1, intervening);
        }

        // A different-body leg between this leg's end and the conic is NOT a continuation here (an SOI
        // seam, not a same-body chain) and must not suppress the bridge.
        [Fact]
        public void HasInterveningContinuationLeg_DifferentBodyLeg_DoesNotSkip()
        {
            var legs = new[]
            {
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 0.0, endUT = 70.0, bodyName = "Kerbin" },
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 70.0, endUT = 200.0, bodyName = "Mun" }, // different body
            };
            Assert.False(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                legs, selfIndex: 0, candBodyName: "Kerbin",
                legSeamUT: 70.0, conicSeamUT: 200.0, atLegStart: false,
                seamTolSeconds: GhostTrajectoryPolylineRenderer.BridgeSeamSharedBoundaryToleranceSeconds,
                out int intervening, out _));
            Assert.Equal(-1, intervening);
        }

        // START-side symmetry: a conic feeding into a leg that is preceded by ANOTHER body-fixed leg
        // (which sits between the conic and this leg) must skip; the immediately-adjacent leg bridges.
        [Fact]
        public void HasInterveningContinuationLeg_StartSide_PrecedingLegSkips()
        {
            // Conic ends at 100; leg A [100, 200] descends from the conic; leg B [200, 300] continues
            // after A. Both "Duna" body-fixed.
            var legs = new[]
            {
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 100.0, endUT = 200.0, bodyName = "Duna" }, // immediately after conic
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 200.0, endUT = 300.0, bodyName = "Duna" }, // further along
            };
            const double conicEndUT = 100.0;

            // Leg B (idx 1) START side: seam = 200, conic ends at 100. Leg A (idx 0) ENDS at 200 and
            // starts after the conic -> A sits between the conic and B -> B's start-side bridge SKIPS.
            Assert.True(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                legs, selfIndex: 1, candBodyName: "Duna",
                legSeamUT: 200.0, conicSeamUT: conicEndUT, atLegStart: true,
                seamTolSeconds: GhostTrajectoryPolylineRenderer.BridgeSeamSharedBoundaryToleranceSeconds,
                out int bIntervening, out double bInterveningSeam));
            Assert.Equal(0, bIntervening);
            Assert.Equal(200.0, bInterveningSeam, 6);

            // Leg A (idx 0) START side: seam = 100, conic ends at 100. No other Duna leg ends in
            // (100, 100) -> A is the immediate successor of the conic -> A's bridge still DRAWS.
            Assert.False(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                legs, selfIndex: 0, candBodyName: "Duna",
                legSeamUT: 100.0, conicSeamUT: conicEndUT, atLegStart: true,
                seamTolSeconds: GhostTrajectoryPolylineRenderer.BridgeSeamSharedBoundaryToleranceSeconds,
                out int aIntervening, out _));
            Assert.Equal(-1, aIntervening);
        }

        // Null / empty inputs are tolerated (no intervening leg found).
        [Fact]
        public void HasInterveningContinuationLeg_NullOrEmpty_ReturnsFalse()
        {
            Assert.False(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                null, 0, "Kerbin", 70.0, 200.0, false, 1.0, out int i1, out _));
            Assert.Equal(-1, i1);
            Assert.False(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                new GhostTrajectoryPolylineRenderer.BridgeLegSpan[0], 0, "Kerbin",
                70.0, 200.0, false, 1.0, out int i2, out _));
            Assert.Equal(-1, i2);
            // Empty body name -> no body to match.
            Assert.False(GhostTrajectoryPolylineRenderer.HasInterveningContinuationLeg(
                new[] { new GhostTrajectoryPolylineRenderer.BridgeLegSpan
                    { startUT = 70.0, endUT = 200.0, bodyName = "Kerbin" } },
                -1, "", 0.0, 200.0, false, 1.0, out int i3, out _));
            Assert.Equal(-1, i3);
        }

        // The signed-gap (overshoot) rule (playtest 7, maintainer rule): bridge only when the previous
        // element's end sits BEHIND the next element's start along the direction of travel.
        [Fact]
        public void IsSeamGapAhead_GapVsOvershoot()
        {
            Vector3d travelDir = new Vector3d(1.0, 0.0, 0.0);
            Vector3d prevEnd = new Vector3d(100.0, 50.0, 0.0);
            // Next start AHEAD of the previous end along travel: a real gap -> bridge.
            Assert.True(GhostTrajectoryPolylineRenderer.IsSeamGapAhead(
                prevEnd, new Vector3d(140.0, 50.0, 0.0), travelDir));
            // Next start BEHIND the previous end (overshoot, lines already overlap) -> no bridge.
            Assert.False(GhostTrajectoryPolylineRenderer.IsSeamGapAhead(
                prevEnd, new Vector3d(60.0, 50.0, 0.0), travelDir));
            // Coincident (anchored leg sitting exactly on the seam) -> no bridge.
            Assert.False(GhostTrajectoryPolylineRenderer.IsSeamGapAhead(
                prevEnd, prevEnd, travelDir));
        }

        // Only conics the run draws are bridgeable (owner ruling 2026-12-01): a passed conic and a
        // future orbit at or past the draw stop are not drawn, the conic the ghost is on is.
        [Fact]
        public void IsBridgeConicOutsideDrawWindow_PassedAndBeyondTheStop()
        {
            // Passed: ends at or behind the head.
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(0.0, 100.0, 200.0, 500.0));
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(0.0, 200.0, 200.0, 500.0));
            // The conic the ghost is on.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(150.0, 250.0, 200.0, 500.0));
            // A future orbit starting at the draw stop is not drawn.
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(500.0, 900.0, 200.0, 500.0));
            // Unbounded stop / no head: only the other rule applies.
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(
                500.0, 900.0, 200.0, double.PositiveInfinity));
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(
                0.0, 100.0, double.NaN, double.NaN));
        }

        // The draw stop (owner ruling 2026-12-01, option B): the start of the next orbit arc after
        // the head; a below-surface descent conic (drawn as a leg) does not stop the line.
        [Fact]
        public void ResolveDrawStopUT_NextOrbitAfterTheHead()
        {
            var segs = new List<OrbitSegment>
            {
                CleanDunaSegment(100.0, 400.0),
                RaisedDunaSegment(500.0, 900.0, 20000.0),
                DegenerateDunaSegment(950.0, 1000.0),
            };
            // Head on the first orbit: stop where the next orbit starts.
            Assert.Equal(500.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, 200.0, double.PositiveInfinity, DunaSurface()));
            // Head in the gap before the second orbit: that orbit stops the line.
            Assert.Equal(500.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, 450.0, double.PositiveInfinity, DunaSurface()));
            // Head on the last orbit: only a below-surface conic follows, so the run stop stands.
            Assert.Equal(double.PositiveInfinity, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, 600.0, double.PositiveInfinity, DunaSurface()));
            // An earlier run stop wins.
            Assert.Equal(300.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, 200.0, 300.0, DunaSurface()));
            // No head or no list: the run stop.
            Assert.Equal(700.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, double.NaN, 700.0, DunaSurface()));
            Assert.Equal(700.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                null, 200.0, 700.0, DunaSurface()));
        }

        // Review finding B1: a PREDICTED suborbital coast (orbit-owned for drawing, periapsis below
        // the surface) is the way to the ground, not a new orbit: from the ascent the line runs on
        // through it and the descent, like the recorded shape.
        [Fact]
        public void ResolveDrawStopUT_PredictedSuborbitalCoast_DoesNotStopTheLine()
        {
            var coast = DegenerateDunaSegment(500.0, 900.0);
            coast.isPredicted = true;
            var segs = new List<OrbitSegment> { coast };
            Assert.Equal(double.PositiveInfinity, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, 300.0, double.PositiveInfinity, DunaSurface()));
        }

        // Review finding B2: a predicted continuation of the orbit the ghost is on (same elements,
        // kept apart from the recorded fragment) is the same line, not a later orbit; a different
        // orbit after it still stops the line.
        [Fact]
        public void ResolveDrawStopUT_PredictedContinuationOfTheCurrentOrbit_DoesNotStopTheLine()
        {
            var recorded = CleanDunaSegment(100.0, 500.0);
            var predicted = CleanDunaSegment(500.0, 800.0);
            predicted.isPredicted = true;
            var other = CleanDunaSegment(900.0, 1200.0);
            other.semiMajorAxis += 50000.0;
            var segs = new List<OrbitSegment> { recorded, predicted, other };
            Assert.Equal(900.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, 300.0, double.PositiveInfinity, DunaSurface()));
        }

        // Playtest 2026-12-01 (Minmus III - SPL): a ghost that left its parking orbit for an escape
        // still drew the parking arcs it had passed, because the run reached back to -inf (no full
        // revolution bounded it). The draw window now starts at the head and stops at the next
        // orbit: the passed parking arcs and the ascent leg drop out, the arc the ghost is on stays
        // with stock, the future arc does not draw until the ghost is on it, and a leg between the
        // current arc and the next orbit (a burn) still draws.
        [Fact]
        public void RunDrawWindow_GhostOnEscape_DropsPassedParkingArcsKeepsFuture()
        {
            var segs = new List<OrbitSegment>
            {
                CleanDunaSegment(1000.0, 1700.0), // parking arc 1 (partial, not a full loop)
                RaisedDunaSegment(1720.0, 1740.0, 10000.0), // parking arc 2
                RaisedDunaSegment(1800.0, 3000.0, 30000.0), // the escape coast the icon is on
                RaisedDunaSegment(3000.0, 4000.0, 40000.0), // the next arc ahead
            };
            double headUT = 2000.0;
            Func<string, double> mu = body => double.NaN; // no full loop can be proven
            var window = ForwardRenderWindow.ComputeForwardWindow(segs, headUT, mu);
            Assert.True(window.HasForwardRange);
            Assert.Equal(double.NegativeInfinity, window.RunStartUT); // nothing bounds the run behind

            double drawFrom = ForwardRenderWindow.ResolveDrawFromUT(window.RunStartUT, headUT);
            Assert.Equal(headUT, drawFrom);
            double drawStop = GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, headUT, window.StopUT, DunaSurface());
            Assert.Equal(3000.0, drawStop);

            List<int> arcs = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, drawFrom, drawStop, headUT, DunaSurface());
            Assert.Empty(arcs);

            // Before the fix the same selection from the run start painted both parking arcs.
            List<int> oldArcs = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, window.RunStartUT, window.StopUT, headUT, DunaSurface());
            Assert.Equal(new List<int> { 0, 1, 3 }, oldArcs);

            // The ascent leg before the parking orbit is passed too, and a leg past the next orbit
            // waits; with the ghost on parking arc 1 the burn leg before arc 2 draws.
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                500.0, 1000.0, drawFrom, drawStop, headUT));
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                4000.0, 4200.0, drawFrom, drawStop, headUT));
            double parkingHead = 1500.0;
            double parkingStop = GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                segs, parkingHead, double.PositiveInfinity, DunaSurface());
            Assert.Equal(1720.0, parkingStop);
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                1700.0, 1720.0, parkingHead, parkingStop, parkingHead));
        }

        // A Duna parking orbit left by a transfer burn (900 to 1000), the transfer conic (1000 to
        // 3000) and the Ike conic after the SOI change at 3000, with the Profile groups of that
        // line (docs/dev/design-map-lines-by-section.md 3.1, R3): the Profile's Transfer phase
        // opens at the burn's start, and the SOI change closes its group.
        private static List<OrbitSegment> DunaTransferSegments()
        {
            OrbitSegment ike = CleanDunaSegment(3000.0, 4000.0);
            ike.bodyName = "Ike";
            return new List<OrbitSegment>
            {
                CleanDunaSegment(100.0, 900.0),
                RaisedDunaSegment(1000.0, 3000.0, 200000.0),
                ike,
            };
        }

        private static MapLineGroup DunaTransferGroupAt(double ut)
        {
            MapLineGroup[] g = MapLineFixtures.Groups(MapLineFixtures.Line(
                MapLineFixtures.Sec(ProfilePhaseKind.Orbit, 100, 900, body: "Duna",
                    first: MapLineFixtures.InOrbit("Duna")),
                MapLineFixtures.Sec(ProfilePhaseKind.Transfer, 900, 4000, body: "Duna",
                    maneuvers: new[] { MapLineFixtures.Man(ProfileBurnKind.Transfer, 900, 1000, body: "Duna") },
                    soi: new[] { new RecordingSoiChange(3000, "Duna", "Ike") })));
            int i = MapLineGroups.Find(g, ut);
            Assert.True(i >= 0, MapLineFixtures.Shape(g));
            return g[i];
        }

        private static GhostTrajectoryPolylineRenderer.ForwardRunWindow DunaTransferWindow(
            MapLineGroup group, double headUT, out ForwardRenderWindow.ForwardWindow window)
        {
            List<OrbitSegment> segs = DunaTransferSegments();
            Func<string, double> mu = body => double.NaN;
            window = ForwardRenderWindow.ComputeForwardWindow(segs, headUT, mu, 4000.0, 100.0);
            return GhostTrajectoryPolylineRenderer.DecideForwardRunWindow(
                window, group, segs, headUT, 4000.0, DunaSurface());
        }

        // catches (3.1, R3): a ghost on its transfer burn seeing no transfer arc ahead, because
        // today's line stops where that arc starts; the transfer group runs to the SOI change.
        [Fact]
        public void RunDrawWindow_GroupedTransfer_DrawsTheTransferArcFromTheBurnStart()
        {
            double head = 950.0;
            MapLineGroup group = DunaTransferGroupAt(head);
            Assert.Equal(900.0, group.StartUT);
            Assert.Equal(3000.0, group.EndUT);
            List<OrbitSegment> segs = DunaTransferSegments();

            GhostTrajectoryPolylineRenderer.ForwardRunWindow today = DunaTransferWindow(null, head, out _);
            Assert.True(today.Draw);
            Assert.Equal(1000.0, today.Stop);
            Assert.Empty(GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, today.From, today.Stop, head, DunaSurface()));

            GhostTrajectoryPolylineRenderer.ForwardRunWindow grouped = DunaTransferWindow(group, head, out _);
            Assert.True(grouped.Draw);
            Assert.True(grouped.FromProfile);
            Assert.Equal(head, grouped.From);
            Assert.Equal(3000.0, grouped.Stop);
            Assert.Equal(new List<int> { 1 }, GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, grouped.From, grouped.Stop, head, DunaSurface()));
        }

        // catches (3.1, G3): the transfer group drawing past its SOI change into the next body.
        [Fact]
        public void RunDrawWindow_GroupedTransfer_DrawsNothingInTheNextBody()
        {
            double head = 2000.0;
            MapLineGroup group = DunaTransferGroupAt(head);
            List<OrbitSegment> segs = DunaTransferSegments();
            GhostTrajectoryPolylineRenderer.ForwardRunWindow grouped = DunaTransferWindow(group, head, out _);
            Assert.True(grouped.Draw);
            Assert.Equal(3000.0, grouped.Stop);
            Assert.DoesNotContain(2, GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, grouped.From, grouped.Stop, head, DunaSurface()));
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                3000.0, 3100.0, grouped.From, grouped.Stop, head));
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(
                3000.0, 4000.0, head, grouped.Stop));
        }

        // catches (3.6): the seam bridges still reading today's stop, so the burn leg's bridge
        // into the transfer arc the group draws is never armed.
        [Fact]
        public void IsBridgeConicOutsideDrawWindow_GroupEnd_ArmsTheBurnToArcBridge()
        {
            double head = 950.0;
            GhostTrajectoryPolylineRenderer.ForwardRunWindow today = DunaTransferWindow(null, head, out _);
            GhostTrajectoryPolylineRenderer.ForwardRunWindow grouped =
                DunaTransferWindow(DunaTransferGroupAt(head), head, out _);
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(
                1000.0, 3000.0, head, today.Stop));
            Assert.False(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(
                1000.0, 3000.0, head, grouped.Stop));
            // The passed parking conic stays outside either way.
            Assert.True(GhostTrajectoryPolylineRenderer.IsBridgeConicOutsideDrawWindow(
                100.0, 900.0, head, grouped.Stop));
        }

        // The on-demand bridge sample span (playtest-8 star fix): duration/3 for short conics, but
        // clamped by period/3 for multi-revolution segments - the ~660-rev parking-ellipse loiter
        // previously sampled 61 points tens of thousands of seconds apart (arbitrary orbit phases),
        // which drew as a star polygon around Kerbin.
        [Fact]
        public void ComputeBridgeSampleSpan_PeriodClampsMultiRevSegments()
        {
            // Multi-rev ellipse: duration 11.4M s, period 5240 s -> span = period/3, NOT duration/3.
            Assert.Equal(5240.0 / 3.0, GhostTrajectoryPolylineRenderer.ComputeBridgeSampleSpanSeconds(
                0.0, 11400000.0, periodSeconds: 5240.0), 9);
            // Short conic (sub-period): duration/3.
            Assert.Equal(858.0 / 3.0, GhostTrajectoryPolylineRenderer.ComputeBridgeSampleSpanSeconds(
                100.0, 958.0, periodSeconds: 2680.0), 9);
            // Hyperbolic / unknown mu (NaN period): duration/3 fallback.
            Assert.Equal(900.0 / 3.0, GhostTrajectoryPolylineRenderer.ComputeBridgeSampleSpanSeconds(
                0.0, 900.0, periodSeconds: double.NaN), 9);
            // Degenerate segment -> 0 (caller skips); tiny segments floor at 1 s.
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.ComputeBridgeSampleSpanSeconds(
                100.0, 100.0, 5000.0));
            Assert.Equal(1.0, GhostTrajectoryPolylineRenderer.ComputeBridgeSampleSpanSeconds(
                100.0, 101.5, 5000.0));
        }

        // Chord-deviation diagnostic (playtest-11 straightness instrumentation): a circular arc
        // bulges from its chord; collinear points read ~0.
        [Fact]
        public void MaxChordDeviation_ArcVsStraight()
        {
            // Quarter circle of radius 1000: max chord deviation = r*(1 - cos(45 deg)) ~ 292.9.
            var arc = new Vector3d[31];
            for (int i = 0; i <= 30; i++)
            {
                double a = (System.Math.PI / 2.0) * i / 30.0;
                arc[i] = new Vector3d(1000.0 * System.Math.Cos(a), 1000.0 * System.Math.Sin(a), 0);
            }
            double dev = GhostTrajectoryPolylineRenderer.MaxChordDeviation(arc, 31);
            Assert.True(System.Math.Abs(dev - 292.89) < 1.0, "quarter-circle deviation was " + dev);

            // Collinear points: ~0.
            var line = new Vector3d[10];
            for (int i = 0; i < 10; i++) line[i] = new Vector3d(i * 100.0, i * 50.0, 0);
            Assert.True(GhostTrajectoryPolylineRenderer.MaxChordDeviation(line, 10) < 1e-9);

            // Degenerate inputs -> 0.
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.MaxChordDeviation(null, 10));
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.MaxChordDeviation(line, 2));
        }

        // The TS marker OrbitSegmentActive veto (playtest-12 icon fix): a recorded conic covering the
        // current UT vetoes the marker ONLY while the polyline does NOT own the phase. When it owns
        // (proto line/icon hidden - or the proto destroyed on a below-surface descent), the marker is
        // the sole position indicator and must draw.
        [Fact]
        public void ClassifyAtmosphericMarkerSkip_OrbitSegmentVeto_BypassedWhenPolylineOwns()
        {
            var rec = new Recording { RecordingId = "rec-veto-bypass" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 60000.0, "Duna"));
            rec.Points.Add(MakePoint(400.0, 0.0, 1.0, 50000.0, "Duna"));
            rec.OrbitSegments.Add(DegenerateDunaSegment(150.0, 350.0)); // covers currentUT below

            // Not owned: the covering conic vetoes the marker (the orbit icon is presumed to draw).
            GhostTrajectoryPolylineRenderer.SetOwnershipPublishForTesting("rec-veto-bypass", false);
            Assert.Equal(
                ParsekTrackingStation.AtmosphericMarkerSkipReason.OrbitSegmentActive,
                ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(
                    rec, recordingIndex: 0, currentUT: 250.0, suppressedIds: null));

            // Polyline owns the phase: the marker is the sole indicator -> the veto is bypassed.
            GhostTrajectoryPolylineRenderer.SetOwnershipPublishForTesting("rec-veto-bypass", true);
            Assert.Equal(
                ParsekTrackingStation.AtmosphericMarkerSkipReason.None,
                ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(rec, 0, 250.0, null));
        }

        // A recording whose ending the presence gate refuses (a recovery) never gets a proto icon,
        // so the covering-conic veto must not fire for it. Map icons step 9 flipped the crash
        // case: a flight ending Destroyed now keeps its map vessel, whose icon the veto protects.
        [Fact]
        public void ClassifyAtmosphericMarkerSkip_OrbitSegmentVeto_NeverFiresForARecoveredRecording()
        {
            var rec = new Recording { RecordingId = "rec-veto-crash" };
            rec.Points.Add(MakePoint(100.0, 0.0, 0.0, 60000.0, "Duna"));
            rec.Points.Add(MakePoint(400.0, 0.0, 1.0, 50000.0, "Duna"));
            rec.OrbitSegments.Add(DegenerateDunaSegment(150.0, 350.0)); // covers currentUT below
            rec.TerminalStateValue = TerminalState.Recovered;

            GhostTrajectoryPolylineRenderer.SetOwnershipPublishForTesting("rec-veto-crash", false);
            Assert.Equal(
                ParsekTrackingStation.AtmosphericMarkerSkipReason.None,
                ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(rec, 0, 250.0, null));

            // Step 9: a crash ending keeps the veto now (its proto icon draws).
            rec.TerminalStateValue = TerminalState.Destroyed;
            Assert.Equal(
                ParsekTrackingStation.AtmosphericMarkerSkipReason.OrbitSegmentActive,
                ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(rec, 0, 250.0, null));

            // Mirror: the same recording ending in orbit keeps the veto (its proto icon draws).
            rec.TerminalStateValue = TerminalState.Orbiting;
            Assert.Equal(
                ParsekTrackingStation.AtmosphericMarkerSkipReason.OrbitSegmentActive,
                ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(rec, 0, 250.0, null));
        }

        // The OrbitSegmentActive veto's pure core (member-handoff blank fix, 2026-07-03 Duna One):
        // the veto exists ONLY to prevent a duplicate marker next to a LIVE proto orbit icon, so it
        // must never fire when the icon cannot actually draw - polyline ownership hides it, and a
        // SUPPRESSED icon draws nothing. The live blank: at a chain member boundary the effUT jumps
        // to the next member's clock, whose covering conic re-armed the veto ~28 frames before the
        // icon-drive un-suppressed the proto icon -> neither icon nor marker drew on the escape-burn
        // -> hyperbola handoff. Full truth table so any future re-ordering is a conscious edit.
        // The last input (PREDICTED-TAIL-CHAIN-HEAD-HOLDS-MAP-PRESENCE): a recording the
        // map-presence terminal gate refuses never gets a proto icon, so its marker is the only
        // indicator and must never be vetoed.
        [Theory]
        [InlineData(true, false, false, true, true)]   // conic covers + icon LIVE -> veto (the original job)
        [InlineData(true, true, false, true, false)]   // polyline owns -> icon hidden -> marker must draw
        [InlineData(true, false, true, true, false)]   // REGRESSION ROW: icon SUPPRESSED -> marker must draw
        [InlineData(true, true, true, true, false)]    // both hidden signals -> marker must draw
        [InlineData(false, false, false, true, false)] // no covering conic -> nothing to veto
        [InlineData(false, true, true, true, false)]
        [InlineData(true, false, false, false, false)] // REGRESSION ROW: crash recording, no proto ever -> marker must draw
        [InlineData(false, false, false, false, false)]
        public void ShouldVetoMarkerForActiveOrbitSegment_TruthTable(
            bool hasCoveringSegment, bool polylineOwns, bool iconSuppressed,
            bool protoIconPossible, bool expectVeto)
        {
            Assert.Equal(expectVeto,
                ParsekTrackingStation.ShouldVetoMarkerForActiveOrbitSegment(
                    hasCoveringSegment, polylineOwns, iconSuppressed, protoIconPossible));
        }

        // RecordedLongitudeAtUT is the exact inverse of BodyFixedLongitudeAtUT (playtest-12
        // gap-fill): a conic sample converted through the live rotation, counter-rotated to the
        // recorded basis, must roundtrip back through the draw path's forward correction.
        [Fact]
        public void RecordedLongitudeAtUT_RoundtripsWithBodyFixedLongitudeAtUT()
        {
            const double rotationPeriod = 65517.859; // Duna
            const double sampleUT = 70963500.0;
            const double liveUT = 2410196581.0;
            const double lonAtLive = 42.5;

            double recorded = GhostTrajectoryPolylineRenderer.RecordedLongitudeAtUT(
                lonAtLive, sampleUT, liveUT, rotationPeriod);
            double roundtrip = GhostTrajectoryPolylineRenderer.BodyFixedLongitudeAtUT(
                recorded, sampleUT, liveUT, rotationPeriod);
            Assert.Equal(lonAtLive, roundtrip, 6);

            // Degenerate rotation period: identity.
            Assert.Equal(lonAtLive, GhostTrajectoryPolylineRenderer.RecordedLongitudeAtUT(
                lonAtLive, sampleUT, liveUT, 0.0), 9);
        }

        // The frameless-gap conic fill (playtest-12 straight-chord fix): a 208 s recorded-data gap
        // covered by a BELOW-SURFACE conic gains interior points sampled from that conic; short gaps,
        // uncovered gaps, and above-surface conics (which split the leg instead) are untouched.
        [Fact]
        public void FillFramelessGapsFromConics_FillsOnlyCoveredLongGaps()
        {
            var rec = new Recording { RecordingId = "rec-gapfill" };
            // The below-surface descent conic covering the long gap (the seg-21 shape).
            rec.OrbitSegments.Add(DegenerateDunaSegment(1000.0, 1210.0));

            var pts = new List<TrajectoryPoint>
            {
                MakePoint(990.0, 0.0, 10.0, 58000.0, "Duna"),
                MakePoint(1000.0, 0.0, 11.0, 57000.0, "Duna"),   // gap start
                MakePoint(1208.0, 0.0, 30.0, 50100.0, "Duna"),   // 208 s frameless gap
                MakePoint(1212.0, 0.0, 30.2, 50000.0, "Duna"),
            };

            int sampled = 0;
            GhostTrajectoryPolylineRenderer.ConicGapSampler sampler =
                (OrbitSegment seg, double ut, out double lat, out double lon, out double alt) =>
                {
                    sampled++;
                    lat = 0.0;
                    lon = 11.0 + (ut - 1000.0) * (19.0 / 208.0); // synthetic curve interior
                    alt = 57000.0 - (ut - 1000.0) * 33.0;
                    return true;
                };

            int inserted = GhostTrajectoryPolylineRenderer.FillFramelessGapsFromConics(
                pts, rec, DunaSurface(), sampler);

            Assert.True(inserted > 0, "the covered 208 s gap must gain interior points");
            Assert.Equal(sampled, inserted);
            Assert.True(inserted <= GhostTrajectoryPolylineRenderer.GapFillMaxPointsPerGap);
            // All inserted points sit strictly inside the gap.
            for (int i = 4; i < pts.Count; i++)
                Assert.True(pts[i].ut > 1000.0 && pts[i].ut < 1208.0,
                    "inserted point at " + pts[i].ut + " must lie inside the gap");

            // No sampler / no surface provider -> no-op.
            var pts2 = new List<TrajectoryPoint>(pts.GetRange(0, 4));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FillFramelessGapsFromConics(
                pts2, rec, DunaSurface(), null));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FillFramelessGapsFromConics(
                pts2, rec, null, sampler));

            // An ABOVE-surface conic covering the gap does not fill (the cover splits the leg there
            // instead; filling would double-draw the arc).
            var recAbove = new Recording { RecordingId = "rec-gapfill-above" };
            recAbove.OrbitSegments.Add(CleanDunaSegment(1000.0, 1210.0));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FillFramelessGapsFromConics(
                pts2, recAbove, DunaSurface(), sampler));

            // A short gap (under GapFillMinSeconds) is untouched.
            var shortPts = new List<TrajectoryPoint>
            {
                MakePoint(1000.0, 0.0, 11.0, 57000.0, "Duna"),
                MakePoint(1010.0, 0.0, 12.0, 56800.0, "Duna"),
            };
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FillFramelessGapsFromConics(
                shortPts, rec, DunaSurface(), sampler));
        }

        // The rotating-frame drift predicate (playtest-9): at low altitude KSP's world frame
        // co-rotates with the main body, freezing once-captured "inertial" offsets against the live
        // frame; any InverseRotAngle drift beyond epsilon must trigger the in-place resample.
        [Fact]
        public void HasFrameRotationDrift_DetectsRotation()
        {
            // No drift: inertial-frame era (angle frozen) -> cache holds.
            Assert.False(GhostTrajectoryPolylineRenderer.HasFrameRotationDrift(123.456, 123.456));
            Assert.False(GhostTrajectoryPolylineRenderer.HasFrameRotationDrift(123.456, 123.456 + 1e-9));
            // One frame of Kerbin rotation at 1x (~0.0003 deg) is far above epsilon -> resample.
            Assert.True(GhostTrajectoryPolylineRenderer.HasFrameRotationDrift(123.456, 123.4563));
            // Wrap-scale changes obviously drift.
            Assert.True(GhostTrajectoryPolylineRenderer.HasFrameRotationDrift(359.9, 0.1));
        }

        // A START-side bridge feeds the conic's TAIL REVERSED: slice[0] (the conic's end) is the
        // seam, and the curve must start exactly on the leg start, end exactly on the tail's join
        // sample, and arrive along the reversed slice (back along the conic, away from the seam).
        [Fact]
        public void SeamBridge_ReversedTailSlice_EndpointsExact()
        {
            var arc = MakeArcPoints(80, 400000.0);
            const int merge = 60;
            // Reversed tail slice: slice[i] = arc[last - i].
            var slice = new Vector3d[merge + 1];
            int lastIdx = arc.Length - 1;
            for (int i = 0; i <= merge; i++) slice[i] = arc[lastIdx - i];
            // Leg start = the conic end rotated 8 deg further along (the landing leg starts past
            // the drawn conic end under live rotation), leaving back toward the conic.
            const double seamAngle = 8.0 * System.Math.PI / 180.0;
            Vector3d legStart = RotZ(arc[lastIdx], seamAngle);
            Vector3d legOutward = -RotZ(ArcTangent(arc, lastIdx), seamAngle);
            var measure = GhostTrajectoryPolylineRenderer.MeasureDrawnSeam(
                legStart, slice[0],
                GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(slice, merge, 0));
            Assert.Equal(seamAngle, measure.AngleRad, 6);
            Assert.True(measure.GapAhead, "the leg start lies past the conic end: a real gap");
            int join = 25;
            var outPts = new Vector3d[merge + 1];

            bool ok = GhostTrajectoryPolylineRenderer.TryBuildSeamBridgeCurve(
                legStart, legOutward, slice[join],
                GhostTrajectoryPolylineRenderer.ResolveSliceOnwardTangent(slice, merge, join),
                300000.0, merge, outPts, out _);

            Assert.True(ok);
            Assert.True((outPts[0] - legStart).magnitude < 1e-6,
                "reversed-tail bridge must start exactly on the leg start");
            Assert.True((outPts[merge] - arc[lastIdx - join]).magnitude < 1e-6,
                "reversed-tail bridge must end exactly on the conic's tail join sample");
        }

        // ---- DiffDrawnSets (polyline render-EVENT appear/disappear set diff) ----

        private static HashSet<string> Set(params string[] ids)
            => new HashSet<string>(ids, StringComparer.Ordinal);

        [Fact]
        public void DiffDrawnSets_AppearsAndDisappears()
        {
            var prev = Set("A", "B");
            var cur = Set("B", "C");
            var appeared = new List<string>();
            var disappeared = new List<string>();

            GhostTrajectoryPolylineRenderer.DiffDrawnSets(prev, cur, appeared, disappeared);

            // C is new (in current, not previous); A is gone (in previous, not current); B is steady.
            Assert.Equal(new[] { "C" }, appeared);
            Assert.Equal(new[] { "A" }, disappeared);
        }

        [Fact]
        public void DiffDrawnSets_NoChange_EmptyDiff()
        {
            var prev = Set("A", "B");
            var cur = Set("A", "B");
            var appeared = new List<string>();
            var disappeared = new List<string>();

            GhostTrajectoryPolylineRenderer.DiffDrawnSets(prev, cur, appeared, disappeared);

            Assert.Empty(appeared);
            Assert.Empty(disappeared);
        }

        [Fact]
        public void DiffDrawnSets_ClearsOutputsAndSortsOrdinal()
        {
            var appeared = new List<string> { "stale" };
            var disappeared = new List<string> { "stale" };

            GhostTrajectoryPolylineRenderer.DiffDrawnSets(
                Set(), Set("zeta", "alpha", "mu"), appeared, disappeared);

            // Output lists are cleared first (no stale entry) and sorted Ordinal for deterministic output.
            Assert.Equal(new[] { "alpha", "mu", "zeta" }, appeared);
            Assert.Empty(disappeared);
        }

        [Fact]
        public void DiffDrawnSets_NullPreviousTreatedAsEmpty()
        {
            var appeared = new List<string>();
            var disappeared = new List<string>();

            GhostTrajectoryPolylineRenderer.DiffDrawnSets(null, Set("A"), appeared, disappeared);

            Assert.Equal(new[] { "A" }, appeared);
            Assert.Empty(disappeared);
        }

        // --- Descent-icon decouple: ResolveUndrawnLegFallback (pure marker-ride fallback decision) ---
        // When the leg covering the marker's head UT was NOT drawn this frame, a CONIC-ANCHORED leg's
        // drawn line is ~96 deg off the body-fixed head, so the marker must HOLD its last on-line position;
        // a NON-anchored body-fixed leg (descent / atmospheric / surface) draws the raw body-fixed points,
        // so the caller's fresh body-fixed head is already on the line and is preferred (no stale hold).
        // The Unity-coupled wiring (wasAnchored stamped in TryDrawLeg, read in TryAnchorMarkerToPolyline)
        // is covered by the in-game test (project rule: Unity-coupled -> in-game).

        [Fact]
        public void UndrawnAnchoredLeg_HoldsLastGoodOnLine()
        {
            Assert.Equal(
                GhostTrajectoryPolylineRenderer.UndrawnLegFallback.HoldLastGoodOnLine,
                GhostTrajectoryPolylineRenderer.ResolveUndrawnLegFallback(legWasConicAnchored: true));
        }

        [Fact]
        public void UndrawnNonAnchoredLeg_UsesFreshBodyFixedHead()
        {
            // The descent case: a body-fixed surface/atmospheric leg that was not redrawn this frame must
            // fall through to the caller's fresh body-fixed head, NOT a <=5 s-stale hold, so the icon stays
            // current and on the line at warp / on the IMGUI Layout-pass dropout.
            Assert.Equal(
                GhostTrajectoryPolylineRenderer.UndrawnLegFallback.UseFreshBodyFixedHead,
                GhostTrajectoryPolylineRenderer.ResolveUndrawnLegFallback(legWasConicAnchored: false));
        }

        // --- A1 polyline-leg parity lens: ShouldCaptureLegForParity (pure capture-skip decision, BLOCKER 2)
        // The rendered-vs-recorded leg-geometry parity lens diffs the leg's rendered points3 against its RAW
        // recorded surface track. A CONIC-ANCHORED leg draws its points ~96 deg off that raw track ON PURPOSE
        // (TryAnchorLegToConicSeam), so including it would report ~body-radius drift on a CORRECT anchor (a
        // false positive) while a leg that FAILED to anchor reads ~0 - exactly backwards. So anchored legs are
        // SKIPPED and only non-anchored body-fixed legs (descent / atmospheric / surface) are validated, where
        // rendered == recorded by construction. The Unity capture (points3 / ScaledSpace / GetWorldSurface
        // Position) is in-game-only; this pure decision is the xUnit-covered seam.

        [Fact]
        public void AnchoredLeg_IsSkippedFromParityCapture()
        {
            // A conic-anchored leg's rendered points are intentionally rotated off the raw recorded track, so
            // the lens must NOT capture it (it would false-fire on a correct anchor).
            Assert.False(
                GhostTrajectoryPolylineRenderer.ShouldCaptureLegForParity(legWasConicAnchored: true),
                "A conic-anchored leg must be excluded from the rendered-vs-recorded parity capture (its "
                + "rendered points are intentionally far from the raw recorded surface track).");
        }

        [Fact]
        public void NonAnchoredBodyFixedLeg_IsCapturedForParity()
        {
            // The descent / atmospheric / surface re-stitch the audit cares about: a non-anchored body-fixed
            // leg draws the raw body-fixed points, so rendered == recorded by construction and a genuine
            // mis-draw drifts. The lens MUST capture it.
            Assert.True(
                GhostTrajectoryPolylineRenderer.ShouldCaptureLegForParity(legWasConicAnchored: false),
                "A non-anchored body-fixed leg (descent / atmospheric / surface) must be captured for parity; "
                + "its rendered points ARE the raw recorded track, so a real mis-draw shows drift.");
        }

        // =====================================================================
        // Predicted continuation tail (2026-09-08). Fixture elements are the
        // MEASURED ones from the re-fly session's TIP sidecar 8da7c2c2:
        // sma 865777.71214532177, ecc 0.31755526014312058 on Kerbin (radius
        // 600000, GM 3.5316e12) -> periapsis radius 590845 m, 9155 m INSIDE the
        // planet, apoapsis altitude 540710 m. The coast runs 1078.05 -> 2186.58
        // (clipped at atmosphere entry, 70 km) and the ballistic descent runs
        // 2186.58 -> 2348.55 (impact). The epoch is pinned at the impact instant
        // with the mean anomaly that puts r exactly at the body radius there, so
        // the descent's end is ON the surface by construction rather than by
        // rounding.
        // =====================================================================

        private const double KerbinRadius = 600000.0;
        private const double KerbinGravParameter = 3.5316000e12;
        private const double TailSma = 865777.71214532177;
        private const double TailEcc = 0.31755526014312058;
        private const double TailCoastStartUT = 1078.0528338768356;
        private const double TailAtmosphereEntryUT = 2186.5751775686945;
        private const double TailImpactUT = 2348.5488254909719;
        private const double TailMeanAnomalyAtImpact = 6.1056670826845894;
        private const double LastRecordedUT = 1078.4528338768353;
        // The MEASURED reseed shape: the finalizer moved the coast's startUT 0.400 s BACK from
        // its original 1078.453 onto the last recorded sample, so the two are the SAME UT. The
        // row above (last sample 0.4 s AFTER the coast start) is the other boundary shape.
        private const double MeasuredLastRecordedUT = TailCoastStartUT;
        // Recorder cadence on the exo leg of the measured flight, in seconds. It sets the size of
        // the one-sample boundary hole the inclusive interval test leaves behind, so it has to be
        // a real cadence rather than "however many points the loop felt like".
        private const double TailExoSampleIntervalSeconds = 3.0;

        private static bool KerbinSurface(
            string bodyName, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info)
        {
            info = default(GhostTrajectoryPolylineRenderer.BodySurfaceInfo);
            if (bodyName != "Kerbin") return false;
            info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo
            {
                radius = KerbinRadius,
                gravParameter = KerbinGravParameter
            };
            return true;
        }

        /// <summary>Radius-only provider: what a caller that never fills GM looks like.</summary>
        private static bool KerbinSurfaceRadiusOnly(
            string bodyName, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info)
        {
            info = default(GhostTrajectoryPolylineRenderer.BodySurfaceInfo);
            if (bodyName != "Kerbin") return false;
            info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = KerbinRadius };
            return true;
        }

        /// <summary>
        /// Synthetic <c>ConicGapSampler</c>: altitude comes from the conic itself through the
        /// same pure Kepler radius the ownership predicate uses, so a sampled tail point's
        /// altitude is the real one (the descent's last point sits at altitude 0). Latitude and
        /// longitude are placeholders - the builder caches the triple verbatim and only the
        /// Driver converts to world space.
        /// </summary>
        private static bool ConicSampler(
            OrbitSegment seg, double ut, out double lat, out double lon, out double alt)
        {
            lat = 0.0;
            lon = 0.0;
            alt = 0.0;
            if (!TrajectoryMath.TryGetConicRadiusAtUT(seg, KerbinGravParameter, ut, out double r))
                return false;
            alt = r - KerbinRadius;
            return true;
        }

        private static OrbitSegment TailSegment(double startUT, double endUT, bool predicted)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = "Kerbin",
                semiMajorAxis = TailSma,
                eccentricity = TailEcc,
                inclination = 0.5473,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 84.509,
                meanAnomalyAtEpoch = TailMeanAnomalyAtImpact,
                epoch = TailImpactUT,
                isPredicted = predicted
            };
        }

        /// <summary>
        /// Recorded ascent + exo climb ending at <paramref name="lastRecordedUT"/>, then a
        /// predicted coast and a predicted ballistic descent with zero points of their own.
        /// <para>
        /// Two boundary shapes, both real (see the design doc's "recorded/predicted boundary"):
        /// the DEFAULT row ends the recorded track at UT 1078.45, i.e. 0.4 s AFTER the coast's
        /// startUT, so the last sample sits strictly inside the coast interval; the MEASURED row
        /// (<see cref="MeasuredLastRecordedUT"/>) ends it exactly ON the coast's startUT, which
        /// is what the session's sidecar actually carries after the finalizer's anchor reseed
        /// moved the coast start 0.400 s back onto the last sample.
        /// </para>
        /// </summary>
        private static Recording MakePredictedTailRecording(
            bool predicted = true, double lastRecordedUT = LastRecordedUT)
        {
            var rec = new Recording { RecordingId = "rec-predicted-tail" };
            var ascent = new List<TrajectoryPoint>();
            for (int i = 0; i <= 19; i++)
            {
                double ut = 190.0 * i / 19.0;
                ascent.Add(MakePoint(ut, -0.1 + i * 0.005, -74.5, 100.0 + i * 3700.0));
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 0.0,
                endUT = 190.0,
                frames = ascent,
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 10f
            });

            // Sampled at the flight's real exo cadence, so the boundary hole the inclusive
            // orbital-interval test leaves is one REAL sample interval rather than an artefact
            // of a fixed point count.
            var exo = new List<TrajectoryPoint>();
            int exoCount = Math.Max(
                1, (int)Math.Round((lastRecordedUT - 190.0) / TailExoSampleIntervalSeconds));
            for (int i = 0; i <= exoCount; i++)
            {
                double t = i / (double)exoCount;
                double ut = 190.0 + (lastRecordedUT - 190.0) * t;
                exo.Add(MakePoint(ut, t * 0.29, -74.0, 70038.0 + t * (540710.0 - 70038.0)));
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 190.0,
                endUT = lastRecordedUT,
                frames = exo,
                checkpoints = new List<OrbitSegment>(),
                bodyFixedFrames = null,
                sampleRateHz = 10f
            });

            rec.OrbitSegments.Add(TailSegment(TailCoastStartUT, TailAtmosphereEntryUT, predicted));
            rec.OrbitSegments.Add(TailSegment(TailAtmosphereEntryUT, TailImpactUT, predicted));
            return rec;
        }

        /// <summary>
        /// Walks a set of covering intervals over [from, to] and returns the largest hole.
        /// </summary>
        private static double LargestHole(List<(double startUT, double endUT)> spans, double from, double to)
        {
            spans.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            double cursor = from;
            double worst = 0.0;
            for (int i = 0; i < spans.Count; i++)
            {
                var sp = spans[i];
                if (sp.endUT <= cursor) continue;
                if (sp.startUT > cursor)
                {
                    double hole = Math.Min(sp.startUT, to) - cursor;
                    if (hole > worst) worst = hole;
                }
                if (sp.endUT > cursor) cursor = sp.endUT;
                if (cursor >= to) break;
            }
            if (cursor < to && to - cursor > worst) worst = to - cursor;
            return worst;
        }

        [Fact]
        public void PredictedSubsurfacePeriapsisTail_IsCoveredByEitherALegOrAnArc()
        {
            // THE cell the forensic report named. Before the fix the union over the tail was
            // EMPTY: the conics were dropped by the subsurface-periapsis predicate and the
            // interior-only gap filler could not reach a span with no bracketing recorded point.
            var rec = MakePredictedTailRecording();

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                rec, KerbinSurface, ConicSampler);
            var arcIndices = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                rec.OrbitSegments,
                forwardWindowStartUT: LastRecordedUT,
                forwardStopUT: TailImpactUT + 50.0,
                headUT: 200.0,
                surface: KerbinSurface);

            var spans = new List<(double startUT, double endUT)>();
            for (int i = 0; i < legs.Count; i++) spans.Add((legs[i].startUT, legs[i].endUT));
            for (int i = 0; i < arcIndices.Count; i++)
            {
                var seg = rec.OrbitSegments[arcIndices[i]];
                spans.Add((seg.startUT, seg.endUT));
            }

            double hole = LargestHole(spans, TailCoastStartUT, TailImpactUT);
            Assert.True(
                hole <= GhostTrajectoryPolylineRenderer.GapFillMinSeconds,
                string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "the predicted tail [{0:F2},{1:F2}] must be covered by legs plus selected arcs; "
                    + "largest hole was {2:F1}s over spans [{3}]",
                    TailCoastStartUT, TailImpactUT, hole,
                    string.Join(", ", spans.ConvertAll(sp => string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "{0:F1}-{1:F1}", sp.startUT, sp.endUT)))));
        }

        [Fact]
        public void PredictedTail_MeasuredReseedShape_LeavesAtMostOneSampleIntervalAtTheBoundary()
        {
            // SECOND FIXTURE ROW, and the one the sidecar actually carries: the reseed moved the
            // coast's startUT 0.400 s BACK from 1078.453 onto the last recorded sample, so the
            // two share an endpoint. IsInsideAnyOrbitalInterval is inclusive at both ends, so
            // that shared sample is claimed by the arc and dropped from the recorded leg, which
            // therefore ends one sample interval early. Pinning the SIZE of that hole is what
            // stops it growing silently if the boundary rule is ever reworked.
            var rec = MakePredictedTailRecording(lastRecordedUT: MeasuredLastRecordedUT);
            Assert.Equal(TailCoastStartUT, rec.TrackSections[1].endUT, 9);

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                rec, KerbinSurface, ConicSampler);
            var arcIndices = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                rec.OrbitSegments,
                forwardWindowStartUT: MeasuredLastRecordedUT,
                forwardStopUT: TailImpactUT + 50.0,
                headUT: 200.0,
                surface: KerbinSurface);

            // The recorded side stops at the last sample the arc did NOT claim.
            double recordedEnd = double.NegativeInfinity;
            for (int i = 0; i < legs.Count; i++)
            {
                if (legs[i].endUT <= TailCoastStartUT && legs[i].endUT > recordedEnd)
                    recordedEnd = legs[i].endUT;
            }
            Assert.True(recordedEnd > 0.0, "the recorded track must still produce a leg");
            double boundaryHole = TailCoastStartUT - recordedEnd;
            Assert.True(boundaryHole > 0.0,
                "the shared last sample IS dropped by the inclusive interval test, so the hole "
                + "is real rather than zero; got " + boundaryHole);
            Assert.True(boundaryHole <= TailExoSampleIntervalSeconds * 1.05,
                string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "the recorded/predicted boundary hole must be at most ONE sample interval "
                    + "({0:F2}s); got {1:F2}s",
                    TailExoSampleIntervalSeconds, boundaryHole));
            // And it stays under the gap-fill floor, which is why nothing bridges it.
            Assert.True(boundaryHole < GhostTrajectoryPolylineRenderer.GapFillMinSeconds);

            // The coverage contract over the tail itself is unchanged by the shared endpoint.
            var spans = new List<(double startUT, double endUT)>();
            for (int i = 0; i < legs.Count; i++) spans.Add((legs[i].startUT, legs[i].endUT));
            for (int i = 0; i < arcIndices.Count; i++)
            {
                var seg = rec.OrbitSegments[arcIndices[i]];
                spans.Add((seg.startUT, seg.endUT));
            }
            Assert.True(
                LargestHole(spans, TailCoastStartUT, TailImpactUT)
                    <= GhostTrajectoryPolylineRenderer.GapFillMinSeconds,
                "the measured-shape tail must still be covered over [coastStart, impact]");
        }

        [Fact]
        public void PredictedTail_CoastIsTheArc_DescentIsTheLeg()
        {
            // The tiling the design section states: the clipped coast is orbit-owned (arc), the
            // ballistic descent is polyline-owned (leg). Pinning WHICH piece goes where is what
            // stops a future change from covering the tail with one long chord across the coast.
            var rec = MakePredictedTailRecording();

            var arcIndices = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                rec.OrbitSegments, LastRecordedUT, TailImpactUT + 50.0, 200.0, KerbinSurface);
            Assert.Single(arcIndices);
            Assert.Equal(0, arcIndices[0]);

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                rec, KerbinSurface, ConicSampler);
            // Last leg is the descent: it starts at the atmosphere-entry UT and ends at impact.
            var descent = legs[legs.Count - 1];
            Assert.Equal(TailAtmosphereEntryUT, descent.startUT, 3);
            Assert.Equal(TailImpactUT, descent.endUT, 3);
            // And its last sampled point is on the ground, not underneath it.
            double lastAlt = descent.alts[descent.alts.Length - 1];
            Assert.True(lastAlt >= -1.0 && lastAlt <= 1.0,
                "the descent leg's last sample must land on the surface, got alt=" + lastAlt);
        }

        [Fact]
        public void PredictedTail_ArcOwnedCoastEntersTheOrbitalCover()
        {
            // The cover and the arc selector must agree, or the coast would be drawn twice: once
            // as an arc and once as a straight chord inside the recorded leg run.
            var rec = MakePredictedTailRecording();
            var cover = GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                rec.OrbitSegments, KerbinSurface);
            Assert.Single(cover);
            Assert.Equal(TailCoastStartUT, cover[0].startUT, 3);
            Assert.Equal(TailAtmosphereEntryUT, cover[0].endUT, 3);
        }

        [Fact]
        public void IsOrbitSegmentBelowSurface_TrueForTheMeasuredTailElements()
        {
            // Arithmetic anchor on the trigger itself: sma * (1 - ecc) = 590845 m against a
            // 600000 m body radius. If this ever reads false the whole family is testing nothing.
            var coast = TailSegment(TailCoastStartUT, TailAtmosphereEntryUT, predicted: true);
            Assert.True(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(
                coast, KerbinSurface));
            Assert.Equal(590845.446, TailSma * (1.0 - TailEcc), 2);
        }

        [Fact]
        public void PredictedTailOwnership_SplitsCoastFromDescentOnSpanGeometry()
        {
            var coast = TailSegment(TailCoastStartUT, TailAtmosphereEntryUT, predicted: true);
            var descent = TailSegment(TailAtmosphereEntryUT, TailImpactUT, predicted: true);

            Assert.True(GhostTrajectoryPolylineRenderer.IsPredictedTailOrbitOwnedConic(
                coast, KerbinSurface));
            Assert.False(GhostTrajectoryPolylineRenderer.IsPredictedTailOrbitOwnedConic(
                descent, KerbinSurface));

            Assert.False(GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(
                coast, KerbinSurface));
            Assert.True(GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(
                descent, KerbinSurface));
        }

        [Fact]
        public void NonPredictedTwinOfTheTail_IsUnchangedByTheFix()
        {
            // NEGATIVE CONTROL, and the mirror direction of the re-admission: the same two conics
            // with isPredicted cleared are a RECORDED below-surface pair, which FIX #27 must keep
            // excluded from the cover and out of the arc pass so their recorded samples draw as a
            // leg. Nothing about the predicted-tail work may move that.
            var rec = MakePredictedTailRecording(predicted: false);

            var cover = GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                rec.OrbitSegments, KerbinSurface);
            Assert.Empty(cover);

            var arcIndices = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                rec.OrbitSegments, LastRecordedUT, TailImpactUT + 50.0, 200.0, KerbinSurface);
            Assert.Empty(arcIndices);

            // And no tail points are synthesized for it - a recorded conic's shape is only ever
            // borrowed BETWEEN two recorded samples.
            var pts = new List<TrajectoryPoint> { MakePoint(LastRecordedUT, 0.0, -74.0, 540710.0) };
            int inserted = GhostTrajectoryPolylineRenderer.FillPredictedTailFromConics(
                pts, rec, KerbinSurface, ConicSampler, out int tailSegs);
            Assert.Equal(0, inserted);
            Assert.Equal(0, tailSegs);
        }

        /// <summary>
        /// Lane V3S's approach: a recorded hyperbola from Duna's edge aimed 47 km under the ground, left by a
        /// burn long before it gets there. Nothing recorded at Duna lies before it, so only the orbit draws it.
        /// The same conic flown on past the ground, and a recorded ellipse, stay out of the cover.
        /// </summary>
        [Fact]
        public void RecordedApproachAimedUnderground_IsDrawnByItsOrbit_WhileItsSpanStaysAbove()
        {
            var approach = new OrbitSegment
            {
                startUT = 1000.0, endUT = 51174.9, bodyName = "Duna", semiMajorAxis = -545725.0,
                eccentricity = 1.4998, epoch = 1000.0,
                meanAnomalyAtEpoch = -Math.Sqrt(DunaMu / Math.Pow(545725.0, 3)) * 60000.0,
            };
            Assert.True(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(approach, DunaSurface));
            Assert.Equal((1000.0, 51174.9), Assert.Single(GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                new List<OrbitSegment> { approach }, DunaSurface)));
            Assert.Equal(new[] { 0 }, GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                new List<OrbitSegment> { approach }, 900.0, 60000.0, 200.0, DunaSurface));

            OrbitSegment toTheGround = approach;
            toTheGround.endUT = 1000.0 + 60000.0;
            Assert.True(GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(toTheGround, DunaSurface));
            Assert.True(GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(approach,
                (string n, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo i) =>
                {
                    i = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = 320000.0 };
                    return true;
                }));
            Assert.True(GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(
                Fw23RecordedCheckpointConic(), KerbinSurface));
        }

        /// <summary>
        /// Lane FFL-25's second launch: the way home from Minmus, aimed anew, is an ellipse whose low point is 460 km
        /// under Kerbin's ground, left by a burn long before it gets there. No sample follows it, so its orbit draws it;
        /// left out, the map kept the ship at Minmus. The same ellipse as recorded, or flown to the ground, stays out.
        /// </summary>
        [Fact]
        public void CoastAimedForALaunch_IsDrawnByItsOrbit_WhileItsSpanStaysAbove()
        {
            const double Sma = 23233607.0;
            var home = new OrbitSegment
            {
                startUT = 306412.0, endUT = 330000.0, bodyName = "Kerbin", semiMajorAxis = Sma, eccentricity = 0.9940,
                epoch = 306412.0, meanAnomalyAtEpoch = Math.PI, isAimedCoast = true,
            };
            Assert.True(GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface(home, KerbinSurface));
            Assert.Equal((306412.0, 330000.0), Assert.Single(GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                new List<OrbitSegment> { home }, KerbinSurface)));
            Assert.Equal(306412.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                new List<OrbitSegment> { home }, 300000.0, 400000.0, KerbinSurface));

            OrbitSegment recorded = home;
            recorded.isAimedCoast = false;
            Assert.True(GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(recorded, KerbinSurface));
            OrbitSegment toTheGround = home;
            toTheGround.endUT = home.startUT + Math.PI * Math.Sqrt(Sma * Sma * Sma / 3.5316e12);
            Assert.True(GhostTrajectoryPolylineRenderer.IsSegmentExcludedFromOrbitOwnership(toTheGround, KerbinSurface));
        }

        /// <summary>
        /// The rule that no later orbit is drawn ahead of a looped ship holds for the hyperbola the map draws
        /// as an orbit too: the line stops where it begins, unless the ship is on it.
        /// </summary>
        [Fact]
        public void RecordedHyperbolaAimedUnderground_AheadOfTheShip_StopsTheLine()
        {
            var escape = new OrbitSegment
            {
                startUT = 2000.0, endUT = 52174.9, bodyName = "Duna", semiMajorAxis = -545725.0,
                eccentricity = 1.4998, epoch = 2000.0,
                meanAnomalyAtEpoch = -Math.Sqrt(DunaMu / Math.Pow(545725.0, 3)) * 60000.0,
            };
            var segs = new List<OrbitSegment> { escape };
            foreach (double head in new[] { 100.0, 1500.0, 1999.0 })
            {
                double stop = GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(segs, head, 60000.0, DunaSurface);
                Assert.Equal(2000.0, stop);
                Assert.Empty(GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                    segs, 0.0, stop, head, DunaSurface));
            }
            Assert.Equal(60000.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(segs, 3000.0, 60000.0, DunaSurface));

            // One flown on past the ground is a descent, drawn as a leg, and stops nothing.
            escape.endUT = 62000.0;
            Assert.Equal(70000.0, GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                new List<OrbitSegment> { escape }, 100.0, 70000.0, DunaSurface));
        }

        private const double DunaMu = 301363211975.09772;

        private static bool DunaSurface(string name, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info)
        {
            info = new GhostTrajectoryPolylineRenderer.BodySurfaceInfo { radius = 320000.0, gravParameter = DunaMu };
            return name == "Duna";
        }

        // ---- FAR-WATCH-PREDICTED-COAST-MAP-LINE (FW-23 flight 2026-11-30_1802) ----
        // The forward pass does not read rec.OrbitSegments: it reads each chain member's list
        // through TrajectoryMath.CoalesceSameOrbitFragments. The finalizer's coast and descent are
        // the SAME conic split at atmosphere entry, so a coalesce that merged them handed the
        // selector one conic whose span reaches the ground: excluded from orbit ownership, no arc,
        // no line along the coast for the whole flight. The cells below go through the coalesce.

        /// <summary>The FW-23 recorded checkpoint conic before the tail (sma 791370, ecc 0.4412,
        /// periapsis radius 442 km, so it is a recorded below-surface conic FIX #27 excludes).</summary>
        private static OrbitSegment Fw23RecordedCheckpointConic()
        {
            return new OrbitSegment
            {
                startUT = 216.70000000003705,
                endUT = 1041.7928338768686,
                bodyName = "Kerbin",
                semiMajorAxis = 791370.05283977953,
                eccentricity = 0.44124279173795367,
                inclination = 0.51005677923359127,
                longitudeOfAscendingNode = 188.36293255144545,
                argumentOfPeriapsis = 108.42656232834156,
                meanAnomalyAtEpoch = 0.87060522290754561,
                epoch = 216.70000000003705,
                isPredicted = false
            };
        }

        [Fact]
        public void PredictedTail_CoalesceKeepsTheAtmosphereEntrySplit()
        {
            var rec = MakePredictedTailRecording();
            Assert.True(TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(
                rec.OrbitSegments[0], rec.OrbitSegments[1]),
                "the coast and the descent must be the same conic, or this cell tests nothing");

            var coalesced = TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments);

            Assert.Same(rec.OrbitSegments, coalesced);
            Assert.Equal(2, coalesced.Count);
            Assert.Equal(TailAtmosphereEntryUT, coalesced[0].endUT, 3);
        }

        [Fact]
        public void PredictedTail_ForwardPassOverCoalescedSegments_DrawsTheCoastUnderTheHead()
        {
            // The FW-23 member list as the forward pass builds it: the recorded checkpoint conic,
            // then the predicted coast and descent, coalesced; the head on the coast at UT 1500;
            // a Destroyed ending. Since map icons step 9 the crash flight has a map vessel, so the
            // current arc is the pass's to draw on a frame its stock line is held off.
            var segs = new List<OrbitSegment>
            {
                Fw23RecordedCheckpointConic(),
                TailSegment(TailCoastStartUT, TailAtmosphereEntryUT, predicted: true),
                TailSegment(TailAtmosphereEntryUT, TailImpactUT, predicted: true),
            };
            var memberCoalesced = TrajectoryMath.CoalesceSameOrbitFragments(segs);
            const double headUT = 1500.0;

            var window = ForwardRenderWindow.ComputeForwardWindow(
                memberCoalesced, headUT, body => KerbinGravParameter, TailImpactUT, 32.9);
            Assert.True(window.HasForwardRange);
            Assert.Equal(TailCoastStartUT, memberCoalesced[window.CurrentIndex].startUT, 3);

            bool includeCurrentArc = GhostTrajectoryPolylineRenderer.ShouldForwardDrawCurrentArc(
                4242u, TerminalState.Destroyed, stockLineShownThisFrame: false);
            Assert.True(includeCurrentArc);

            var picked = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                memberCoalesced, window.RunStartUT, window.StopUT, headUT, KerbinSurface,
                includeCurrentArc);

            Assert.Single(picked);
            var arc = memberCoalesced[picked[0]];
            Assert.True(arc.isPredicted);
            Assert.Equal(TailCoastStartUT, arc.startUT, 3);
            Assert.Equal(TailAtmosphereEntryUT, arc.endUT, 3);
        }

        [Fact]
        public void PredictedTail_CoalescedCoverAgreesWithTheRawCover()
        {
            // The Director's ChainAssembler builds its cover from the COALESCED list and the
            // polyline builder from the raw one; both must give the coast to the orbit line, or the
            // Director calls the coast a traced span no leg covers.
            var rec = MakePredictedTailRecording();
            var raw = GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                rec.OrbitSegments, KerbinSurface);
            var coalesced = GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(
                TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments), KerbinSurface);

            Assert.Equal(raw, coalesced);
            Assert.Single(coalesced);
            Assert.Equal(TailAtmosphereEntryUT, coalesced[0].endUT, 3);
        }


        [Fact]
        public void PredictedTail_WithoutGravParameter_StillDrawsAsOneLeg()
        {
            // FAIL-CLOSED control: a provider that fills only the radius (every pre-2026-09-08
            // caller) cannot run the span test, so neither predicted conic is orbit-owned and the
            // WHOLE tail is sampled into legs. Degraded shape, never a hole.
            var rec = MakePredictedTailRecording();

            var arcIndices = GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                rec.OrbitSegments, LastRecordedUT, TailImpactUT + 50.0, 200.0,
                KerbinSurfaceRadiusOnly);
            Assert.Empty(arcIndices);

            var legs = GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                rec, KerbinSurfaceRadiusOnly, ConicSampler);
            var spans = new List<(double startUT, double endUT)>();
            for (int i = 0; i < legs.Count; i++) spans.Add((legs[i].startUT, legs[i].endUT));
            Assert.True(
                LargestHole(spans, TailCoastStartUT, TailImpactUT)
                    <= GhostTrajectoryPolylineRenderer.GapFillMinSeconds,
                "with no gravitational parameter the tail must still be covered, as legs");
        }

        [Fact]
        public void FillFramelessGapsFromConics_InsertsNothingForATailConic()
        {
            // Documents the interior-only loop that made the defect possible, so a future change
            // that extends the filler flips a STATED expectation instead of moving silently. The
            // tail is covered by FillPredictedTailFromConics, not by this pass.
            var rec = MakePredictedTailRecording();
            var pts = new List<TrajectoryPoint>
            {
                MakePoint(900.0, 0.0, -74.0, 400000.0),
                MakePoint(LastRecordedUT, 0.0, -74.0, 540710.0)
            };

            int inserted = GhostTrajectoryPolylineRenderer.FillFramelessGapsFromConics(
                pts, rec, KerbinSurface, ConicSampler);

            Assert.Equal(0, inserted);
        }

        [Fact]
        public void PredictedTailBuild_LogsTheTailCounters()
        {
            var rec = MakePredictedTailRecording();
            GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec, KerbinSurface, ConicSampler);
            Assert.Contains(logLines, l =>
                l.Contains("Polyline build: rec=rec-predicted-tail")
                && l.Contains("predictedTailSegs=1")
                && !l.Contains("predictedTailPts=0"));
        }
    }
}
