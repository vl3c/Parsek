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
            yield return new object[] { "docking", 111.0, "None", "RelativeNotCovered", "None" };
            yield return new object[] { "docking", 129.0, "None", "RelativeNotCovered", "None" };
            yield return new object[] { "docking", 104.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "docking", 135.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "docking-no-shadow", 120.0, "None", "RelativeNotCovered", "None" };
            yield return new object[] { "single-shadow", 105.0, "None", "RelativeNotCovered", "None" };
            yield return new object[] { "one", 100.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "one", 100.5, "None", "OutsideRecording", "None" };
            yield return new object[] { "checkpoint", 150.0, "None", "CheckpointSection", "None" };
            yield return new object[] { "checkpoint", 105.0, "Samples", "None", "FlatPoints" };
            yield return new object[] { "checkpoint", 205.0, "Samples", "None", "FlatPoints" };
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
        public void Plan_DockingStretchOutsideItsFrames_IsRefusedNotParkedAtTheEdge()
        {
            // The old flight resolver clamped to the shadow's first sample at 111 (the icon
            // parked at the stretch edge); the plan now has no position there.
            GhostMapPlacementResolver.PlacementPlan plan = Plan(Docking(), 111.0);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, plan.Source);
            Assert.Equal(0.0, plan.Sampled.latitude);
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
                (int index, out Vector3d pos) => { pos = modelPos; return index == 4; });
            var trackingStation = new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null);

            Assert.True(flight.TryResolveMeshPose(4, meshPoseAllowed: true, out Vector3d got));
            Assert.Equal(2.0, got.y, 9);
            Assert.False(flight.TryResolveMeshPose(4, meshPoseAllowed: false, out _));
            Assert.False(flight.TryResolveMeshPose(5, meshPoseAllowed: true, out _));
            Assert.False(trackingStation.TryResolveMeshPose(4, meshPoseAllowed: true, out _));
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
            Recording rec = Docking();
            int cache = -1;

            flight.TryResolve(rec, 7, 111.0, 0.0, ref cache, out _);
            flight.TryResolve(rec, 7, 120.0, 0.0, ref cache, out GhostMapPlacementResolver.GhostMapPlacement missing);

            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.MissingBody, missing.Refusal);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Map marker placement refused: rec=#7 id=docking ut=111.0 reason=relative-body-fixed-primary-out-of-range"));
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Map marker placement refused: rec=#7 id=docking ut=120.0 reason=body-missing"));
        }

        // ---- flight versus Tracking Station parity ----

        public static IEnumerable<object[]> ParityFixtures()
        {
            foreach (string name in new[]
                { "ascent", "crash", "late", "docking", "docking-no-shadow", "single-shadow", "one", "checkpoint" })
                yield return new object[] { name };
        }

        [Theory]
        [MemberData(nameof(ParityFixtures))]
        public void FlightAndTrackingStation_GetTheSameAnswer(string fixture)
        {
            // The flight marker keeps one waypoint cache per recording across frames; the
            // Tracking Station marker keeps its own, and its overlap, focus and CommNet reads
            // start cold. Sweep the span forward and back: every cache state must give the same
            // placement, and both scenes construct the same resolver around it.
            Recording rec = Fixture(fixture);
            var flight = new GhostMapPlacementResolver("GhostMap", "Map marker", "map-marker-",
                (int index, out Vector3d pos) => { pos = Vector3d.zero; return false; },
                bodyLookup: name => null);
            var trackingStation = new GhostMapPlacementResolver("TrackingStation", "TS marker", "ts-marker-", null,
                bodyLookup: name => null);
            int flightCache = -1;
            int tsCache = -1;
            int checkedUTs = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int step = 0; step <= 340; step++)
                {
                    double ut = pass == 0 ? 90.0 + step : 430.0 - step;
                    GhostMapPlacementResolver.PlacementPlan flightPlan =
                        GhostMapPlacementResolver.Plan(rec, ut, ref flightCache);
                    int cold = -1;
                    GhostMapPlacementResolver.PlacementPlan coldPlan =
                        GhostMapPlacementResolver.Plan(rec, ut, ref cold);
                    flight.TryResolve(rec, 0, ut, 0.0, ref flightCache,
                        out GhostMapPlacementResolver.GhostMapPlacement fromFlight);
                    trackingStation.TryResolve(rec, 0, ut, 0.0, ref tsCache,
                        out GhostMapPlacementResolver.GhostMapPlacement fromTs);

                    Assert.Equal(coldPlan.Source, flightPlan.Source);
                    Assert.Equal(coldPlan.Refusal, flightPlan.Refusal);
                    Assert.Equal(coldPlan.Sampled.latitude, flightPlan.Sampled.latitude);
                    Assert.Equal(coldPlan.Sampled.longitude, flightPlan.Sampled.longitude);
                    Assert.Equal(coldPlan.Sampled.altitude, flightPlan.Sampled.altitude);
                    Assert.Equal(fromTs.Refusal, fromFlight.Refusal);
                    Assert.Equal(fromTs.Sampled.latitude, fromFlight.Sampled.latitude);
                    Assert.Equal(fromTs.Sampled.longitude, fromFlight.Sampled.longitude);
                    Assert.Equal(fromTs.Sampled.altitude, fromFlight.Sampled.altitude);
                    checkedUTs++;
                }
            }
            Assert.Equal(682, checkedUTs);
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
                Assert.Contains("placementResolver.TryResolve(", text);
                Assert.DoesNotContain("GetWorldSurfacePosition(", text);
                Assert.DoesNotContain("BracketPointAtUT(", text);
                Assert.DoesNotContain("InterpolatePoints(", text);
                Assert.DoesNotContain("TryGetTailWorldPosition(", text);
                Assert.DoesNotContain("TryGetTailSlideWorldPosition(", text);
            }
            Assert.Contains("placementResolver.TryResolveMeshPose(", flight);
        }

        private static string StripComments(string source)
        {
            string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            return Regex.Replace(noBlock, @"//[^\n]*", string.Empty);
        }
    }
}
