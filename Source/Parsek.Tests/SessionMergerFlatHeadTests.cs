using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The merge keeps flat samples that lie before the first TrackSection as their own
    /// section when their frame is unambiguous (todo MERGE-DROPS-FLAT-HEAD-BEFORE-FIRST-SECTION):
    /// a ground part whose head was saved flat-only while the background recorder held its
    /// sections, then restored by a load, must not start 150 s late after the commit.
    /// </summary>
    [Collection("Sequential")]
    public class SessionMergerFlatHeadTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        private const double GroundLat = -2.1365;
        private const double GroundLon = -16.9034;

        public SessionMergerFlatHeadTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            SessionMerger.LiveBodyRadiusReaderForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static TrajectoryPoint Pt(
            double ut, double lat = GroundLat, double lon = GroundLon, double alt = 0.0,
            string body = "Minmus", Vector3 velocity = default(Vector3))
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = lat,
                longitude = lon,
                altitude = alt,
                bodyName = body,
                rotation = Quaternion.identity,
                velocity = velocity,
                recordedGroundClearance = double.NaN,
            };
        }

        private static List<TrajectoryPoint> Run(double fromUT, double toUT, double step,
            double lat = GroundLat, double lon = GroundLon, double alt = 0.0,
            Vector3 velocity = default(Vector3))
        {
            var points = new List<TrajectoryPoint>();
            for (double ut = fromUT; ut <= toUT + 1e-9; ut += step)
                points.Add(Pt(ut, lat, lon, alt, velocity: velocity));
            return points;
        }

        private static TrackSection Section(
            List<TrajectoryPoint> frames,
            ReferenceFrame referenceFrame = ReferenceFrame.Absolute,
            SegmentEnvironment env = SegmentEnvironment.SurfaceStationary,
            TrackSectionSource source = TrackSectionSource.Background)
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = referenceFrame,
                startUT = frames[0].ut,
                endUT = frames[frames.Count - 1].ut,
                source = source,
                sampleRateHz = 5f,
                frames = new List<TrajectoryPoint>(frames),
                bodyFixedFrames = referenceFrame == ReferenceFrame.Relative
                    ? new List<TrajectoryPoint>(frames)
                    : null,
                checkpoints = new List<OrbitSegment>(),
                anchorRecordingId = referenceFrame == ReferenceFrame.Relative ? "anchor-rec" : null,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };
        }

        private static Recording Rec(string id, List<TrajectoryPoint> flat, params TrackSection[] sections)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Go-ob ED Monitor",
                TreeId = "test-tree",
                VesselPersistentId = 2914656869,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                Points = flat,
                TrackSections = sections.ToList(),
                PartEvents = new List<PartEvent>(),
            };
        }

        private static RecordingTree Tree(Recording rec)
        {
            var tree = new RecordingTree
            {
                Id = "tree-flat-head",
                TreeName = "Flat Head",
                RootRecordingId = rec.RecordingId,
                ActiveRecordingId = rec.RecordingId,
            };
            tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        // The logged case: the head (placement .. the save) is flat only, a boundary
        // sample opens the resumed section, and boundary samples sit between sections.
        private static Recording GroundPartAfterSaveLoad(out int headCount)
        {
            List<TrajectoryPoint> head = Run(1000.0, 1149.0, 0.25);
            headCount = head.Count;
            List<TrajectoryPoint> first = Run(1150.0, 1194.0, 0.25);
            List<TrajectoryPoint> second = Run(4000.0, 4032.0, 0.25);

            var flat = new List<TrajectoryPoint>(head);
            flat.Add(Pt(1150.0));
            flat.AddRange(first);
            flat.Add(Pt(1194.0));
            flat.Add(Pt(4000.0));
            flat.AddRange(second);
            flat.Add(Pt(4032.0));
            return Rec("rec-ground-part", flat, Section(first), Section(second));
        }

        [Fact]
        public void MergeTree_FlatHeadBeforeFirstSection_IsKeptAsItsOwnSection()
        {
            Recording rec = GroundPartAfterSaveLoad(out int headCount);

            Recording merged = SessionMerger.MergeTree(Tree(rec))["rec-ground-part"];

            Assert.Equal(1000.0, merged.Points[0].ut);
            Assert.Equal(3, merged.TrackSections.Count);
            TrackSection headSection = merged.TrackSections[0];
            Assert.Equal(ReferenceFrame.Absolute, headSection.referenceFrame);
            Assert.Equal(SegmentEnvironment.SurfaceStationary, headSection.environment);
            Assert.Equal(TrackSectionSource.Background, headSection.source);
            Assert.Equal(1000.0, headSection.startUT);
            Assert.Equal(1150.0, headSection.endUT);
            Assert.Equal(headCount, headSection.frames.Count);
            Assert.False(headSection.isBoundarySeam);

            // The ghost activates at placement, not at the resumed section.
            Assert.Equal(1000.0, PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(merged));
            // Flat and sections agree, so the write is section-authoritative and an
            // optimizer flat rebuild keeps the head.
            Assert.True(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(merged));
            Assert.True(TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(
                merged, allowRelativeSections: true));
            Assert.Equal(1000.0, merged.Points[0].ut);
            // Playback before the resumed section reads the head section's frames.
            Assert.Equal(0, TrajectoryMath.FindTrackSectionForUT(merged.TrackSections, 1100.0));

            Assert.Contains(logLines, l => l.Contains("[Merger]")
                && l.Contains("recovered flat head as section recording='rec-ground-part'")
                && l.Contains("points=" + headCount));
        }

        [Fact]
        public void MergeTree_FlatHeadWithFlatTail_KeepsBothAndTheTailRuleIsUnchanged()
        {
            List<TrajectoryPoint> head = Run(1000.0, 1010.0, 0.5);
            List<TrajectoryPoint> first = Run(1011.0, 1020.0, 0.5);
            List<TrajectoryPoint> tail = Run(1020.5, 1030.0, 0.5);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            flat.AddRange(tail);
            Recording rec = Rec("rec-head-tail", flat, Section(first));

            Recording merged = SessionMerger.MergeTree(Tree(rec))["rec-head-tail"];

            Assert.Equal(flat.Count, merged.Points.Count);
            Assert.Equal(1000.0, merged.Points[0].ut);
            Assert.Equal(1030.0, merged.Points[merged.Points.Count - 1].ut);
            Assert.Equal(2, merged.TrackSections.Count);
            Assert.Contains(logLines, l => l.Contains("recording='rec-head-tail'")
                && l.Contains("flatSync=preserved-flat-copy"));
        }

        [Fact]
        public void MergeTree_FlatTailOnly_IsUnchanged()
        {
            List<TrajectoryPoint> first = Run(1000.0, 1010.0, 0.5);
            List<TrajectoryPoint> tail = Run(1010.5, 1020.0, 0.5);
            var flat = new List<TrajectoryPoint>(first);
            flat.AddRange(tail);
            Recording rec = Rec("rec-tail", flat, Section(first));

            Recording merged = SessionMerger.MergeTree(Tree(rec))["rec-tail"];

            Assert.Single(merged.TrackSections);
            Assert.Equal(flat.Count, merged.Points.Count);
            Assert.Contains(logLines, l => l.Contains("recording='rec-tail'")
                && l.Contains("flatSync=preserved-flat-copy"));
            Assert.DoesNotContain(logLines, l => l.Contains("flat head"));
        }

        [Fact]
        public void MergeTree_RelativeOffsetHead_IsNotReadAsLatLonAlt()
        {
            // Anchor-local metre offsets (a few metres along the anchor's axes) written as
            // flat samples while their Relative section was still in the recorder: read as
            // lat/lon/alt they sit degrees away from the vessel.
            List<TrajectoryPoint> offsetHead = Run(1000.0, 1010.0, 0.5, lat: 3.2, lon: -1.4, alt: 0.6);
            List<TrajectoryPoint> first = Run(1011.0, 1020.0, 0.5);
            var flat = new List<TrajectoryPoint>(offsetHead);
            flat.AddRange(first);
            Recording rec = Rec("rec-offset-head", flat, Section(first));

            Recording merged = SessionMerger.MergeTree(Tree(rec))["rec-offset-head"];

            Assert.Single(merged.TrackSections);
            Assert.Equal(1011.0, merged.Points[0].ut);
            Assert.DoesNotContain(merged.Points, p => p.latitude == 3.2);
            Assert.Contains(logLines, l => l.Contains("flat head kept out recording='rec-offset-head'")
                && l.Contains("reason=junction-discontinuous"));
        }

        [Fact]
        public void MergeTree_HeadInRecordingWithRelativeSection_IsRefused()
        {
            List<TrajectoryPoint> head = Run(1000.0, 1010.0, 0.5);
            List<TrajectoryPoint> first = Run(1011.0, 1020.0, 0.5);
            List<TrajectoryPoint> relative = Run(1021.0, 1030.0, 0.5, lat: 4.0, lon: 2.0, alt: 1.0);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            flat.AddRange(relative);
            Recording rec = Rec("rec-relative", flat,
                Section(first), Section(relative, ReferenceFrame.Relative));

            Recording merged = SessionMerger.MergeTree(Tree(rec))["rec-relative"];

            Assert.Equal(2, merged.TrackSections.Count);
            Assert.True(merged.Points[0].ut >= 1011.0);
            Assert.Contains(logLines, l => l.Contains("flat head kept out recording='rec-relative'")
                && l.Contains("reason=relative-section-present"));
        }

        [Fact]
        public void MergeTree_ParentAnchoredHead_IsRefused()
        {
            List<TrajectoryPoint> head = Run(1000.0, 1010.0, 0.5);
            List<TrajectoryPoint> first = Run(1011.0, 1020.0, 0.5);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            Recording rec = Rec("rec-debris", flat, Section(first));
            rec.ParentAnchorRecordingId = "rec-parent";
            rec.IsDebris = true;

            Recording merged = SessionMerger.MergeTree(Tree(rec))["rec-debris"];

            Assert.Single(merged.TrackSections);
            Assert.Equal(1011.0, merged.Points[0].ut);
            Assert.Contains(logLines, l => l.Contains("flat head kept out recording='rec-debris'")
                && l.Contains("reason=parent-anchored"));
        }

        [Fact]
        public void TryBuildFlatHeadSection_FirstSectionWithoutFrames_IsRefused()
        {
            List<TrajectoryPoint> head = Run(1000.0, 1010.0, 0.5);
            var checkpoint = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 1011.0,
                endUT = 1100.0,
                source = TrackSectionSource.Checkpoint,
                checkpoints = new List<OrbitSegment> { new OrbitSegment { startUT = 1011.0, endUT = 1100.0, bodyName = "Minmus" } },
            };
            Recording rec = Rec("rec-cp", head, checkpoint);

            Assert.False(SessionMerger.TryBuildFlatHeadSection(
                rec, rec.TrackSections, rec.TrackSections, out _, out _, out string reason));
            Assert.Equal("first-section-not-absolute-frames", reason);
        }

        [Fact]
        public void TryBuildFlatHeadSection_JumpInsideTheHead_IsRefused()
        {
            // An Absolute run after an offset run: the last head sample joins the section,
            // but the step between the runs does not.
            List<TrajectoryPoint> head = Run(1000.0, 1005.0, 0.5, lat: 3.2, lon: -1.4, alt: 0.6);
            head.AddRange(Run(1005.5, 1010.0, 0.5));
            List<TrajectoryPoint> first = Run(1011.0, 1020.0, 0.5);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            Recording rec = Rec("rec-jump", flat, Section(first));

            Assert.False(SessionMerger.TryBuildFlatHeadSection(
                rec, rec.TrackSections, rec.TrackSections, out _, out _, out string reason));
            Assert.Equal("discontinuous", reason);
        }

        // A run along the equator at a steady ground speed over a body of the given radius.
        private static List<TrajectoryPoint> EquatorRun(
            string body, double radius, double speed, double fromUT, double toUT, double originUT)
        {
            var points = new List<TrajectoryPoint>();
            for (double ut = fromUT; ut <= toUT + 1e-9; ut += 1.0)
                points.Add(Pt(ut, lat: 0.0, lon: speed * (ut - originUT) / radius * 180.0 / Math.PI,
                    body: body, velocity: new Vector3((float)speed, 0f, 0f)));
            return points;
        }

        private static bool BuildEquatorHead(
            string body, double radius, double speed, double headLonShiftDeg,
            out TrackSection built, out double junction, out string reason)
        {
            List<TrajectoryPoint> head = EquatorRun(body, radius, speed, 1000.0, 1010.0, 1000.0);
            for (int i = 0; i < head.Count; i++)
            {
                TrajectoryPoint p = head[i];
                p.longitude += headLonShiftDeg;
                head[i] = p;
            }
            List<TrajectoryPoint> first = EquatorRun(body, radius, speed, 1011.0, 1020.0, 1000.0);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            Recording rec = Rec("rec-body-radius", flat, Section(first, env: SegmentEnvironment.ExoBallistic));
            return SessionMerger.TryBuildFlatHeadSection(
                rec, rec.TrackSections, rec.TrackSections, out built, out junction, out reason);
        }

        [Fact]
        public void TryBuildFlatHeadSection_SmallPackMoon_MeasuredWithTheLiveRadius_IsKept()
        {
            // A 60 km moon of a planet pack: read with Kerbin's 600 km every step is ten times
            // too long, so a genuine head was refused as discontinuous.
            SessionMerger.LiveBodyRadiusReaderForTesting = n => n == "Tekto-Moon" ? 60000.0 : (double?)null;
            bool ok = BuildEquatorHead("Tekto-Moon", 60000.0, 200.0, 0.0,
                out TrackSection head, out double junction, out string reason);
            Assert.True(ok, "reason=" + reason);
            Assert.Equal("recovered", reason);
            Assert.Equal(11, head.frames.Count);
            Assert.InRange(junction, 199.0, 201.0);
        }

        [Fact]
        public void TryBuildFlatHeadSection_LargePackPlanet_MeasuredWithTheLiveRadius_IsRefused()
        {
            // The mirror: on a body larger than Kerbin a real jump read too short was accepted.
            SessionMerger.LiveBodyRadiusReaderForTesting = n => n == "Big" ? 12000000.0 : (double?)null;
            // 0.01 deg is 2.1 km on this planet, 105 m on Kerbin.
            Assert.False(BuildEquatorHead("Big", 12000000.0, 200.0, -0.01,
                out _, out _, out string reason));
            Assert.Equal("junction-discontinuous", reason);
        }

        [Fact]
        public void TryBuildFlatHeadSection_StockSunAndResizedStockBody_UseTheirOwnRadius()
        {
            // No live registry: KSP names the star "Sun", which the old table did not hold.
            Assert.False(BuildEquatorHead("Sun", 261600000.0, 200.0, -0.001,
                out _, out _, out string sunReason));
            Assert.Equal("junction-discontinuous", sunReason);
            // A pack that rescales a stock body: the live radius wins over the stock table.
            SessionMerger.LiveBodyRadiusReaderForTesting = n => n == "Tylo" ? 60000.0 : (double?)null;
            Assert.True(BuildEquatorHead("Tylo", 60000.0, 200.0, 0.0, out _, out _, out string tylo),
                "reason=" + tylo);
        }

        [Fact]
        public void TryBuildFlatHeadSection_LongGapAtSpeed_IsRefusedAsUnmeasurable()
        {
            var orbital = new Vector3(0f, 0f, 2200f);
            List<TrajectoryPoint> head = Run(1000.0, 1002.0, 0.5, alt: 80000.0, velocity: orbital);
            List<TrajectoryPoint> first = Run(4000.0, 4002.0, 0.5, alt: 80000.0, velocity: orbital);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            Recording rec = Rec("rec-gap", flat,
                Section(first, env: SegmentEnvironment.ExoBallistic));

            Assert.False(SessionMerger.TryBuildFlatHeadSection(
                rec, rec.TrackSections, rec.TrackSections, out _, out _, out string reason));
            Assert.Equal("junction-step-unmeasurable", reason);
        }

        [Fact]
        public void TryBuildFlatHeadSection_LandedAcrossALongRailsGap_IsKept()
        {
            // A landed vessel does not move while on rails, so a long gap still proves the frame.
            List<TrajectoryPoint> head = Run(1000.0, 1001.0, 0.5);
            List<TrajectoryPoint> first = Run(5000.0, 5005.0, 0.5);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            Recording rec = Rec("rec-landed-gap", flat, Section(first));

            Assert.True(SessionMerger.TryBuildFlatHeadSection(
                rec, rec.TrackSections, rec.TrackSections,
                out TrackSection head0, out double junction, out string reason));
            Assert.Equal("recovered", reason);
            Assert.Equal(3, head0.frames.Count);
            Assert.Equal(5000.0, head0.endUT);
            Assert.True(junction < 1.0);
        }

        [Fact]
        public void TryBuildFlatHeadSection_MovingHeadUnderAStationaryLabel_IsRefused()
        {
            // A rover that drove, then parked before the save: its drive must not be
            // stored under the parked section's SurfaceStationary label.
            var driving = new Vector3(0f, 0f, 8f);
            List<TrajectoryPoint> head = Run(1000.0, 1004.0, 0.5, velocity: driving);
            List<TrajectoryPoint> first = Run(1004.5, 1010.0, 0.5);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            Recording rec = Rec("rec-rover", flat, Section(first));

            Assert.False(SessionMerger.TryBuildFlatHeadSection(
                rec, rec.TrackSections, rec.TrackSections, out _, out _, out string reason));
            Assert.Equal("surface-label-head-moving", reason);
        }

        [Fact]
        public void TryBuildFlatHeadSection_AirborneHeadUnderASurfaceLabel_IsRefused()
        {
            // A plane that landed before the save: its flight must not be stored under the
            // landed section's surface label, even at a slow final approach.
            var slow = new Vector3(0f, 0f, 3f);
            List<TrajectoryPoint> head = Run(1000.0, 1002.0, 0.5, alt: 400.0, velocity: slow);
            head.AddRange(Run(1002.5, 1003.0, 0.5, alt: 0.0, velocity: slow));
            List<TrajectoryPoint> first = Run(1003.5, 1010.0, 0.5);
            var flat = new List<TrajectoryPoint>(head);
            flat.AddRange(first);
            Recording rec = Rec("rec-plane", flat, Section(first, env: SegmentEnvironment.SurfaceMobile));

            Assert.False(SessionMerger.HeadFitsSurfaceLabel(
                rec.Points, head.Count, rec.TrackSections[0], out string reason));
            Assert.Equal("surface-label-head-altitude", reason);
        }

        [Fact]
        public void TryBuildFlatHeadSection_NoHead_ReportsNoHead()
        {
            List<TrajectoryPoint> first = Run(1000.0, 1010.0, 0.5);
            Recording rec = Rec("rec-no-head", new List<TrajectoryPoint>(first), Section(first));

            Assert.False(SessionMerger.TryBuildFlatHeadSection(
                rec, rec.TrackSections, rec.TrackSections, out _, out _, out string reason));
            Assert.Equal("no-head", reason);
        }
    }
}
