using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Where a flight ends: the endpoint rule (todo FLIGHT-END-SEGMENT-BEFORE-POINTS), the
    /// rails span the recorder closed twice (ORBIT-SEGMENT-DUPLICATE-RAILS-SPAN) and the
    /// terminal orbit a later recording stamped (TERMINAL-ORBIT-RESTAMPED-BY-LATER-RECORDING).
    /// The Mun shapes come from mission "P1 #2" of the 2026-11-30 Steam far-watch log
    /// (recording 6127b08a: a Mun orbit segment to 59986.81, then 80 s of points to 60067.55,
    /// terminal orbit stamped at 60969.18 by the switch segment 7fbba4f2).
    /// </summary>
    [Collection("Sequential")]
    public class FlightEndConsistencyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public FlightEndConsistencyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
        }

        public void Dispose()
        {
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static OrbitSegment MunSeg(double startUT, double endUT, double sma = 308626.8457,
            double ecc = 0.3035213935)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = "Mun",
                semiMajorAxis = sma,
                eccentricity = ecc,
                inclination = 175.88,
                longitudeOfAscendingNode = 148.99,
                argumentOfPeriapsis = 82.69,
                meanAnomalyAtEpoch = 1.2,
                epoch = startUT,
            };
        }

        private static TrajectoryPoint MunPt(double ut, double alt = 20000.0) =>
            new TrajectoryPoint { ut = ut, bodyName = "Mun", latitude = 1.0, longitude = 2.0, altitude = alt };

        private static void StampTerminalOrbit(Recording rec, double sma, double ecc, double epoch)
        {
            rec.TerminalOrbitBody = "Mun";
            rec.TerminalOrbitSemiMajorAxis = sma;
            rec.TerminalOrbitEccentricity = ecc;
            rec.TerminalOrbitInclination = 175.88;
            rec.TerminalOrbitLAN = 148.99;
            rec.TerminalOrbitArgumentOfPeriapsis = 82.69;
            rec.TerminalOrbitMeanAnomalyAtEpoch = 1.2;
            rec.TerminalOrbitEpoch = epoch;
        }

        /// <summary>
        /// A capture burn flown in points after the last coast: the last segment is the
        /// pre-burn hyperbola, the terminal orbit the post-burn capture orbit.
        /// </summary>
        private static Recording CaptureBurnAfterLastSegment()
        {
            var rec = new Recording
            {
                RecordingId = "capture-burn",
                TerminalStateValue = TerminalState.Orbiting,
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 300.0,
            };
            rec.OrbitSegments.Add(MunSeg(100.0, 200.0, sma: -800000.0, ecc: 1.45));
            for (double ut = 200.0; ut <= 300.0; ut += 20.0)
                rec.Points.Add(MunPt(ut));
            StampTerminalOrbit(rec, 308626.0, 0.30, 300.0);
            return rec;
        }

        // ------------------------------------------------------------ the endpoint rule

        // catches: the endpoint snapping back to the pre-burn segment's end while the spawn uses
        // the post-burn terminal orbit.
        [Fact]
        public void CaptureBurnAfterLastSegment_EndsOnThePoints_AndSeedsFromTheTerminalOrbit()
        {
            Recording rec = CaptureBurnAfterLastSegment();

            Assert.True(RecordingEndpointResolver.PointsContinuePastLastOrbitSegment(rec));
            RecordingEndpointResolver.RefreshEndpointDecision(rec, "test");
            Assert.Equal(RecordingEndpointPhase.TrajectoryPoint, rec.EndpointPhase);
            Assert.Equal("Mun", rec.EndpointBodyName);
            Assert.False(RecordingEndpointResolver.ShouldUseOrbitEndpoint(rec));
            Assert.False(RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _));
            Assert.Equal(300.0, GhostPlaybackEngine.ResolveRecordingEndpointCoverageUT(rec), 9);

            Assert.True(RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                rec, out string body, out double lat, out double lon, out double alt));
            Assert.Equal("Mun", body);
            Assert.Equal(20000.0, alt, 6);

            Assert.True(RecordingEndpointResolver.TryGetEndpointAlignedOrbitSeed(
                rec, out _, out double ecc, out double sma, out _, out _, out _, out double epoch,
                out string seedBody, out RecordingEndpointResolver.EndpointOrbitSeedDiagnostics diag));
            Assert.Equal("endpoint-terminal-orbit", diag.Source);
            Assert.Equal(308626.0, sma, 6);
            Assert.Equal(300.0, epoch, 9);

            Assert.Contains(logLines, l => l.Contains("[EndpointDecision]")
                && l.Contains("rejected terminal-orbit match (points continue past the last orbit segment)")
                && l.Contains("segmentEndUT=200.000") && l.Contains("lastPointUT=300.000"));
        }

        // Mirror: a recording whose last point sits at the segment end still ends on the segment.
        [Fact]
        public void PointAtTheSegmentEnd_StillEndsOnTheOrbitSegment()
        {
            Recording rec = CaptureBurnAfterLastSegment();
            rec.Points.RemoveAll(p => p.ut > 200.0);
            rec.ExplicitEndUT = 200.0;

            Assert.False(RecordingEndpointResolver.PointsContinuePastLastOrbitSegment(rec));
            RecordingEndpointResolver.RefreshEndpointDecision(rec, "test");
            Assert.Equal(RecordingEndpointPhase.OrbitSegment, rec.EndpointPhase);
            Assert.True(RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out double ut));
            Assert.Equal(200.0, ut, 9);
        }

        // An already-saved decision (Steam P1 #2 recording 6127b08a) is not honoured while its
        // points run past the segment.
        [Fact]
        public void PersistedOrbitSegmentDecision_WithPointsPastTheSegment_IsNotHonoured()
        {
            var rec = new Recording
            {
                RecordingId = "6127b08ad56f4cb7b462a0559052dc5e",
                TerminalStateValue = TerminalState.Orbiting,
                EndpointPhase = RecordingEndpointPhase.OrbitSegment,
                EndpointBodyName = "Mun",
                ExplicitStartUT = 58804.864431186194,
                ExplicitEndUT = 60067.546682149841,
            };
            rec.OrbitSegments.Add(MunSeg(58804.864431186194, 58960.07175052214));
            rec.OrbitSegments.Add(MunSeg(58804.864431186194, 59986.806682162765));
            rec.Points.Add(MunPt(59986.806682162765, 21141.9));
            rec.Points.Add(MunPt(60067.546682149841, 16744.9));

            Assert.False(RecordingEndpointResolver.ShouldUseOrbitEndpoint(rec));
            Assert.False(RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out _));
            Assert.Equal(60067.546682149841, GhostPlaybackEngine.ResolveRecordingEndpointCoverageUT(rec), 6);
            Assert.True(RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                rec, out _, out _, out _, out double alt));
            Assert.Equal(16744.9, alt, 6);
            Assert.Contains(logLines, l => l.Contains("[EndpointDecision]")
                && l.Contains("persisted OrbitSegment endpoint ignored for 6127b08ad56f4cb7b462a0559052dc5e"));

            // Mirror: the same persisted decision with no points past the segment holds.
            rec.Points.RemoveAt(1);
            Assert.True(RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out double ut));
            Assert.Equal(59986.806682162765, ut, 6);
        }

        // The map's endpoint-tail check keeps reading a points-past-segment recording as the
        // stale-segment family (its tail seed still yields to a newer terminal orbit by epoch).
        [Fact]
        public void EndpointTailFamilySource_Cases()
        {
            Assert.Equal("endpoint-segment",
                RecordingEndpointResolver.EndpointTailFamilySource("endpoint-terminal-orbit", true));
            Assert.Equal("endpoint-terminal-orbit",
                RecordingEndpointResolver.EndpointTailFamilySource("endpoint-terminal-orbit", false));
            Assert.Equal("endpoint-segment",
                RecordingEndpointResolver.EndpointTailFamilySource("endpoint-segment", false));
            Assert.Equal("none", RecordingEndpointResolver.EndpointTailFamilySource("none", true));
            Assert.Null(RecordingEndpointResolver.EndpointTailFamilySource(null, true));
        }

        // catches: the endpoint-tail family widened to a last segment on another body (a Kerbin
        // transfer coast, then points and the terminal orbit in the Mun SOI). The old aligned
        // decision never named that segment (body mismatch), so its terminal-orbit seed was
        // declined `endpoint-seed-not-segment`; it still is. Mirror: the same recording with its
        // last segment in the Mun SOI reads as the segment family.
        [Fact]
        public void EndpointTailFamily_LastSegmentOnAnotherBody_StaysDeclined()
        {
            CelestialBody mun = TestBodyRegistry.CreateBody("Mun", 200000.0, 6.5138398e10);
            GhostMapPresence.ResetForTesting();
            OrbitSeedResolver.ResetForTesting();
            GhostMapPresence.FindBodyByNameForTesting = name => mun;
            OrbitSeedResolver.TailSeedResolverForTesting =
                (IPlaybackTrajectory traj, CelestialBody body, double currentUT, TailSeedUse use, out TailDerivedOrbitSeed seed) =>
                {
                    seed = new TailDerivedOrbitSeed
                    {
                        Accepted = true,
                        BodyName = "Mun",
                        TailUT = 300.0,
                        LatestStoredSegmentEndUT = 200.0,
                        UsedHistoricalBodyRotation = true,
                        Segment = MunSeg(300.0, 300.0),
                    };
                    return true;
                };
            try
            {
                Recording rec = CaptureBurnAfterLastSegment();
                OrbitSegment kerbinCoast = rec.OrbitSegments[0];
                kerbinCoast.bodyName = "Kerbin";
                rec.OrbitSegments[0] = kerbinCoast;
                RecordingEndpointResolver.RefreshEndpointDecision(rec, "test");
                Assert.Equal(RecordingEndpointPhase.TrajectoryPoint, rec.EndpointPhase);
                Assert.Equal("Mun", rec.EndpointBodyName);
                Assert.True(RecordingEndpointResolver.PointsContinuePastLastOrbitSegment(rec));
                Assert.False(RecordingEndpointResolver.PointsContinuePastLastOrbitSegmentOnBody(rec, "Mun"));

                Assert.False(GhostMapPresence.TryResolveEndpointTailForMapPresence(
                    rec, 400.0, selectedSegment: null, terminalMapPresenceRegion: true,
                    out _, out _, out string detail));
                Assert.Contains("tailDecline=endpoint-seed-not-segment", detail);
                Assert.Contains("endpointSeedSource=endpoint-terminal-orbit", detail);

                // Mirror: the last segment in the Mun SOI.
                Recording sameBody = CaptureBurnAfterLastSegment();
                RecordingEndpointResolver.RefreshEndpointDecision(sameBody, "test");
                Assert.True(RecordingEndpointResolver.PointsContinuePastLastOrbitSegmentOnBody(sameBody, "Mun"));
                GhostMapPresence.TryResolveEndpointTailForMapPresence(
                    sameBody, 400.0, selectedSegment: null, terminalMapPresenceRegion: true,
                    out _, out _, out string sameBodyDetail);
                Assert.DoesNotContain("endpoint-seed-not-segment", sameBodyDetail ?? "");
            }
            finally
            {
                GhostMapPresence.ResetForTesting();
                OrbitSeedResolver.ResetForTesting();
            }
        }

        // ------------------------------------------------------------ the last segment

        // The watch's coast seed and the recording's trajectory bounds read the copy that ends last.
        [Fact]
        public void DuplicateRailsSpan_CoastSeedAndTrajectoryBounds_ReadTheLongerCopy()
        {
            var rec = new Recording { RecordingId = "dup-coast", TerminalStateValue = TerminalState.Orbiting };
            rec.OrbitSegments.Add(MunSeg(100, 500));
            rec.OrbitSegments.Add(MunSeg(100, 200));

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: true, out OrbitSegment coast, out _, out string source));
            Assert.Equal("last-orbit-segment", source);
            Assert.Equal(500.0, coast.endUT, 9);
            Assert.Equal(500.0, rec.EndUT, 9);
        }

        [Fact]
        public void LastEndingOrbitSegmentIndex_TakesTheLargestEndUT()
        {
            Assert.Equal(-1, RecordingEndpointResolver.LastEndingOrbitSegmentIndex(null));
            Assert.Equal(-1, RecordingEndpointResolver.LastEndingOrbitSegmentIndex(new List<OrbitSegment>()));
            // The duplicate rails span sorted by startUT with the long copy first.
            var segs = new List<OrbitSegment> { MunSeg(100, 500), MunSeg(100, 200) };
            Assert.Equal(0, RecordingEndpointResolver.LastEndingOrbitSegmentIndex(segs));
            segs = new List<OrbitSegment> { MunSeg(100, 200), MunSeg(100, 500) };
            Assert.Equal(1, RecordingEndpointResolver.LastEndingOrbitSegmentIndex(segs));
            // Equal ends: the later index, as [Count-1] always read.
            segs = new List<OrbitSegment> { MunSeg(100, 500), MunSeg(300, 500) };
            Assert.Equal(1, RecordingEndpointResolver.LastEndingOrbitSegmentIndex(segs));
        }

        // catches: the endpoint UT read off the shorter copy of a twice-closed rails span.
        [Fact]
        public void DuplicateRailsSpan_ShorterCopyLast_EndpointReadsTheLongerCopy()
        {
            var rec = new Recording { RecordingId = "dup", TerminalStateValue = TerminalState.Orbiting };
            rec.OrbitSegments.Add(MunSeg(100, 500));
            rec.OrbitSegments.Add(MunSeg(100, 200));
            StampTerminalOrbit(rec, 308626.8457, 0.3035213935, 100);

            Assert.True(RecordingEndpointResolver.TryGetOrbitEndpointUT(rec, out double ut));
            Assert.Equal(500.0, ut, 9);
        }

        // ------------------------------------------------------------ the recorder clip

        [Fact]
        public void ClipCheckpointSegmentToSectionStart_Cases()
        {
            OrbitSegment clipped;
            Assert.Equal(FlightRecorder.CheckpointSegmentClip.Unchanged,
                FlightRecorder.ClipCheckpointSegmentToSectionStart(MunSeg(200, 300), 200, out clipped));
            Assert.Equal(200.0, clipped.startUT);
            Assert.Equal(FlightRecorder.CheckpointSegmentClip.ClippedToSectionStart,
                FlightRecorder.ClipCheckpointSegmentToSectionStart(MunSeg(100, 300), 200, out clipped));
            Assert.Equal(200.0, clipped.startUT);
            Assert.Equal(300.0, clipped.endUT);
            Assert.Equal(100.0, clipped.epoch); // elements untouched
            Assert.Equal(FlightRecorder.CheckpointSegmentClip.EndsBeforeSection,
                FlightRecorder.ClipCheckpointSegmentToSectionStart(MunSeg(100, 200), 200, out _));
            Assert.Equal(FlightRecorder.CheckpointSegmentClip.Unchanged,
                FlightRecorder.ClipCheckpointSegmentToSectionStart(MunSeg(100, 300), double.NaN, out _));
        }

        // catches: a save mid-rails leaving the next checkpoint section a segment that starts
        // where the rails span began (the second close of the same span).
        [Fact]
        public void SaveMidRails_TheReopenedSectionKeepsOnlyItsOwnSpan()
        {
            var recorder = new FlightRecorder();
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint,
                100.0, TrackSectionSource.Checkpoint);
            recorder.CheckpointOpenTrackSectionForSerialization(200.0);
            recorder.AddOrbitSegmentToCurrentTrackSection(MunSeg(100.0, 300.0));
            recorder.CloseCurrentTrackSection(300.0);

            TrackSection last = recorder.TrackSections[recorder.TrackSections.Count - 1];
            Assert.Equal(200.0, last.startUT);
            Assert.Single(last.checkpoints);
            Assert.Equal(200.0, last.checkpoints[0].startUT);
            Assert.Equal(300.0, last.checkpoints[0].endUT);
            Assert.Contains(logLines, l => l.Contains("[Recorder]")
                && l.Contains("clipped from startUT=100.00 to the section start"));
        }

        // catches: a save during rails warp writing the closed checkpoint section with no orbit,
        // so a load of that save leaves [warp start, save] uncovered (todo
        // ACTIVE-ONRAILS-ORBIT-LOST-AT-SAVE-IN-WARP; QL-18 read span=[426.05,515.30]).
        [Fact]
        public void SaveOnRails_TheSavedSectionCarriesTheRailsSpan_TheLiveSegmentReopensAtTheSave()
        {
            var recorder = new FlightRecorder();
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint,
                426.05, TrackSectionSource.Checkpoint);
            recorder.SetOnRailsStateForTesting(true, MunSeg(426.05, 426.05));

            recorder.CheckpointOpenTrackSectionForSerialization(515.0);

            Assert.Single(recorder.TrackSections);
            TrackSection saved = recorder.TrackSections[0];
            Assert.Equal(426.05, saved.startUT);
            Assert.Equal(515.0, saved.endUT);
            Assert.Single(saved.checkpoints);
            Assert.Equal(426.05, saved.checkpoints[0].startUT);
            Assert.Equal(515.0, saved.checkpoints[0].endUT);
            Assert.Single(recorder.OrbitSegments);
            Assert.Equal(426.05, recorder.OrbitSegments[0].startUT);
            Assert.Equal(515.0, recorder.OrbitSegments[0].endUT);
            Assert.Equal(426.05, recorder.OrbitSegments[0].epoch); // elements untouched

            Assert.True(recorder.IsOnRailsForTesting);
            Assert.Equal(515.0, recorder.OpenRailsSegmentStartUTForTesting);
            Assert.Equal(515.0, recorder.CurrentTrackSectionForTesting.startUT);
            Assert.Contains(logLines, l => l.Contains("[Recorder]")
                && l.Contains("open rails segment split at the save")
                && l.Contains("UT=426.05-515.00 saved"));

            // The later close of the live segment adds only its own span: nothing is clipped
            // and the flat list holds two abutting segments, no overlap.
            OrbitSegment later = MunSeg(426.05, 600.0);
            later.startUT = recorder.OpenRailsSegmentStartUTForTesting;
            recorder.OrbitSegments.Add(later);
            recorder.AddOrbitSegmentToCurrentTrackSection(later);
            recorder.CloseCurrentTrackSection(600.0);
            Assert.Equal(515.0, recorder.TrackSections[1].checkpoints[0].startUT);
            Assert.DoesNotContain(logLines, l => l.Contains("clipped from startUT="));
        }

        // A save in the frame the rails segment opened has no span to save; the segment is kept.
        [Fact]
        public void SaveOnRails_ZeroSpan_KeepsTheSegmentWhole()
        {
            var recorder = new FlightRecorder();
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint,
                200.0, TrackSectionSource.Checkpoint);
            recorder.SetOnRailsStateForTesting(true, MunSeg(200.0, 200.0));

            recorder.CheckpointOpenTrackSectionForSerialization(200.0);

            Assert.Empty(recorder.OrbitSegments);
            Assert.Equal(200.0, recorder.OpenRailsSegmentStartUTForTesting);
            Assert.Contains(logLines, l => l.Contains("open rails segment kept whole"));
        }

        // catches: splitting a spin-forward segment. Playback decodes its attitude from its own
        // start (orbitalFrameRotation at startUT turned by the spin since), so a reopened half
        // would snap back to the go-on-rails attitude at the save.
        [Fact]
        public void SaveOnRails_SpinningSegment_KeptWhole()
        {
            var recorder = new FlightRecorder();
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint,
                100.0, TrackSectionSource.Checkpoint);
            OrbitSegment spinning = MunSeg(100.0, 100.0);
            spinning.angularVelocity = new UnityEngine.Vector3(0f, 0.5f, 0f);
            recorder.SetOnRailsStateForTesting(true, spinning);

            recorder.CheckpointOpenTrackSectionForSerialization(200.0);

            Assert.Empty(recorder.OrbitSegments);
            Assert.Equal(100.0, recorder.OpenRailsSegmentStartUTForTesting);
            Assert.Contains(logLines, l => l.Contains("kept whole (spin-forward segment)"));
        }

        // Off rails (an Absolute section, or an OrbitalCheckpoint section with no open
        // segment) a save adds no orbit segment.
        [Fact]
        public void SaveOffRails_AddsNoOrbitSegment()
        {
            var recorder = new FlightRecorder();
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint,
                100.0, TrackSectionSource.Checkpoint);
            recorder.CheckpointOpenTrackSectionForSerialization(200.0);
            Assert.Empty(recorder.OrbitSegments);
            Assert.Empty(recorder.TrackSections[0].checkpoints);

            var absolute = new FlightRecorder();
            absolute.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute,
                100.0, TrackSectionSource.Active);
            absolute.SetOnRailsStateForTesting(true, MunSeg(100.0, 100.0));
            absolute.CheckpointOpenTrackSectionForSerialization(200.0);
            Assert.Empty(absolute.OrbitSegments);
            Assert.Equal(100.0, absolute.OpenRailsSegmentStartUTForTesting);
        }

        // The bridge fills the earlier empty section from the flat list and the flat cache it
        // rebuilds has no overlap.
        [Fact]
        public void ClippedSection_BridgeFillsTheEarlierSection_FlatCacheHasNoOverlap()
        {
            var rec = new Recording { RecordingId = "bridge-fill" };
            TrackSection first = OrbitSegmentCheckpointBridge.BuildOpenCheckpointSection(100.0);
            first.endUT = 200.0;
            rec.TrackSections.Add(first);
            rec.TrackSections.Add(OrbitSegmentCheckpointBridge.BuildClosedCheckpointSection(
                ClipStart(MunSeg(100.0, 300.0), 200.0)));
            rec.OrbitSegments.Add(MunSeg(100.0, 300.0));

            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);

            Assert.Equal(2, rec.TrackSections.Count);
            Assert.Single(rec.TrackSections[0].checkpoints);
            Assert.Equal(100.0, rec.TrackSections[0].checkpoints[0].startUT);
            Assert.Equal(200.0, rec.TrackSections[0].checkpoints[0].endUT);
            Assert.Equal(2, rec.OrbitSegments.Count);
            Assert.Equal(100.0, rec.OrbitSegments[0].startUT);
            Assert.Equal(200.0, rec.OrbitSegments[0].endUT);
            Assert.Equal(200.0, rec.OrbitSegments[1].startUT);
            Assert.Equal(300.0, rec.OrbitSegments[1].endUT);
        }

        private static OrbitSegment ClipStart(OrbitSegment s, double startUT)
        {
            s.startUT = startUT;
            return s;
        }

        [Fact]
        public void OrbitSegmentBoundsMatchStored_Cases()
        {
            Assert.True(GhostMapPresence.OrbitSegmentBoundsMatchStored(MunSeg(100, 200), false, 0, 0));
            Assert.True(GhostMapPresence.OrbitSegmentBoundsMatchStored(MunSeg(100, 200), true, 100, 200));
            // The Steam P1 #2 shape: same elements, the stored bounds of the shorter copy.
            Assert.False(GhostMapPresence.OrbitSegmentBoundsMatchStored(
                MunSeg(58804.864431186194, 59986.806682162765), true, 58804.864431186194, 58960.07175052214));
            Assert.False(GhostMapPresence.OrbitSegmentBoundsMatchStored(MunSeg(150, 200), true, 100, 200));
        }

        // ------------------------------------------------------------ the terminal orbit re-stamp

        private const uint P1Pid = 4242562066;
        private const string P1Guid = "e9ae0cd1e4304a7b97c7e5f115411689";

        private sealed class P1Fixture
        {
            public RecordingTree Tree;
            public Recording Transfer;
            public Recording Segment;
            public Vessel Live;
        }

        private static P1Fixture BuildP1()
        {
            var tree = new RecordingTree
            {
                Id = "9c617e8a5e2b4a04a6595659f6ccf6fd",
                TreeName = "P1",
                ActiveRecordingId = "7fbba4f2-d0cf-4a69-a456-deae50a26b07",
            };
            var transfer = new Recording
            {
                RecordingId = "6127b08ad56f4cb7b462a0559052dc5e",
                TreeId = tree.Id,
                VesselName = "P1",
                VesselPersistentId = P1Pid,
                RecordedVesselGuid = P1Guid,
                ExplicitStartUT = 58804.864431186194,
                ExplicitEndUT = 60067.546682149841,
                TerminalStateValue = TerminalState.Orbiting,
            };
            transfer.OrbitSegments.Add(MunSeg(58804.864431186194, 59986.806682162765));
            transfer.Points.Add(MunPt(59986.806682162765));
            transfer.Points.Add(MunPt(60067.546682149841));
            StampTerminalOrbit(transfer, 308626.8457, 0.3035213935, 59986.0);
            var segment = new Recording
            {
                RecordingId = "7fbba4f2-d0cf-4a69-a456-deae50a26b07",
                TreeId = tree.Id,
                VesselName = "P1",
                VesselPersistentId = P1Pid,
                RecordedVesselGuid = P1Guid,
                ExplicitStartUT = 60949.381730889676,
            };
            segment.Points.Add(MunPt(60949.381730889676));
            segment.Points.Add(MunPt(60969.181730886507));
            tree.Recordings[transfer.RecordingId] = transfer;
            tree.Recordings[segment.RecordingId] = segment;

            var live = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            live.persistentId = P1Pid;
            live.situation = Vessel.Situations.ORBITING;
            return new P1Fixture { Tree = tree, Transfer = transfer, Segment = segment, Live = live };
        }

        private ParsekFlight.FinalizationLiveVesselAccess RecordingAccess(List<string> calls) =>
            new ParsekFlight.FinalizationLiveVesselAccess(
                isFound: v => !ReferenceEquals(v, null),
                determineTerminalState: v => { calls.Add("DetermineTerminalState"); return TerminalState.Orbiting; },
                captureTerminalOrbit: (r, v) =>
                {
                    calls.Add("CaptureTerminalOrbit(" + r.RecordingId + ")");
                    r.TerminalOrbitEpoch = 60969.181730886507;
                },
                captureTerminalPosition: (r, v) => calls.Add("CaptureTerminalPosition(" + r.RecordingId + ")"),
                tryBackupSnapshot: v => { calls.Add("TryBackupSnapshot"); return null; },
                tryRefreshStableTerminalSnapshot: (r, v, s, p) =>
                {
                    calls.Add("TryRefreshStableTerminalSnapshot(" + r.RecordingId + ")");
                    return false;
                },
                findLaterSpawnOwner: (r, v) => null,
                isRecordedIdentityLost: (r, v) => false);

        // catches: the switch segment's commit stamping the transfer row with the vessel's state
        // at the segment's end (terminal orbit epoch 60969.18, the snapshot).
        [Fact]
        public void SwitchSegmentCommit_DoesNotReStampTheEndedTransfer()
        {
            P1Fixture fx = BuildP1();
            var calls = new List<string>();

            ParsekFlight.FinalizeIndividualRecording(
                fx.Transfer, 60969.181730886507, isSceneExit: false, treeContext: fx.Tree,
                findVesselByPid: pid => pid == P1Pid ? fx.Live : null,
                liveVesselAccess: RecordingAccess(calls));

            Assert.DoesNotContain(calls, c => c.StartsWith("CaptureTerminalOrbit"));
            Assert.DoesNotContain(calls, c => c.StartsWith("TryRefreshStableTerminalSnapshot"));
            Assert.Equal(59986.0, fx.Transfer.TerminalOrbitEpoch, 6);
            Assert.Equal(TerminalState.Orbiting, fx.Transfer.TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("of ended '6127b08ad56f4cb7b462a0559052dc5e'")
                && l.Contains("continues in '7fbba4f2-d0cf-4a69-a456-deae50a26b07'")
                && l.Contains("not re-stamped from the live vessel"));
        }

        [Fact]
        public void ShouldKeepEndedRecordingFromLiveVessel_Cases()
        {
            P1Fixture fx = BuildP1();
            Assert.True(ParsekFlight.ShouldKeepEndedRecordingFromLiveVessel(fx.Transfer, fx.Tree, out string id));
            Assert.Equal(fx.Segment.RecordingId, id);

            // The active recording itself is never kept.
            Assert.False(ParsekFlight.ShouldKeepEndedRecordingFromLiveVessel(fx.Segment, fx.Tree, out _));

            // No ending yet: the situation stamp still runs.
            fx.Transfer.TerminalStateValue = null;
            Assert.False(ParsekFlight.ShouldKeepEndedRecordingFromLiveVessel(fx.Transfer, fx.Tree, out _));
            fx.Transfer.TerminalStateValue = TerminalState.Orbiting;

            // No continuation and no superseder: the live vessel is still this recording's.
            fx.Tree.Recordings.Remove(fx.Segment.RecordingId);
            fx.Tree.ActiveRecordingId = null;
            Assert.False(ParsekFlight.ShouldKeepEndedRecordingFromLiveVessel(fx.Transfer, fx.Tree, out _));

            // A superseder named on the recording keeps it even outside a tree.
            fx.Transfer.TerminalSpawnSupersededByRecordingId = "later";
            Assert.True(ParsekFlight.ShouldKeepEndedRecordingFromLiveVessel(fx.Transfer, null, out id));
            Assert.Equal("later", id);
        }

        [Fact]
        public void IsTerminalOrbitEpochAfterOwnEnd_Cases()
        {
            Assert.True(ParsekFlight.IsTerminalOrbitEpochAfterOwnEnd(60969.18, 60067.55));
            Assert.False(ParsekFlight.IsTerminalOrbitEpochAfterOwnEnd(60070.0, 60067.55));
            Assert.False(ParsekFlight.IsTerminalOrbitEpochAfterOwnEnd(59986.0, 60067.55));
            Assert.False(ParsekFlight.IsTerminalOrbitEpochAfterOwnEnd(double.NaN, 60067.55));
            Assert.False(ParsekFlight.IsTerminalOrbitEpochAfterOwnEnd(60969.18, double.NaN));
        }

        // catches: a save written before the fix keeping the later recording's orbit as this
        // recording's end at load (the Steam log's "preserved cached terminal orbit ...
        // cachedEpoch=60969.18 segmentEndUT=59986.81").
        [Fact]
        public void LoadHeal_TerminalOrbitDatedAfterTheOwnEnd_TakesTheLastSegment()
        {
            P1Fixture fx = BuildP1();
            Recording rec = fx.Transfer;
            rec.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            rec.EndpointBodyName = "Mun";
            StampTerminalOrbit(rec, 308626.86645071884, 0.30352148794365741, 60969.181730886507);

            Assert.True(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);
            Assert.Equal(58804.864431186194, rec.TerminalOrbitEpoch, 6);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("is dated after the recording's own end")
                && l.Contains("cachedEpoch=60969.18"));

            // Mirror: a capture a few seconds after the last sample is still this recording's end.
            StampTerminalOrbit(rec, 308626.86645071884, 0.30352148794365741, 60070.0);
            Assert.False(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            Assert.Contains(logLines, l => l.Contains("preserved cached terminal orbit")
                && l.Contains("because it is newer than the last segment"));
        }
    }
}
