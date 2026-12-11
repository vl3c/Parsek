using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Looped station dock step 4: every reader that branches on a foreign-anchored Relative
    /// section (pid only, no anchor recording, no whole-recording loop anchor; the active
    /// recorder's approach to another mission's station) gets one cell here. Plus the pin of
    /// what the committed bdock-recorded fixture really holds (recorded before step 4).
    /// </summary>
    [Collection("Sequential")]
    public class ForeignAnchorReaderTests : IDisposable
    {
        private const uint StationPid = 2450432355u;
        private const string StationGuid = "6f1c2d3e4a5b46c7a8b9c0d1e2f30415";

        private readonly List<string> logLines = new List<string>();
        private readonly ITestOutputHelper output;

        public ForeignAnchorReaderTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static TrajectoryPoint Pt(double ut, double lat, double lon, double alt, float speed = 2200f)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                bodyName = "Kerbin",
                latitude = lat,
                longitude = lon,
                altitude = alt,
                rotation = Quaternion.identity,
                velocity = new Vector3(0f, speed, 0f),
            };
        }

        private static TrackSection ForeignSection(double startUT, double endUT, bool bodyFixed = true)
        {
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.ExoBallistic,
                source = TrackSectionSource.Active,
                startUT = startUT,
                endUT = endUT,
                anchorVesselId = StationPid,
                anchorRecordingId = null,
                frames = new List<TrajectoryPoint>
                {
                    // Anchor-local metre offsets: meaningless as lat/lon/alt.
                    Pt(startUT, 120.0, -340.0, 15.0),
                    Pt(endUT, 2.0, -5.0, 0.5),
                },
                checkpoints = new List<OrbitSegment>(),
            };
            if (bodyFixed)
            {
                section.bodyFixedFrames = new List<TrajectoryPoint>
                {
                    Pt(startUT, 0.10, 20.0, 80000.0),
                    Pt(endUT, 0.20, 22.0, 80010.0),
                };
            }
            return section;
        }

        private static Recording ChaserWithForeignSection(string id = "chaser", string treeId = "tree", bool bodyFixed = true)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                VesselName = "Chaser",
                VesselPersistentId = 3488240671u,
                RecordedVesselGuid = "aa11bb22cc33dd44ee55ff6600778899",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                TerminalStateValue = TerminalState.Orbiting,
            };
            TrackSection section = ForeignSection(100.0, 300.0, bodyFixed);
            rec.TrackSections.Add(section);
            rec.Points.AddRange(section.frames);
            ForeignAnchorList.AddOrKeep(ref rec.ForeignAnchors, StationPid, StationGuid, "Station", 100.0);
            return rec;
        }

        // --- The shape predicate every reader uses ---

        [Fact]
        public void IsForeignAnchored_OnlyThePidOnlyNonLoopRelativeShape()
        {
            TrackSection foreign = ForeignSection(0, 10);
            Assert.True(ForeignAnchorSection.IsForeignAnchored(foreign, 0u));
            // A whole-recording live loop anchor owns its pid-only sections.
            Assert.False(ForeignAnchorSection.IsForeignAnchored(foreign, StationPid));
            TrackSection named = foreign;
            named.anchorRecordingId = "anchor-rec";
            Assert.False(ForeignAnchorSection.IsForeignAnchored(named, 0u));
            TrackSection noPid = foreign;
            noPid.anchorVesselId = 0u;
            Assert.False(ForeignAnchorSection.IsForeignAnchored(noPid, 0u));
            TrackSection absolute = foreign;
            absolute.referenceFrame = ReferenceFrame.Absolute;
            Assert.False(ForeignAnchorSection.IsForeignAnchored(absolute, 0u));
        }

        // --- Flight engine (GhostPlaybackEngine.SectionPositioning) ---

        [Fact]
        public void Engine_ForeignSection_DrawsFromBodyFixedFrames()
        {
            Recording rec = ChaserWithForeignSection();
            Assert.True(GhostPlaybackEngine.IsForeignAnchoredRelativeDraw(rec, rec.TrackSections[0]));

            rec.LoopAnchorVesselId = StationPid;
            Assert.False(GhostPlaybackEngine.IsForeignAnchoredRelativeDraw(rec, rec.TrackSections[0]));
            Assert.False(GhostPlaybackEngine.IsForeignAnchoredRelativeDraw(null, rec.TrackSections[0]));
        }

        // --- Flight loop positioner (ParsekFlightGhostPositioner.Loop) ---

        [Fact]
        public void LoopPositioner_ForeignSectionRetire_IsExpectedNotAWarn()
        {
            TrackSection foreign = ForeignSection(0, 10);
            Assert.True(ParsekFlightGhostPositioner.IsExpectedLoopRelativeRetire(foreign, 0u));
            // The loop-anchor shape keeps its Warn.
            Assert.False(ParsekFlightGhostPositioner.IsExpectedLoopRelativeRetire(foreign, StationPid));
        }

        // --- Space Center (ParsekKSC.Playback) ---

        [Fact]
        public void Ksc_ForeignSection_UsesBodyFixedPrimary()
        {
            Recording rec = ChaserWithForeignSection();
            Assert.True(ParsekKSC.ShouldUseKscBodyFixedPrimary(rec, rec.TrackSections[0], 200.0));

            // An ordinary in-tree anchored section of a non-debris recording does not.
            TrackSection named = rec.TrackSections[0];
            named.anchorRecordingId = "anchor-rec";
            named.anchorVesselId = 0u;
            Assert.False(ParsekKSC.ShouldUseKscBodyFixedPrimary(rec, named, 200.0));

            rec.LoopAnchorVesselId = StationPid;
            Assert.False(ParsekKSC.ShouldUseKscBodyFixedPrimary(rec, rec.TrackSections[0], 200.0));
        }

        // --- Map / Tracking Station (GhostMapPresence.StateVectors) ---

        [Fact]
        public void Map_ForeignSection_StateVectorPointIsTheBodyFixedSample()
        {
            Recording rec = ChaserWithForeignSection();
            Assert.True(GhostMapPresence.ShouldUseBodyFixedPrimaryForParentAnchoredDebris(
                rec, rec.TrackSections[0], 200.0));

            int cached = -1;
            bool resolved = GhostMapPresence.TryResolveStateVectorMapPointPure(
                rec, 200.0, ref cached, out TrajectoryPoint point, out string skipReason);

            Assert.True(resolved, "skip=" + skipReason);
            Assert.Null(skipReason);
            // The body-fixed shadow, not the anchor-local offset (altitude ~15 m).
            Assert.InRange(point.altitude, 80000.0, 80010.0);
            Assert.Equal("Kerbin", point.bodyName);
        }

        [Fact]
        public void Map_ForeignSection_ReportsNoAnchorPid()
        {
            // Non-loop map playback never names a live pid (grep-audit-non-loop-live-pid):
            // the foreign section draws from its body-fixed frames with anchor pid 0, so the
            // Re-Fly create-time suppression reads it as not anchored.
            Recording rec = ChaserWithForeignSection();
            Assert.Equal(0u, GhostMapPresence.ResolveBodyFixedPrimaryAnchorPid(rec, rec.TrackSections[0]));
        }

        // --- Recorded anchor chain (RelativeAnchorResolver) ---

        private static RelativeAnchorResolverContext Context(RecordingTree tree)
        {
            return new RelativeAnchorResolverContext(
                tree,
                focusRecordingId: "focus",
                focusTreeId: tree.Id,
                activeReFlyMarker: null,
                provisionalRecordings: null,
                pendingTree: null,
                sectionAnchorRecordingIdResolver: null,
                absoluteWorldPositionResolver: p => new Vector3d(p.latitude, p.longitude, p.altitude),
                bodyWorldRotationResolver: p => Quaternion.identity,
                tryResolveLiveAnchorTransform: null,
                tryResolveLiveLaunchMatchedAnchorPose: null);
        }

        [Fact]
        public void Resolver_ForeignSectionWithBodyFixedFrames_ResolvesWithoutAWarn()
        {
            var tree = new RecordingTree { Id = "tree" };
            Recording rec = ChaserWithForeignSection();
            tree.AddOrReplaceRecording(rec);
            Assert.True(RelativeAnchorResolver.UsesForeignAnchorBodyFixedFrames(rec, rec.TrackSections[0]));

            bool resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                Context(tree), rec.RecordingId, 200.0,
                new HashSet<string>(StringComparer.Ordinal),
                out AnchorPose pose, out RelativeAnchorResolveFailure failure);

            Assert.True(resolved, "reason=" + failure.Reason);
            Assert.Equal(0.15, pose.WorldPos.x, 6);
            Assert.Equal(21.0, pose.WorldPos.y, 6);
            Assert.Equal(80005.0, pose.WorldPos.z, 6);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("RelativeAnchorResolver"));
        }

        [Fact]
        public void Resolver_ForeignSectionWithoutBodyFixedFrames_KeepsTheUnresolvedFailure()
        {
            var tree = new RecordingTree { Id = "tree" };
            Recording rec = ChaserWithForeignSection(bodyFixed: false);
            tree.AddOrReplaceRecording(rec);
            Assert.False(RelativeAnchorResolver.UsesForeignAnchorBodyFixedFrames(rec, rec.TrackSections[0]));

            bool resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                Context(tree), rec.RecordingId, 200.0,
                new HashSet<string>(StringComparer.Ordinal),
                out _, out RelativeAnchorResolveFailure failure);

            Assert.False(resolved);
            output.WriteLine("reason=" + failure.Reason);
            Assert.False(string.IsNullOrEmpty(failure.Reason));
        }

        // --- Missions (MissionPeriodicity, StationMeetingDiagnostic, MissionLoopUnitBuilder) ---

        [Fact]
        public void Periodicity_ForeignSection_CarriesTheForeignAnchorGuid()
        {
            Recording rec = ChaserWithForeignSection();
            var anchors = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo>();
            MissionPeriodicity.CollectVesselAnchorsWithinWindow(
                rec, new GhostPlaybackLogic.LoopUnit.MemberWindow(0.0, 1000.0), anchors);

            MissionPeriodicity.VesselAnchorInfo info = Assert.Single(anchors).Value;
            Assert.Equal(StationPid, info.SectionPid);
            Assert.Equal(StationGuid, info.SectionGuid);

            // The loop-anchor pid shape carries no guid (unchanged behavior).
            rec.LoopAnchorVesselId = StationPid;
            anchors.Clear();
            MissionPeriodicity.CollectVesselAnchorsWithinWindow(
                rec, new GhostPlaybackLogic.LoopUnit.MemberWindow(0.0, 1000.0), anchors);
            Assert.Null(Assert.Single(anchors).Value.SectionGuid);
        }

        [Fact]
        public void StationMeeting_ForeignSection_NamesTheStationWithItsGuid()
        {
            Recording rec = ChaserWithForeignSection();
            var tree = new RecordingTree { Id = "tree", RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            var committed = new List<Recording> { rec };
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(0.0, 1000.0),
            };

            Assert.True(StationMeetingDiagnostic.TryFindStation(
                tree, windows, committed, StationPid, out StationMeetingCandidate candidate));
            Assert.Equal(StationMeetingOrigin.RelativeSection, candidate.Origin);
            Assert.Equal(StationPid, candidate.StationPid);
            Assert.Equal(StationGuid, candidate.StationGuid);
            Assert.False(candidate.OwnerIsStation);
            Assert.Equal(100.0, candidate.UT, 6);
        }

        private sealed class GuidCapturingBodyInfo : IBodyInfo
        {
            public readonly Dictionary<uint, string> Probed = new Dictionary<uint, string>();
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => double.NaN;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid,
                out double periodSeconds, out string orbitBodyName)
            {
                Probed[pid] = recordedVesselGuid;
                periodSeconds = double.NaN;
                orbitBodyName = null;
                return false;
            }
        }

        [Fact]
        public void LoopSignature_ForeignSection_ProbesTheStationWithItsGuid()
        {
            Recording rec = ChaserWithForeignSection();
            var tree = new RecordingTree { Id = "tree", TreeName = "Chaser", RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            var mission = new Mission("m1", tree.Id, "Chaser")
            {
                LoopPlayback = true,
                LoopTimeUnit = LoopTimeUnit.Auto,
            };
            var bodies = new GuidCapturingBodyInfo();

            MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { mission }, new[] { tree }, new List<Recording> { rec }, 30.0, bodies);

            Assert.True(bodies.Probed.ContainsKey(StationPid), "the station was never probed");
            Assert.Equal(StationGuid, bodies.Probed[StationPid]);
        }

        // --- The committed bdock-recorded fixture (flown before step 4) ---

        private static string BdockFixtureDir()
        {
            string full = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "fixtures", "saves", "bdock-recorded"));
            return File.Exists(Path.Combine(full, "persistent.sfs")) ? full : null;
        }

        [Fact]
        public void BdockRecorded_ChaserApproachIsAbsolute_TheRelativeSectionIsThePostUndockPiece()
        {
            const string chaserId = "5157d6555bd3499592c46d8508dbedf4";
            const string undockedShipId = "4af6cfd725d646ccbac9ef2f7749667e";
            const string stationPieceId = "37d0dc074351408ba0374230793abb1c";
            string dir = BdockFixtureDir();
            if (dir == null) { output.WriteLine("SKIP: bdock-recorded fixture not found"); return; }

            var model = Parsek.Tests.Analyzer.SaveDirectoryLoader.Load(dir, _ => null);
            Recording chaser = model.Recordings.FirstOrDefault(r => r?.RecordingId == chaserId);
            Recording undocked = model.Recordings.FirstOrDefault(r => r?.RecordingId == undockedShipId);
            Assert.NotNull(chaser);
            Assert.NotNull(undocked);
            Assert.NotEmpty(chaser.TrackSections);

            // WATCH-LANE-BDOCK-APPROACH-RECORDED-ABSOLUTE: the station sat outside the tree, so
            // the pre-step-4 recorder had no anchor for the chaser's approach.
            Assert.DoesNotContain(chaser.TrackSections, s => s.referenceFrame == ReferenceFrame.Relative);
            // The Relative section LSD-0 read (source=relative) is the undocked ship's ~1 s piece
            // after the undock, anchored to the in-tree station piece.
            Assert.Contains(undocked.TrackSections, s =>
                s.referenceFrame == ReferenceFrame.Relative && s.anchorRecordingId == stationPieceId);
            // Recorded before FOREIGN_ANCHOR existed: no recording carries one.
            Assert.All(model.Recordings, r => Assert.Null(r?.ForeignAnchors));
        }
    }
}
