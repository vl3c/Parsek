using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="GhostMapPlacementResolver"/>: the one plain-icon position both the flight map
    /// marker and the Tracking Station marker read (map icons plan, step 3). The tables walk
    /// each rule over <see cref="RecordingBuilder"/> fixtures loaded through the sidecar codec
    /// (tail, slide, docking stretch, single sample, checkpoint, outside the span); the parity
    /// cells prove the scenes cannot disagree (one resolver, an answer independent of each
    /// scene's waypoint cache, no private resolver left in either scene file).
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapPlacementResolverTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostMapPlacementResolverTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- fixtures ----

        private static Recording Load(RecordingBuilder builder, string id,
            TerminalState? terminal = null, double explicitEndUT = double.NaN)
        {
            var rec = new Recording { RecordingId = id, VesselName = id };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(builder.BuildTrajectoryNode(), rec);
            rec.TerminalStateValue = terminal;
            rec.ExplicitEndUT = explicitEndUT;
            return rec;
        }

        private static TrajectoryPoint Pt(double ut, double lat, double lon, double alt, string body = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt,
                bodyName = body, rotation = Quaternion.identity
            };
        }

        /// <summary>An ascent: points every 10 s from 100 to 120.</summary>
        private static Recording Ascent()
        {
            return Load(new RecordingBuilder("Ascent")
                .WithRecordingId("ascent")
                .AddPoint(100.0, 0.0, 0.0, 1000.0)
                .AddPoint(110.0, 1.0, 2.0, 2000.0)
                .AddPoint(120.0, 2.0, 4.0, 3000.0), "ascent");
        }

        /// <summary>A crash: points to 200, a predicted coast 200 to 300.</summary>
        private static Recording CrashTail()
        {
            return Load(new RecordingBuilder("Crash")
                .WithRecordingId("crash")
                .AddPoint(100.0, 1.0, 2.0, 50000.0)
                .AddPoint(200.0, 3.0, 4.0, 60000.0)
                .AddOrbitSegment(200.0, 300.0, isPredicted: true),
                "crash", TerminalState.Destroyed, 300.0);
        }

        /// <summary>A late predicted tail: points to 200, the tail from 290 (a 90 s gap) to 400.</summary>
        private static Recording LateTail()
        {
            return Load(new RecordingBuilder("Late")
                .WithRecordingId("late")
                .AddPoint(190.0, 1.0, 2.0, 59000.0)
                .AddPoint(200.0, 3.0, 4.0, 60000.0)
                .AddOrbitSegment(290.0, 400.0, isPredicted: true),
                "late", TerminalState.Destroyed, 400.0);
        }

        /// <summary>
        /// A docking replay: Absolute 100-110, a Relative stretch 110-130 whose body-fixed
        /// frames cover only 112-128 (anchor-local metres in its frames), Absolute 130-140.
        /// </summary>
        private static Recording Docking(bool withShadow = true)
        {
            var relative = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                source = TrackSectionSource.Active,
                startUT = 110.0,
                endUT = 130.0,
                anchorRecordingId = "station",
                sampleRateHz = 1f,
                frames = new List<TrajectoryPoint>
                {
                    Pt(110.0, 500.0, 600.0, 700.0),
                    Pt(120.0, 510.0, 610.0, 710.0),
                    Pt(129.0, 520.0, 620.0, 720.0),
                },
                bodyFixedFrames = withShadow
                    ? new List<TrajectoryPoint>
                    {
                        Pt(112.0, 10.0, 20.0, 80000.0),
                        Pt(128.0, 12.0, 24.0, 80400.0),
                    }
                    : null,
            };
            var before = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 100.0,
                endUT = 110.0,
                sampleRateHz = 1f,
                frames = new List<TrajectoryPoint> { Pt(100.0, 9.0, 18.0, 79000.0), Pt(108.0, 9.8, 19.6, 79800.0) },
            };
            var after = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Active,
                startUT = 130.0,
                endUT = 140.0,
                sampleRateHz = 1f,
                frames = new List<TrajectoryPoint> { Pt(130.0, 12.2, 24.4, 80500.0), Pt(140.0, 13.0, 26.0, 81000.0) },
            };
            var builder = new RecordingBuilder("Docking").WithRecordingId("docking")
                .AddTrackSection(before).AddTrackSection(relative).AddTrackSection(after);
            foreach (TrajectoryPoint p in before.frames) builder.AddPoint(p.ut, p.latitude, p.longitude, p.altitude);
            foreach (TrajectoryPoint p in relative.frames) builder.AddPoint(p.ut, p.latitude, p.longitude, p.altitude);
            foreach (TrajectoryPoint p in after.frames) builder.AddPoint(p.ut, p.latitude, p.longitude, p.altitude);
            Recording rec = Load(builder, "docking");
            // The codec keeps or rebuilds the flat list; the shadow is a section payload, so
            // set it back on the loaded section if the builder copy dropped it.
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection s = rec.TrackSections[i];
                if (s.referenceFrame == ReferenceFrame.Relative && withShadow
                    && (s.bodyFixedFrames == null || s.bodyFixedFrames.Count == 0))
                {
                    s.bodyFixedFrames = relative.bodyFixedFrames;
                    rec.TrackSections[i] = s;
                }
            }
            return rec;
        }

        /// <summary>A parent-anchored stretch whose body-fixed primary holds one sample.</summary>
        private static Recording SingleShadowSample()
        {
            var rec = new Recording
            {
                RecordingId = "single-shadow",
                Points = new List<TrajectoryPoint> { Pt(100.0, 500.0, 600.0, 700.0), Pt(110.0, 510.0, 610.0, 710.0) },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100.0,
                        endUT = 110.0,
                        frames = new List<TrajectoryPoint> { Pt(100.0, 500.0, 600.0, 700.0), Pt(110.0, 510.0, 610.0, 710.0) },
                        bodyFixedFrames = new List<TrajectoryPoint> { Pt(105.0, 1.0, 2.0, 1000.0) },
                    }
                }
            };
            return rec;
        }

        /// <summary>A one-point recording (a ghost that existed for one sample).</summary>
        private static Recording SinglePoint()
        {
            return Load(new RecordingBuilder("One").WithRecordingId("one")
                .AddPoint(100.0, 5.0, 6.0, 700.0), "one");
        }

        /// <summary>
        /// A background recording that ended at rest: points 100 to 120 and an end the recorder
        /// kept raising to 5000 (no orbit segment, no tail), with the given ending.
        /// </summary>
        private static Recording LateEnd(string id, TerminalState? terminal)
        {
            return Load(new RecordingBuilder(id).WithRecordingId(id)
                .AddPoint(100.0, 0.0, 0.0, 1000.0)
                .AddPoint(110.0, 1.0, 2.0, 500.0)
                .AddPoint(120.0, 2.0, 4.0, 80.0), id, terminal, 5000.0);
        }

        /// <summary>Absolute 100-110, an on-rails orbit checkpoint 110-200, Absolute 200-210.</summary>
        private static Recording Checkpoint()
        {
            var seg = new OrbitSegment
            {
                startUT = 110.0, endUT = 200.0, bodyName = "Kerbin",
                semiMajorAxis = 700000.0, eccentricity = 0.0,
            };
            return Load(new RecordingBuilder("Checkpoint").WithRecordingId("checkpoint")
                .AddTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute,
                    TrackSectionSource.Active, 100.0, 110.0,
                    frames: new List<TrajectoryPoint> { Pt(100.0, 0.0, 0.0, 70000.0), Pt(110.0, 1.0, 1.0, 71000.0) })
                .AddOrbitalCheckpointSection(110.0, 200.0, seg)
                .AddTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute,
                    TrackSectionSource.Active, 200.0, 210.0,
                    frames: new List<TrajectoryPoint> { Pt(200.0, 5.0, 5.0, 72000.0), Pt(210.0, 6.0, 6.0, 72500.0) })
                .AddPoint(100.0, 0.0, 0.0, 70000.0)
                .AddPoint(110.0, 1.0, 1.0, 71000.0)
                .AddPoint(200.0, 5.0, 5.0, 72000.0)
                .AddPoint(210.0, 6.0, 6.0, 72500.0), "checkpoint");
        }

        /// <summary>
        /// The V3L Eve shape (todo MAP-ICON-STALE-FLIGHT-MESH-POSE): Absolute 100-110, a 0.66 s
        /// on-rails orbit checkpoint 110.38-111.04, Absolute 111.04-120 (one second from the end of
        /// the section before to the start of the one after). <paramref name="leading"/> puts the
        /// short checkpoint first instead (99.34-100), with no section before it.
        /// </summary>
        private static Recording ShortCheckpoint(bool leading = false)
        {
            double cpStart = leading ? 99.34 : 110.38;
            double cpEnd = leading ? 100.0 : 111.04;
            var seg = new OrbitSegment
            {
                startUT = cpStart, endUT = cpEnd, bodyName = "Kerbin",
                semiMajorAxis = 700000.0, eccentricity = 0.0,
            };
            var builder = new RecordingBuilder("ShortCheckpoint").WithRecordingId("short-checkpoint");
            if (leading)
                builder = builder.AddOrbitalCheckpointSection(cpStart, cpEnd, seg);
            builder = builder.AddTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute,
                TrackSectionSource.Active, 100.0, 110.0,
                frames: new List<TrajectoryPoint> { Pt(100.0, 0.0, 0.0, 70000.0), Pt(110.0, 1.0, 1.0, 71000.0) });
            if (!leading)
                builder = builder.AddOrbitalCheckpointSection(cpStart, cpEnd, seg);
            builder = builder.AddTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute,
                    TrackSectionSource.Active, 111.04, 120.0,
                    frames: new List<TrajectoryPoint> { Pt(111.04, 1.1, 1.1, 71100.0), Pt(120.0, 2.0, 2.0, 72000.0) })
                .AddPoint(100.0, 0.0, 0.0, 70000.0)
                .AddPoint(110.0, 1.0, 1.0, 71000.0)
                .AddPoint(111.04, 1.1, 1.1, 71100.0)
                .AddPoint(120.0, 2.0, 2.0, 72000.0);
            return Load(builder, leading ? "short-checkpoint-first" : "short-checkpoint");
        }

        private static GhostMapPlacementResolver.PlacementPlan Plan(Recording rec, double ut)
        {
            int cache = -1;
            return GhostMapPlacementResolver.Plan(rec, ut, ref cache);
        }

        // ---- the rule table ----

        public static IEnumerable<object[]> RuleTable()
        {
            // fixture, ut, source, refusal, frames
            yield return new object[] { "ascent", 105.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "ascent", 100.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "ascent", 120.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "ascent", 99.0, "None", "OutsideRecording", "None" };
            yield return new object[] { "ascent", 121.0, "None", "OutsideRecording", "None" };
            yield return new object[] { "crash", 150.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "crash", 250.0, "OrbitTail", "None", "None" };
            yield return new object[] { "crash", 300.0, "OrbitTail", "None", "None" };
            yield return new object[] { "crash", 300.5, "None", "OutsideRecording", "None" };
            yield return new object[] { "late", 250.0, "TailSlide", "None", "None" };
            yield return new object[] { "late", 350.0, "OrbitTail", "None", "None" };
            yield return new object[] { "late", 401.0, "None", "OutsideRecording", "None" };
            yield return new object[] { "docking", 120.0, "Samples", "None", "BodyFixedShadow" };
            yield return new object[] { "docking", 111.0, "Samples", "None", "BodyFixedShadow" };
            yield return new object[] { "docking", 129.0, "Samples", "None", "BodyFixedShadow" };
            yield return new object[] { "docking", 104.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "docking", 135.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "docking-no-shadow", 120.0, "None", "RelativeNotCovered", "None" };
            yield return new object[] { "single-shadow", 105.0, "None", "RelativeNotCovered", "None" };
            yield return new object[] { "one", 100.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "one", 100.5, "None", "OutsideRecording", "None" };
            yield return new object[] { "checkpoint", 150.0, "None", "CheckpointSection", "None" };
            yield return new object[] { "checkpoint", 105.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "checkpoint", 205.0, "Samples", "None", "FlatPoints" };
            // A short checkpoint between two point sections is bridged by the samples (no frame
            // drops to the conic); one with no section before it is still refused.
            yield return new object[] { "short-checkpoint", 110.7, "Samples", "None", "FlatPoints" };
            yield return new object[] { "short-checkpoint", 110.2, "Samples", "None", "FlatPoints" };
            yield return new object[] { "short-checkpoint", 111.5, "Samples", "None", "FlatPoints" };
            yield return new object[] { "short-checkpoint-first", 99.7, "None", "CheckpointSection", "None" };
            // A surface ending holds its last sample inside the recording; any other ending
            // with no tail shows nothing past the last sample.
            yield return new object[] { "landed", 1000.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "landed", 5000.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "landed", 5000.5, "None", "OutsideRecording", "None" };
            yield return new object[] { "splashed", 1000.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "suborbital-late", 1000.0, "None", "OutsideSamples", "None" };
            yield return new object[] { "orbiting-late", 1000.0, "None", "OutsideSamples", "None" };
            yield return new object[] { "destroyed-late", 1000.0, "None", "OutsideSamples", "None" };
            yield return new object[] { "open-late", 1000.0, "None", "OutsideSamples", "None" };
        }

        private static Recording Fixture(string name)
        {
            switch (name)
            {
                case "ascent": return Ascent();
                case "crash": return CrashTail();
                case "late": return LateTail();
                case "docking": return Docking();
                case "docking-no-shadow": return Docking(withShadow: false);
                case "single-shadow": return SingleShadowSample();
                case "one": return SinglePoint();
                case "checkpoint": return Checkpoint();
                case "short-checkpoint": return ShortCheckpoint();
                case "short-checkpoint-first": return ShortCheckpoint(leading: true);
                case "landed": return LateEnd("landed", TerminalState.Landed);
                case "splashed": return LateEnd("splashed", TerminalState.Splashed);
                case "suborbital-late": return LateEnd("suborbital-late", TerminalState.SubOrbital);
                case "orbiting-late": return LateEnd("orbiting-late", TerminalState.Orbiting);
                case "destroyed-late": return LateEnd("destroyed-late", TerminalState.Destroyed);
                case "open-late": return LateEnd("open-late", null);
                default: throw new ArgumentException(name);
            }
        }

        [Theory]
        [MemberData(nameof(RuleTable))]
        public void Plan_FollowsTheRuleTable(
            string fixture, double ut, string source, string refusal, string frames)
        {
            GhostMapPlacementResolver.PlacementPlan plan = Plan(Fixture(fixture), ut);

            Assert.Equal(source, plan.Source.ToString());
            Assert.Equal(refusal, plan.Refusal.ToString());
            Assert.Equal(frames, plan.Frames.ToString());
        }

        [Fact]
        public void Plan_InterpolatesBetweenSamples_TheTrackingStationNoLongerSteps()
        {
            // The old Tracking Station resolver answered the lower bracket sample (lat 0 at
            // 105); the icon now moves between samples, as the flight marker did.
            GhostMapPlacementResolver.PlacementPlan plan = Plan(Ascent(), 105.0);

            Assert.Equal(0.5, plan.Sampled.latitude, 9);
            Assert.Equal(1.0, plan.Sampled.longitude, 9);
            Assert.Equal(1500.0, plan.Sampled.altitude, 6);
            Assert.Equal(105.0, plan.Sampled.ut, 9);
            Assert.Equal("Kerbin", plan.BodyName);
        }

        [Fact]
        public void Plan_DockingStretch_ReadsTheBodyFixedFramesNeverTheMetreOffsets()
        {
            GhostMapPlacementResolver.PlacementPlan plan = Plan(Docking(), 120.0);

            // Halfway between the shadow samples (112 -> 128), not the anchor-local 510 / 610.
            Assert.Equal(11.0, plan.Sampled.latitude, 9);
            Assert.Equal(22.0, plan.Sampled.longitude, 9);
            Assert.Equal(80200.0, plan.Sampled.altitude, 6);
        }

        [Fact]
        public void Plan_DockingStretchOutsideItsFrames_IsBetweenTheSamplesAroundIt_NotParkedAtTheEdge()
        {
            // The old flight resolver clamped to the shadow's first sample at 111, so the icon stood
            // parked at the stretch edge.
            Recording rec = Docking();
            TrajectoryPoint before = rec.TrackSections[0].frames[rec.TrackSections[0].frames.Count - 1];
            TrajectoryPoint first = rec.TrackSections[1].bodyFixedFrames[0];
            Assert.True(before.ut < 111.0 && first.ut > 111.0);

            GhostMapPlacementResolver.PlacementPlan plan = Plan(rec, 111.0);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, plan.Source);
            double t = (111.0 - before.ut) / (first.ut - before.ut);
            Assert.Equal(before.latitude + (first.latitude - before.latitude) * t, plan.Sampled.latitude, 6);
        }

        [Fact]
        public void PlanFromSamples_FlatEndpointInARelativeStretch_TakesItsShadowOrRefuses()
        {
            var sections = new List<TrackSection>
            {
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative,
                    startUT = 110.0,
                    endUT = 120.0,
                    frames = new List<TrajectoryPoint> { Pt(110.0, 500.0, 600.0, 700.0), Pt(120.0, 510.0, 610.0, 710.0) },
                    bodyFixedFrames = new List<TrajectoryPoint> { Pt(110.0, 10.0, 20.0, 2000.0), Pt(120.0, 11.0, 21.0, 2100.0) },
                }
            };
            var flat = new List<TrajectoryPoint>
            {
                Pt(100.0, 8.0, 18.0, 1000.0),
                Pt(110.0, 500.0, 600.0, 700.0),
                Pt(120.0, 510.0, 610.0, 710.0),
            };
            int cache = -1;

            GhostMapPlacementResolver.PlacementPlan withShadow = GhostMapPlacementResolver.PlanFromSamples(
                flat, sections, 105.0, ref cache, GhostMapPlacementResolver.SampleFrames.FlatPoints);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, withShadow.Source);
            Assert.Equal(9.0, withShadow.Sampled.latitude, 9);
            Assert.Equal(1500.0, withShadow.Sampled.altitude, 6);

            TrackSection noShadow = sections[0];
            noShadow.bodyFixedFrames = null;
            sections[0] = noShadow;
            cache = -1;
            GhostMapPlacementResolver.PlacementPlan refused = GhostMapPlacementResolver.PlanFromSamples(
                flat, sections, 105.0, ref cache, GhostMapPlacementResolver.SampleFrames.FlatPoints);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.RelativeEndpointWithoutShadow, refused.Refusal);
        }

        [Fact]
        public void PlanFromSamples_SamplesOnTwoBodies_TakeTheNearerEndpoint()
        {
            var samples = new List<TrajectoryPoint>
            {
                Pt(100.0, 1.0, 2.0, 3000.0, "Kerbin"),
                Pt(110.0, 50.0, 60.0, 9000.0, "Mun"),
            };
            int cache = -1;

            GhostMapPlacementResolver.PlacementPlan early = GhostMapPlacementResolver.PlanFromSamples(
                samples, null, 102.0, ref cache, GhostMapPlacementResolver.SampleFrames.FlatPoints);
            cache = -1;
            GhostMapPlacementResolver.PlacementPlan late = GhostMapPlacementResolver.PlanFromSamples(
                samples, null, 108.0, ref cache, GhostMapPlacementResolver.SampleFrames.FlatPoints);

            Assert.Equal("Kerbin", early.BodyName);
            Assert.Equal(1.0, early.Sampled.latitude, 9);
            Assert.Equal("Mun", late.BodyName);
            Assert.Equal(50.0, late.Sampled.latitude, 9);
        }

        [Fact]
        public void Plan_TailCarriesTheSegment_SlideCarriesTheLastPointUT()
        {
            GhostMapPlacementResolver.PlacementPlan tail = Plan(CrashTail(), 250.0);
            GhostMapPlacementResolver.PlacementPlan slide = Plan(LateTail(), 250.0);

            Assert.Equal(200.0, tail.Segment.startUT, 9);
            Assert.True(tail.Segment.isPredicted);
            Assert.Equal("Kerbin", tail.BodyName);
            Assert.Equal(290.0, slide.Segment.startUT, 9);
            Assert.Equal(200.0, slide.LastPointUT, 9);
        }

        [Theory]
        // where the recording has samples, or none that cover the time, the aimed orbit places the marker
        [InlineData("Samples", "None", "AimedOrbit", "None")]
        [InlineData("None", "NoSamples", "AimedOrbit", "None")]
        [InlineData("None", "OutsideSamples", "AimedOrbit", "None")]
        [InlineData("None", "RelativeNotCovered", "AimedOrbit", "None")]
        [InlineData("None", "RelativeEndpointWithoutShadow", "AimedOrbit", "None")]
        // the orbit after the last sample is a tail still, on the aimed orbit
        [InlineData("OrbitTail", "None", "OrbitTail", "None")]
        // the way to a later tail stays, and so does the stock icon on a conic and a time outside the flight
        [InlineData("TailSlide", "None", "TailSlide", "None")]
        [InlineData("None", "CheckpointSection", "None", "CheckpointSection")]
        [InlineData("None", "OutsideRecording", "None", "OutsideRecording")]
        [InlineData("None", "RecordingNull", "None", "RecordingNull")]
        public void OnAimedOrbit_TakesThePlaceOfTheRecordedPath(
            string source, string refusal, string expectedSource, string expectedRefusal)
        {
            // catches: a marker left on the path of the recorded flight over a coast that is aimed again.
            var recorded = new GhostMapPlacementResolver.PlacementPlan
            {
                Source = (GhostMapPlacementResolver.PlacementSource)Enum.Parse(typeof(GhostMapPlacementResolver.PlacementSource), source),
                Refusal = (GhostMapPlacementResolver.PlacementRefusal)Enum.Parse(typeof(GhostMapPlacementResolver.PlacementRefusal), refusal),
                BodyName = "Kerbin",
            };
            var aimed = new OrbitSegment { bodyName = "Sun", startUT = 100, endUT = 200, semiMajorAxis = 2e10 };

            GhostMapPlacementResolver.PlacementPlan plan = GhostMapPlacementResolver.OnAimedOrbit(recorded, aimed);
            Assert.Equal(expectedSource, plan.Source.ToString());
            Assert.Equal(expectedRefusal, plan.Refusal.ToString());
            bool onAimed = expectedSource == "AimedOrbit" || expectedSource == "OrbitTail";
            Assert.Equal(onAimed ? "Sun" : "Kerbin", plan.BodyName);
            Assert.Equal(onAimed ? 2e10 : 0.0, plan.Segment.semiMajorAxis);

            // Drawn as recorded, or held at the end of a landing: untouched.
            Assert.Equal(source, GhostMapPlacementResolver.OnAimedOrbit(recorded, null).Source.ToString());
            recorded.SurfaceHold = true;
            Assert.Equal(source, GhostMapPlacementResolver.OnAimedOrbit(recorded, aimed).Source.ToString());
        }

        [Fact]
        public void Plan_NullRecordingOrNonFiniteUT_Refuses()
        {
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.RecordingNull, Plan(null, 100.0).Refusal);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.OutsideRecording, Plan(Ascent(), double.NaN).Refusal);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.OutsideRecording,
                Plan(Ascent(), double.PositiveInfinity).Refusal);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.NoSamples,
                GhostMapPlacementResolver.PlanFromSamples(null, null, 1.0, ref Unused,
                    GhostMapPlacementResolver.SampleFrames.FlatPoints).Refusal);
        }

        private static int Unused = -1;

        [Fact]
        public void DescribeRefusal_KeepsTheTrackingStationReasonStrings()
        {
            Assert.Equal("body-missing",
                GhostMapPlacementResolver.DescribeRefusal(GhostMapPlacementResolver.PlacementRefusal.MissingBody));
            Assert.Equal("checkpoint-section",
                GhostMapPlacementResolver.DescribeRefusal(GhostMapPlacementResolver.PlacementRefusal.CheckpointSection));
            Assert.Equal("relative-body-fixed-primary-out-of-range",
                GhostMapPlacementResolver.DescribeRefusal(GhostMapPlacementResolver.PlacementRefusal.RelativeNotCovered));
            foreach (GhostMapPlacementResolver.PlacementRefusal r in
                Enum.GetValues(typeof(GhostMapPlacementResolver.PlacementRefusal)))
                Assert.DoesNotContain(" ", GhostMapPlacementResolver.DescribeRefusal(r));
        }

        // ---- the 3D model rule (flight) ----

        [Fact]
        public void TryResolveMeshPose_ModelWinsOnlyWhenAllowedAndProbed()
        {
            Vector3d modelPos = new Vector3d(1.0, 2.0, 3.0);
            var flight = new GhostMapPlacementResolver("GhostMap", "Map marker", "map-marker-",
                (int index, out Vector3d pos, out int positionedFrame) =>
                {
                    pos = modelPos;
                    positionedFrame = 700;
                    return index == 4;
                });
            var trackingStation = new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null);

            Assert.True(flight.TryResolveMeshPose(4, meshPoseAllowed: true, currentFrame: 700, out Vector3d got));
            Assert.Equal(2.0, got.y, 9);
            Assert.False(flight.TryResolveMeshPose(4, meshPoseAllowed: false, currentFrame: 700, out _));
            Assert.False(flight.TryResolveMeshPose(5, meshPoseAllowed: true, currentFrame: 700, out _));
            Assert.False(trackingStation.TryResolveMeshPose(4, meshPoseAllowed: true, currentFrame: 700, out _));
        }

        /// <summary>
        /// Todo MAP-ICON-STALE-FLIGHT-MESH-POSE: the model's transform is the ghost's pose only on
        /// the frame the engine wrote it. V3L at Eve: the engine left a re-aimed member's model
        /// alone for frames on end in the rotating world frame, and the icon followed the stale
        /// transform into the planet and 219,293 km out. A stamp from an earlier frame (or none)
        /// is refused with one line naming the ages.
        /// </summary>
        [Fact]
        public void TryResolveMeshPose_RefusesAModelTheEngineDidNotPlaceThisFrame()
        {
            int stamp = 21389;
            var flight = new GhostMapPlacementResolver("GhostIconPlace", "Icon placement", "icon-place-flight-",
                (int index, out Vector3d pos, out int positionedFrame) =>
                {
                    pos = new Vector3d(6.4e9, 0.0, 0.0);
                    positionedFrame = stamp;
                    return true;
                });

            Assert.False(flight.TryResolveMeshPose(3, meshPoseAllowed: true, currentFrame: 21390, out Vector3d stale));
            Assert.Equal(0.0, stale.x);
            Assert.Contains(logLines, l => l.Contains("[GhostIconPlace]")
                && l.Contains("Icon placement mesh pose rejected (stale): rec=#3 positionedFrame=21389 frame=21390 ageFrames=1"));

            stamp = -1;
            Assert.False(flight.TryResolveMeshPose(4, meshPoseAllowed: true, currentFrame: 21390, out _));
            Assert.Contains(logLines, l => l.Contains("rec=#4 positionedFrame=-1 frame=21390 ageFrames=never"));

            stamp = 21390;
            Assert.True(flight.TryResolveMeshPose(3, meshPoseAllowed: true, currentFrame: 21390, out Vector3d fresh));
            Assert.Equal(6.4e9, fresh.x);
        }

        [Theory]
        [InlineData(10, 10, true)]
        [InlineData(9, 10, false)]
        [InlineData(11, 10, false)]
        [InlineData(-1, 10, false)]
        [InlineData(-1, -1, false)]
        public void IsMeshPoseFresh_OnlyTheCurrentFrame(int positionedFrame, int currentFrame, bool fresh)
        {
            Assert.Equal(fresh, GhostMapPlacementResolver.IsMeshPoseFresh(positionedFrame, currentFrame));
        }

        // ---- the shell's refusals and their log lines ----

        [Fact]
        public void TryResolve_Refusal_LogsOnceWithTheRecordingAndReason()
        {
            var ts = new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null,
                bodyLookup: name => null);
            int cache = -1;

            Assert.False(ts.TryResolve(Ascent(), 3, 90.0, 0.0, ref cache,
                out GhostMapPlacementResolver.GhostMapPlacement placement));
            Assert.False(ts.TryResolve(Ascent(), 3, 90.5, 0.0, ref cache, out _));

            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.OutsideRecording, placement.Refusal);
            Assert.Equal(1, logLines.FindAll(l => l.Contains("[TrackingStation]")
                && l.Contains("TS marker placement refused: rec=#3 id=ascent ut=90.0 reason=outside-recording")).Count);
        }

        [Fact]
        public void TryResolve_ChangedReason_PrintsAtOnce()
        {
            var flight = new GhostMapPlacementResolver("GhostMap", "Map marker", "map-marker-", null,
                bodyLookup: name => null);
            int cache = -1;

            flight.TryResolve(Docking(withShadow: false), 7, 111.0, 0.0, ref cache, out _);
            flight.TryResolve(Docking(), 7, 120.0, 0.0, ref cache, out GhostMapPlacementResolver.GhostMapPlacement missing);

            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.MissingBody, missing.Refusal);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Map marker placement refused: rec=#7 id=docking ut=111.0 reason=relative-body-fixed-primary-out-of-range"));
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Map marker placement refused: rec=#7 id=docking ut=120.0 reason=body-missing"));
        }

        // ---- the surface ending holds its last sample ----

        [Fact]
        public void Plan_LandedPastItsLastSample_HoldsTheLastSampleUntilItsEnd()
        {
            Recording landed = LateEnd("landed", TerminalState.Landed);

            GhostMapPlacementResolver.PlacementPlan plan = Plan(landed, 1000.0);

            Assert.Equal(5000.0, landed.EndUT);
            Assert.True(plan.SurfaceHold);
            Assert.Equal(GhostMapPlacementResolver.SampleFrames.FlatPoints, plan.Frames);
            Assert.Equal(120.0, plan.Sampled.ut);
            Assert.Equal(2.0, plan.Sampled.latitude, 9);
            Assert.Equal(4.0, plan.Sampled.longitude, 9);
            Assert.Equal(80.0, plan.Sampled.altitude, 9);
            Assert.False(Plan(landed, 115.0).SurfaceHold);
            Assert.True(GhostMapPlacementResolver.TryGetSurfaceHoldUT(landed, 1000.0, out double holdUT));
            Assert.Equal(120.0, holdUT);
            Assert.False(GhostMapPlacementResolver.TryGetSurfaceHoldUT(landed, 120.0, out _));
            Assert.False(GhostMapPlacementResolver.TryGetSurfaceHoldUT(landed, 5001.0, out _));
        }

        [Fact]
        public void Plan_SubOrbitalPastItsLastSampleWithNoTail_IsRefusedNotParkedInMidAir()
        {
            GhostMapPlacementResolver.PlacementPlan plan =
                Plan(LateEnd("sub", TerminalState.SubOrbital), 1000.0);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, plan.Source);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.OutsideSamples, plan.Refusal);
            Assert.False(plan.SurfaceHold);
        }

        [Fact]
        public void IsInsidePlacementSpan_AdmitsTheSurfaceHold_TheTrackingStationGateFollows()
        {
            // The Tracking Station marker's time gate reads this, so it admits every time the
            // resolver places (it used to read the points-or-tail gate alone).
            Recording landed = LateEnd("landed", TerminalState.Landed);
            Recording sub = LateEnd("sub", TerminalState.SubOrbital);

            Assert.True(GhostMapPlacementResolver.IsInsidePlacementSpan(landed, 1000.0));
            Assert.False(GhostPlaybackLogic.IsInsidePointsOrTail(landed, 1000.0));
            Assert.False(GhostMapPlacementResolver.IsInsidePlacementSpan(sub, 1000.0));
            Assert.True(GhostMapPlacementResolver.IsInsidePlacementSpan(sub, 110.0));
            Assert.False(GhostMapPlacementResolver.IsInsidePlacementSpan(landed, 5001.0));
            Assert.True(GhostMapPlacementResolver.IsInsidePlacementSpan(CrashTail(), 250.0));
        }

        [Fact]
        public void TryResolve_SurfaceHold_LogsTheHold()
        {
            var ts = new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null,
                bodyLookup: name => TestBodyRegistry.CreateBody(name, 600000.0, 3.5316e12));
            int cache = -1;

            Assert.True(ts.TryResolve(LateEnd("landed", TerminalState.Landed), 4, 1000.0, 0.0, ref cache,
                out GhostMapPlacementResolver.GhostMapPlacement placement));

            Assert.True(placement.SurfaceHold);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, placement.Source);
            Assert.Contains(logLines, l => l.Contains("[TrackingStation]")
                && l.Contains("TS marker holds the surface ending at its last sample: rec=#4 id=landed ut=1000.0 lastPointUT=120.0 endUT=5000.0 body=Kerbin"));
        }

        // ---- a refusal the drawn polyline covers: ride it ----

        [Fact]
        public void CheckpointStretchTheTrajectoryPolylineOwns_BothScenesRideTheLine()
        {
            // The polyline draws a frameless orbit checkpoint stretch through its conic gap fill
            // (Absolute 100-110, checkpoint 110-200, Absolute 200-210; the leg owned at 150).
            // The resolver refuses the checkpoint time; the flight marker and the Tracking
            // Station marker then both ride the drawn line instead of dropping the icon.
            GhostMapPlacementResolver.PlacementPlan plan = Plan(Checkpoint(), 150.0);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.CheckpointSection, plan.Refusal);

            bool flightRides = GhostMapPlacementResolver.ShouldAttemptPolylineRide(
                placed: false, plan.Refusal, polylineOwnsPhase: true);
            bool trackingStationRides = GhostMapPlacementResolver.ShouldRidePolylineOnRefusal(
                plan.Refusal, polylineOwnsPhase: true);

            Assert.True(flightRides);
            Assert.Equal(flightRides, trackingStationRides);
            Assert.False(GhostMapPlacementResolver.ShouldAttemptPolylineRide(
                placed: false, plan.Refusal, polylineOwnsPhase: false));
        }

        [Theory]
        [InlineData("None", false)]
        [InlineData("RecordingNull", false)]
        [InlineData("OutsideRecording", false)]
        [InlineData("OutsideSamples", true)]
        [InlineData("CheckpointSection", true)]
        [InlineData("RelativeNotCovered", true)]
        [InlineData("RelativeEndpointWithoutShadow", true)]
        [InlineData("MissingBody", true)]
        [InlineData("NoSamples", true)]
        [InlineData("TailPropagationFailed", true)]
        [InlineData("TailSlideFailed", true)]
        public void ShouldRidePolylineOnRefusal_NeverOutsideTheRecording(string refusal, bool rides)
        {
            var r = (GhostMapPlacementResolver.PlacementRefusal)Enum.Parse(
                typeof(GhostMapPlacementResolver.PlacementRefusal), refusal);

            Assert.Equal(rides, GhostMapPlacementResolver.ShouldRidePolylineOnRefusal(r, polylineOwnsPhase: true));
            Assert.False(GhostMapPlacementResolver.ShouldRidePolylineOnRefusal(r, polylineOwnsPhase: false));
            Assert.Equal(rides, GhostMapPlacementResolver.ShouldAttemptPolylineRide(false, r, true));
        }

        [Fact]
        public void ShouldAttemptPolylineRide_PlacedRidesOnlyWhileThePolylineOwnsThePhase()
        {
            var none = GhostMapPlacementResolver.PlacementRefusal.None;
            Assert.True(GhostMapPlacementResolver.ShouldAttemptPolylineRide(true, none, true));
            Assert.False(GhostMapPlacementResolver.ShouldAttemptPolylineRide(true, none, false));
        }

        // ---- flight versus Tracking Station parity ----

        public static IEnumerable<object[]> ParityFixtures()
        {
            foreach (string name in new[]
                { "ascent", "crash", "late", "docking", "docking-no-shadow", "single-shadow", "one", "checkpoint",
                  "short-checkpoint", "landed", "suborbital-late" })
                yield return new object[] { name };
        }

        [Theory]
        [MemberData(nameof(ParityFixtures))]
        public void FlightAndTrackingStation_GetTheSameAnswer(string fixture)
        {
            // The flight marker keeps one waypoint cache per recording across frames; the
            // Tracking Station marker keeps its own, and its overlap, focus and CommNet reads
            // start cold. Sweep the span forward and back with a real body so the placements
            // succeed: every cache state must give the same plan, and both scenes must give
            // the same source, sample frames, sampled point and world position.
            Recording rec = Fixture(fixture);
            var bodies = new Dictionary<string, CelestialBody>(StringComparer.Ordinal);
            Func<string, CelestialBody> lookup = name =>
            {
                if (string.IsNullOrEmpty(name))
                    return null;
                if (!bodies.TryGetValue(name, out CelestialBody body))
                {
                    body = TestBodyRegistry.CreateBody(name, 600000.0, 3.5316e12);
                    bodies[name] = body;
                }
                return body;
            };
            var flight = new GhostMapPlacementResolver("GhostMap", "Map marker", "map-marker-",
                (int index, out Vector3d pos, out int positionedFrame) =>
                {
                    pos = Vector3d.zero;
                    positionedFrame = -1;
                    return false;
                },
                bodyLookup: lookup);
            var trackingStation = new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null,
                bodyLookup: lookup);
            int flightCache = -1;
            int tsCache = -1;
            int checkedUTs = 0;
            int sampled = 0;
            int max = fixture.EndsWith("-late", StringComparison.Ordinal) || fixture == "landed" ? 5010 : 430;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int step = 0; step <= 340; step++)
                {
                    double span = max - 90.0;
                    double ut = pass == 0 ? 90.0 + span * step / 340.0 : max - span * step / 340.0;
                    GhostMapPlacementResolver.PlacementPlan flightPlan =
                        GhostMapPlacementResolver.Plan(rec, ut, ref flightCache);
                    int cold = -1;
                    GhostMapPlacementResolver.PlacementPlan coldPlan =
                        GhostMapPlacementResolver.Plan(rec, ut, ref cold);
                    bool flightPlaced = flight.TryResolve(rec, 0, ut, 0.0, ref flightCache,
                        out GhostMapPlacementResolver.GhostMapPlacement fromFlight);
                    bool tsPlaced = trackingStation.TryResolve(rec, 0, ut, 0.0, ref tsCache,
                        out GhostMapPlacementResolver.GhostMapPlacement fromTs);

                    Assert.Equal(coldPlan.Source, flightPlan.Source);
                    Assert.Equal(coldPlan.Refusal, flightPlan.Refusal);
                    Assert.Equal(coldPlan.Frames, flightPlan.Frames);
                    Assert.Equal(coldPlan.SurfaceHold, flightPlan.SurfaceHold);
                    Assert.Equal(coldPlan.Sampled.ut, flightPlan.Sampled.ut);
                    Assert.Equal(coldPlan.Sampled.latitude, flightPlan.Sampled.latitude);
                    Assert.Equal(coldPlan.Sampled.longitude, flightPlan.Sampled.longitude);
                    Assert.Equal(coldPlan.Sampled.altitude, flightPlan.Sampled.altitude);

                    Assert.Equal(tsPlaced, flightPlaced);
                    Assert.Equal(fromTs.Source, fromFlight.Source);
                    Assert.Equal(fromTs.Refusal, fromFlight.Refusal);
                    Assert.Equal(fromTs.Frames, fromFlight.Frames);
                    Assert.Equal(fromTs.SurfaceHold, fromFlight.SurfaceHold);
                    Assert.Equal(fromTs.Sampled.ut, fromFlight.Sampled.ut);
                    Assert.Equal(fromTs.Sampled.latitude, fromFlight.Sampled.latitude);
                    Assert.Equal(fromTs.Sampled.longitude, fromFlight.Sampled.longitude);
                    Assert.Equal(fromTs.Sampled.altitude, fromFlight.Sampled.altitude);
                    Assert.Equal(fromTs.WorldPos.x, fromFlight.WorldPos.x);
                    Assert.Equal(fromTs.WorldPos.y, fromFlight.WorldPos.y);
                    Assert.Equal(fromTs.WorldPos.z, fromFlight.WorldPos.z);
                    if (coldPlan.Source == GhostMapPlacementResolver.PlacementSource.Samples)
                    {
                        // A sample plan always places once the body is found.
                        Assert.True(flightPlaced);
                        Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, fromFlight.Source);
                        sampled++;
                    }
                    checkedUTs++;
                }
            }
            Assert.Equal(682, checkedUTs);
            // The one-sample docking shadow never covers a span (two samples needed), so it
            // never places; every other fixture places from samples somewhere in the sweep.
            if (fixture == "single-shadow")
                Assert.Equal(0, sampled);
            else
                Assert.True(sampled > 0, "the sweep placed no sample: " + fixture);
        }

        [Fact]
        public void BothSceneFiles_PlaceThePlainIconOnlyThroughTheResolver()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string flight = StripComments(File.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Controllers", "ParsekFlightMapMarkers.cs")));
            string trackingStation = StripComments(File.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Controllers", "ParsekTrackingStation.cs")));

            foreach (string text in new[] { flight, trackingStation })
            {
                Assert.Contains("new GhostMapPlacementResolver(", text);
                Assert.DoesNotContain("GetWorldSurfacePosition(", text);
                Assert.DoesNotContain("BracketPointAtUT(", text);
                Assert.DoesNotContain("InterpolatePoints(", text);
                Assert.DoesNotContain("TryGetTailWorldPosition(", text);
                Assert.DoesNotContain("TryGetTailSlideWorldPosition(", text);
            }
            Assert.Contains("placementResolver.TryResolve(", trackingStation);
            // The flight map's two heads, the plain marker's and an overlapping copy's.
            Assert.Equal(2, Regex.Matches(flight, @"\breturn resolver\.TryResolve\(").Count);
            Assert.Contains("TryResolvePrimaryHead(\n                placementResolver,", flight.Replace("\r", ""));
            // Every one of them, and the stock icon's pass, asks for the orbit of a launch that is aimed again.
            Assert.Equal(2, Regex.Matches(flight, @"GhostMapPresence\.AimedOrbitAt\(").Count);
            Assert.Equal(2, Regex.Matches(trackingStation, @"GhostMapPresence\.AimedOrbitAt\(").Count);
            Assert.Single(Regex.Matches(StripComments(File.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Controllers", "GhostIconPlacementPass.cs"))), @"GhostMapPresence\.AimedOrbitAt\("));
            Assert.Contains("placementResolver.TryResolveMeshPose(", flight);
            // A refusal rides the drawn polyline through the shared decision in both scenes.
            Assert.Contains("GhostMapPlacementResolver.ShouldAttemptPolylineRide(", flight);
            Assert.Contains("GhostMapPlacementResolver.ShouldRidePolylineOnRefusal(", flight);
            Assert.Contains("GhostMapPlacementResolver.ShouldRidePolylineOnRefusal(", trackingStation);
            Assert.Contains("GhostMapPlacementResolver.IsInsidePlacementSpan(", trackingStation);
            Assert.DoesNotContain("GhostPlaybackLogic.IsInsidePointsOrTail(", trackingStation);
        }

        /// <summary>
        /// Todo MAP-ICON-STALE-FLIGHT-MESH-POSE: every write of an engine ghost's world position
        /// in the flight positioner stamps the frame right after it, or the icon refuses a model
        /// the engine did place (the stale-mesh rule reads only that stamp). Code only, so a
        /// comment cannot satisfy it.
        /// </summary>
        [Fact]
        public void EveryPositionerGhostWrite_StampsThePositionedFrame()
        {
            string sourceDir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string code = StripComments(ParsekFlightGhostPositionerSourceFiles.ReadAll(sourceDir));
            var write = new Regex(@"\b((?:state\.)?ghost)\.transform\.position\s*=\s*[^;]+;");
            int writes = 0;
            foreach (Match m in write.Matches(code))
            {
                writes++;
                string next = code.Substring(m.Index + m.Length, Math.Min(200, code.Length - m.Index - m.Length));
                string stamp = Regex.Match(next, @"^\s*([A-Za-z.]+)\(").Groups[1].Value;
                Assert.True(stamp == "NoteGhostPositioned" || stamp == "StampPositionedThisFrame",
                    "unstamped ghost position write: " + m.Value);
            }
            Assert.Equal(13, writes);
        }

        /// <summary>
        /// The continuation coast places the ghost through PositionGhostFromOrbit outside a
        /// placement call, so the write itself stamps nothing; the coast must stamp the frame
        /// for its own ghost or the map icon refuses a model the coast did place.
        /// </summary>
        [Fact]
        public void ContinuationCoast_StampsThePositionedFrame()
        {
            string sourceDir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string code = StripComments(ParsekFlightGhostPositionerSourceFiles.ReadAll(sourceDir));
            int start = code.IndexOf("bool TryPositionContinuationCoast(", StringComparison.Ordinal);
            Assert.True(start >= 0, "TryPositionContinuationCoast not found");
            int end = code.IndexOf("return true;", start, StringComparison.Ordinal);
            Assert.True(end > start, "TryPositionContinuationCoast body end not found");
            string body = code.Substring(start, end - start);
            int ownGhost = body.IndexOf("ReferenceEquals(state.ghost, ghost)", StringComparison.Ordinal);
            Assert.True(ownGhost >= 0, "own-ghost guard not found");
            Assert.Contains("StampPositionedThisFrame(state);", body.Substring(ownGhost));
        }

        private static string StripComments(string source)
        {
            string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            return Regex.Replace(noBlock, @"//[^\n]*", string.Empty);
        }
    }
}
