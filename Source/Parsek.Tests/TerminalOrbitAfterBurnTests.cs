using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo TERMINAL-ORBIT-OLDER-THAN-LAST-BURN: a recording that ends Orbiting after a burn
    /// flown past its last orbit segment must never take that pre-burn segment as its terminal
    /// orbit. The shape is ike-orbit-recorded's: an on-rails Ike hyperbola, then a capture burn
    /// and a park flown in points.
    /// </summary>
    [Collection("Sequential")]
    public class TerminalOrbitAfterBurnTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        private const double SegStart = 9180825.03;
        private const double SegEnd = 9181412.49;
        private const double BurnStart = 9181418.41;
        private const double BurnEnd = 9181430.79;
        private const double RecEnd = 9181608.97;

        public TerminalOrbitAfterBurnTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static OrbitSegment IkeHyperbola()
        {
            return new OrbitSegment
            {
                startUT = SegStart,
                endUT = SegEnd,
                bodyName = "Ike",
                inclination = 11.885846933081648,
                eccentricity = 1.1384960378141031,
                semiMajorAxis = -1230685.2070903108,
                longitudeOfAscendingNode = 285.70281844030728,
                argumentOfPeriapsis = 154.62481835936839,
                meanAnomalyAtEpoch = -0.059380906353753315,
                epoch = SegStart,
            };
        }

        private static TrackSection Section(SegmentEnvironment env, ReferenceFrame frame,
            double startUT, double endUT)
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = frame,
                startUT = startUT,
                endUT = endUT,
            };
        }

        /// <summary>
        /// The ike-orbit shape: a coast on rails (the last orbit segment), then physics:
        /// coast, capture burn, park, all in points, ending Orbiting.
        /// </summary>
        private static Recording CaptureAfterLastSegment(bool withBurn = true)
        {
            var rec = new Recording
            {
                RecordingId = "ike-capture",
                TerminalStateValue = TerminalState.Orbiting,
                ExplicitStartUT = SegStart,
                ExplicitEndUT = RecEnd,
            };
            OrbitSegment seg = IkeHyperbola();
            rec.OrbitSegments.Add(seg);
            TrackSection rails = Section(SegmentEnvironment.ExoBallistic,
                ReferenceFrame.OrbitalCheckpoint, SegStart, SegEnd);
            rails.checkpoints = new List<OrbitSegment> { seg };
            rec.TrackSections.Add(rails);
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic,
                ReferenceFrame.Absolute, SegEnd, BurnStart));
            rec.TrackSections.Add(Section(
                withBurn ? SegmentEnvironment.ExoPropulsive : SegmentEnvironment.ExoBallistic,
                ReferenceFrame.Absolute, BurnStart, BurnEnd));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic,
                ReferenceFrame.Absolute, BurnEnd, RecEnd));
            for (double ut = SegEnd; ut < RecEnd; ut += 20.0)
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Ike", altitude = 40450.0 });
            rec.Points.Add(new TrajectoryPoint { ut = RecEnd, bodyName = "Ike", altitude = 40451.0 });
            return rec;
        }

        private static void StampIkePark(Recording rec, double epoch)
        {
            rec.TerminalOrbitBody = "Ike";
            rec.TerminalOrbitInclination = 0.2;
            rec.TerminalOrbitEccentricity = 0.0004;
            rec.TerminalOrbitSemiMajorAxis = 170000.0;
            rec.TerminalOrbitLAN = 10.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 20.0;
            rec.TerminalOrbitMeanAnomalyAtEpoch = 0.5;
            rec.TerminalOrbitEpoch = epoch;
        }

        private static void StampFromSegment(Recording rec, OrbitSegment seg)
        {
            rec.TerminalOrbitBody = seg.bodyName;
            rec.TerminalOrbitInclination = seg.inclination;
            rec.TerminalOrbitEccentricity = seg.eccentricity;
            rec.TerminalOrbitSemiMajorAxis = seg.semiMajorAxis;
            rec.TerminalOrbitLAN = seg.longitudeOfAscendingNode;
            rec.TerminalOrbitArgumentOfPeriapsis = seg.argumentOfPeriapsis;
            rec.TerminalOrbitMeanAnomalyAtEpoch = seg.meanAnomalyAtEpoch;
            rec.TerminalOrbitEpoch = seg.epoch;
        }

        // ------------------------------------------------------------ the pure scan

        [Fact]
        public void TryGetOrbitChangeAfterSegment_FindsTheLastBurnAfterTheSegment()
        {
            Recording rec = CaptureAfterLastSegment();
            Assert.True(ParsekFlight.TryGetOrbitChangeAfterSegment(rec, SegEnd, out double lastEnd));
            Assert.Equal(BurnEnd, lastEnd, 6);

            // Mirror: the same section before the segment's end is not after it.
            Assert.False(ParsekFlight.TryGetOrbitChangeAfterSegment(rec, BurnEnd + 1.0, out _));
            // Mirror: coasting only after the segment.
            Assert.False(ParsekFlight.TryGetOrbitChangeAfterSegment(
                CaptureAfterLastSegment(withBurn: false), SegEnd, out _));
            Assert.False(ParsekFlight.TryGetOrbitChangeAfterSegment(null, SegEnd, out _));
        }

        [Theory]
        [InlineData(SegmentEnvironment.ExoPropulsive, true)]
        [InlineData(SegmentEnvironment.Atmospheric, true)]
        [InlineData(SegmentEnvironment.SurfaceMobile, true)]
        [InlineData(SegmentEnvironment.SurfaceStationary, true)]
        [InlineData(SegmentEnvironment.ExoBallistic, false)]
        [InlineData(SegmentEnvironment.Approach, false)]
        public void TryGetOrbitChangeAfterSegment_Environments(SegmentEnvironment env, bool changes)
        {
            var rec = new Recording();
            rec.TrackSections.Add(Section(env, ReferenceFrame.Absolute, 200.0, 210.0));
            Assert.Equal(changes, ParsekFlight.TryGetOrbitChangeAfterSegment(rec, 100.0, out _));
        }

        // ------------------------------------------------------------ the heal decision

        // catches: the heal stamping the pre-capture hyperbola as the end of a recording that
        // ends in an Ike park (the 15 fixture recordings with tOrbEcc >= 1 and terminalState 0).
        [Fact]
        public void EmptyCache_BurnAfterLastSegment_IsNotFilledFromTheSegment()
        {
            Recording rec = CaptureAfterLastSegment();

            Assert.False(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);

            Assert.Null(rec.TerminalOrbitBody);
            Assert.Equal(0.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Contains(logLines, l => l.Contains("[TerminalOrbit]")
                && l.Contains("'ike-capture'")
                && l.Contains("segmentEndUT=9181412.49")
                && l.Contains("lastBurnEndUT=9181430.79")
                && l.Contains("left unknown"));
        }

        // catches: a stale cache on another body being replaced by the pre-burn segment.
        [Fact]
        public void StaleCacheOnAnotherBody_BurnAfterLastSegment_IsNotOverwrittenByTheSegment()
        {
            Recording rec = CaptureAfterLastSegment();
            StampIkePark(rec, epoch: 9170000.0);
            rec.TerminalOrbitBody = "Duna";

            Assert.False(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);

            Assert.Equal("Duna", rec.TerminalOrbitBody);
            Assert.Equal(170000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Contains(logLines, l => l.Contains("[TerminalOrbit]")
                && l.Contains("cachedBody=Duna") && l.Contains("left as stored"));
        }

        // The live capture at the end (the commit path) is kept, as before.
        [Fact]
        public void LiveCaptureAfterTheBurn_IsKept()
        {
            Recording rec = CaptureAfterLastSegment();
            StampIkePark(rec, epoch: RecEnd);

            Assert.False(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);

            Assert.Equal(170000.0, rec.TerminalOrbitSemiMajorAxis);
            Assert.Equal(RecEnd, rec.TerminalOrbitEpoch, 6);
            Assert.Contains(logLines, l => l.Contains("because it is newer than the last segment"));
        }

        // Old recordings keep their stored stamp: a cache equal to the last segment is left as
        // it stands, with no write.
        [Fact]
        public void StoredStaleStampEqualToTheSegment_IsLeftAsItStands()
        {
            Recording rec = CaptureAfterLastSegment();
            OrbitSegment seg = IkeHyperbola();
            StampFromSegment(rec, seg);

            Assert.False(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);

            Assert.Equal(seg.eccentricity, rec.TerminalOrbitEccentricity);
            Assert.Equal(seg.epoch, rec.TerminalOrbitEpoch);
        }

        // Mirror: no burn after the segment, the empty cache fills from it as before.
        [Fact]
        public void EmptyCache_CoastOnlyAfterLastSegment_StillFillsFromTheSegment()
        {
            Recording rec = CaptureAfterLastSegment(withBurn: false);

            Assert.True(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);

            Assert.Equal("Ike", rec.TerminalOrbitBody);
            Assert.Equal(SegStart, rec.TerminalOrbitEpoch, 6);
            Assert.DoesNotContain(logLines, l => l.Contains("[TerminalOrbit]"));
        }

        // Mirror: an ending that is not Orbiting keeps the segment fill (#219: a destroyed
        // vessel's last orbit).
        [Fact]
        public void DestroyedEnding_BurnAfterLastSegment_StillFillsFromTheSegment()
        {
            Recording rec = CaptureAfterLastSegment();
            rec.TerminalStateValue = TerminalState.Destroyed;

            Assert.True(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);

            Assert.Equal("Ike", rec.TerminalOrbitBody);
        }

        // Mirror: a cache stamped by a later recording (dated after this recording's own end,
        // todo TERMINAL-ORBIT-RESTAMPED-BY-LATER-RECORDING) still heals to the recording's own
        // last segment: the stored orbit is not this recording's at all.
        [Fact]
        public void CacheDatedAfterTheOwnEnd_StillHealsToTheOwnSegment()
        {
            Recording rec = CaptureAfterLastSegment();
            StampIkePark(rec, epoch: RecEnd + 5000.0);

            Assert.True(ParsekFlight.ShouldPopulateTerminalOrbitFromLastSegment(rec));
            ParsekFlight.PopulateTerminalOrbitFromLastSegment(rec);

            Assert.Equal(SegStart, rec.TerminalOrbitEpoch, 6);
        }

        // ------------------------------------------------------------ through finalization

        // catches: the finalize refresh of an Orbiting leaf whose vessel is gone (scene exit,
        // limbo finalize) copying the pre-burn segment, and its "remains empty" Warn.
        [Fact]
        public void FinalizeOrbitingLeafWithoutVessel_BurnAfterLastSegment_LeavesTheOrbitUnknown()
        {
            Recording rec = CaptureAfterLastSegment();
            rec.VesselPersistentId = 0;

            ParsekFlight.FinalizeIndividualRecording(rec, commitUT: RecEnd + 1.0, isSceneExit: true);

            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.Null(rec.TerminalOrbitBody);
            Assert.Contains(logLines, l => l.Contains("[TerminalOrbit]")
                && l.Contains("'ike-capture'") && l.Contains("lastBurnEndUT=9181430.79"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]")
                && l.Contains("terminal orbit refresh declined") && l.Contains("ike-capture"));
        }
    }
}
