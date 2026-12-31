using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo DEBRIS-GHOST-BLINKS-AT-SECTION-SEAM: a parent-anchored ghost no longer blinks out
    /// at the seam between two authored surfaces: the short gap the recorder's tail clamp opens
    /// between a Relative section's last frame and the next section, a non-last section's own
    /// (exclusive) end, and the instant between the last section's end and the predicted tail's
    /// start. A real gap (longer than one debris sample interval, or an edge whose surface does
    /// not reach it) still retires. Contract:
    /// <see cref="DebrisRelativePlaybackPolicy.IsOnAuthoredSectionSeam"/>.
    /// </summary>
    [Collection("Sequential")]
    public class ParentAnchoredSectionSeamTests : IDisposable
    {
        public ParentAnchoredSectionSeamTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The play-test's UTs (debris 0dd5457b): Relative section clamped to its last frame at
        // 1184904.4523426245, Absolute section from 1184904.6323426247 to 1184951.6723426, last
        // flat point at the Absolute end, predicted tail from there.
        private const double RelStart = 1184901.8923426245;
        private const double RelEnd = 1184904.4523426245;
        private const double AbsStart = 1184904.6323426247;
        private const double AbsEnd = 1184951.6723426245;
        private const double TailEnd = 1184974.961;

        private static TrajectoryPoint Pt(double ut, double lat = 1.0, double lon = 2.0, double alt = 5000.0)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt,
                bodyName = "Kerbin", rotation = Quaternion.identity,
            };
        }

        // Anchor-local metre offsets: nothing like a lat/lon/alt.
        private static TrajectoryPoint Offset(double ut)
        {
            return Pt(ut, lat: 412.5, lon: -230.25, alt: 88.0);
        }

        private static TrackSection Relative(double startUT, double endUT, double shadowEndUT)
        {
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = startUT,
                endUT = endUT,
                anchorRecordingId = "parent-rec",
                frames = new List<TrajectoryPoint> { Offset(startUT), Offset(shadowEndUT) },
                bodyFixedFrames = new List<TrajectoryPoint> { Pt(startUT), Pt(shadowEndUT) },
            };
        }

        private static TrackSection Absolute(double startUT, double endUT)
        {
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = endUT,
                frames = new List<TrajectoryPoint> { Pt(startUT), Pt(endUT) },
            };
        }

        private static MockTrajectory Debris(double absStart = AbsStart, double relShadowEnd = RelEnd)
        {
            var traj = new MockTrajectory
            {
                RecordingId = "debris-rec",
                VesselName = "Mun 6 - SPL Debris",
                IsDebris = true,
                ParentAnchorRecordingId = "parent-rec",
                TerminalStateValue = TerminalState.Destroyed,
                EndpointPhase = RecordingEndpointPhase.OrbitSegment,
                EndpointBodyName = "Kerbin",
                EndUTOverride = TailEnd,
            };
            traj.TrackSections.Add(Relative(RelStart, RelEnd, relShadowEnd));
            traj.TrackSections.Add(Absolute(absStart, AbsEnd));
            traj.Points.Add(Offset(RelStart));
            traj.Points.Add(Offset(relShadowEnd));
            traj.Points.Add(Pt(absStart));
            traj.Points.Add(Pt(AbsEnd));
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = AbsEnd,
                endUT = TailEnd,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                eccentricity = 0.0,
                epoch = 0.0,
                isPredicted = true,
            });
            return traj;
        }

        private static bool Retires(IPlaybackTrajectory traj, double ut, out string reason)
        {
            bool retires = GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, ut, out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic);
            reason = diagnostic.Reason;
            return retires;
        }

        [Theory]
        [InlineData(RelEnd)]                 // a non-last section's exclusive end
        [InlineData(1184904.4523426385)]     // the play test's first blink (L104249)
        [InlineData(1184904.55)]             // mid-gap
        [InlineData(1184904.6323)]           // just before the next section
        public void TailClampGap_IsOneSeam_NotRetired(double ut)
        {
            MockTrajectory traj = Debris();

            Assert.False(Retires(traj, ut, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.CoveredBySectionSeamReason, reason);
            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, ut));
            Assert.False(GhostPlaybackEngine.AuthoredFrameGapHasShadowCoverage(traj, ut));
        }

        [Fact]
        public void TailClampGap_DrawsAcrossTheSeam_ThroughTheBodyFixedShadow()
        {
            // What draws the seam: the flat points either side of it, the Relative one replaced
            // by its body-fixed shadow, so no metre offset is read as a lat/lon/alt.
            MockTrajectory traj = Debris();
            TrajectoryPoint before = traj.Points[1];
            TrajectoryPoint after = traj.Points[2];

            Assert.True(FlatPointFrameDispatch.TryDispatchEndpoints(
                traj.TrackSections, ref before, ref after, out int substituted, out _, out _));
            Assert.Equal(1, substituted);
            Assert.Equal(1.0, before.latitude);
            Assert.Equal(2.0, before.longitude);
            Assert.Equal(RelEnd, before.ut);
            Assert.Equal(AbsStart, after.ut);
        }

        [Fact]
        public void TailStartInstant_IsCoveredByTheLastSection_ThenTheTailTakesOver()
        {
            // The play test's second blink (L105617): 5.8e-8 s past the Absolute end, where the
            // section lookup has ended and the orbit-tail dispatch has not begun (it waits 1e-6 s
            // past the last point).
            MockTrajectory traj = Debris();
            double boundary = 1184951.6723426825;

            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, boundary));
            Assert.False(Retires(traj, boundary, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.CoveredBySectionSeamReason, reason);

            double inTail = AbsEnd + 1e-3;
            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, inTail));
            Assert.False(Retires(traj, inTail, out string tail));
            Assert.Equal(DebrisRelativePlaybackPolicy.CoveredByPredictedTailReason, tail);
        }

        [Fact]
        public void GapLongerThanOneSampleInterval_StillRetires()
        {
            double farStart = RelEnd + DebrisRelativePlaybackPolicy.SectionSeamMaxGapSeconds + 0.01;
            MockTrajectory traj = Debris(absStart: farStart);

            Assert.True(Retires(traj, RelEnd + 0.25, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.NoCoveringSectionReason, reason);
        }

        [Fact]
        public void ShortGap_WhoseRelativeEdgeHasNoShadow_StillRetires()
        {
            // The section's body-fixed shadow stops a second before its end: the seam edge is
            // not authored, so the gap after it is missing coverage, not a seam.
            MockTrajectory traj = Debris(relShadowEnd: RelEnd - 1.0);

            Assert.True(Retires(traj, 1184904.55, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.NoCoveringSectionReason, reason);
        }

        [Fact]
        public void PastTheLastSectionWithoutATail_RetiresBeyondTheEdgeTolerance()
        {
            MockTrajectory traj = Debris();
            traj.OrbitSegments.Clear();

            Assert.False(Retires(traj, AbsEnd + 5e-7, out string edge));
            Assert.Equal(DebrisRelativePlaybackPolicy.CoveredBySectionSeamReason, edge);
            Assert.True(Retires(traj, AbsEnd + 1e-3, out string past));
            Assert.Equal(DebrisRelativePlaybackPolicy.NoCoveringSectionReason, past);
        }

        [Theory]
        [InlineData(0.5, true)]
        [InlineData(0.49, true)]
        [InlineData(0.52, false)]
        [InlineData(2.0, false)]
        public void IsOnAuthoredSectionSeam_GapBound(double gap, bool seam)
        {
            var sections = new List<TrackSection>
            {
                Relative(100.0, 110.0, 110.0),
                Absolute(110.0 + gap, 150.0),
            };

            Assert.Equal(seam, DebrisRelativePlaybackPolicy.IsOnAuthoredSectionSeam(
                sections, 110.0 + gap / 2.0));
        }

        [Fact]
        public void IsOnAuthoredSectionSeam_BeforeTheFirstSection_IsNotASeam()
        {
            var sections = new List<TrackSection> { Absolute(110.0, 150.0) };

            Assert.False(DebrisRelativePlaybackPolicy.IsOnAuthoredSectionSeam(sections, 109.9));
            Assert.False(DebrisRelativePlaybackPolicy.IsOnAuthoredSectionSeam(null, 109.9));
            Assert.False(DebrisRelativePlaybackPolicy.IsOnAuthoredSectionSeam(sections, double.NaN));
        }

        private static TrackSection Sampled(double startUT, double endUT, params double[] uts)
        {
            TrackSection section = Relative(startUT, endUT, endUT);
            section.frames = new List<TrajectoryPoint>();
            section.bodyFixedFrames = new List<TrajectoryPoint>();
            foreach (double ut in uts)
            {
                section.frames.Add(Offset(ut));
                section.bodyFixedFrames.Add(Pt(ut));
            }
            return section;
        }

        private static bool EdgeSeam(List<TrackSection> sections, int sectionIndex, double ut)
        {
            return DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam(
                sections, sectionIndex, ut, out _, out _, out _, out _);
        }

        // The Duna return craft of the owner's Steam rewatch 2026-12-23 (recording 966ee34d), UTs
        // less 111948000: it has no parent anchor, and the lander its Relative sections name ended
        // 56 s before it began, so only the body-fixed samples draw it. Sections 1 and 3 (2 and 4 in
        // the row) end 0.16 s and 0.10 s after their last sample.
        private static List<TrackSection> ReturnCraftSections()
        {
            return new List<TrackSection>
            {
                Absolute(464.962, 465.002),
                Relative(473.922, 485.082, 484.922),
                Absolute(485.082, 485.122),
                Relative(485.122, 512.282, 512.182),
                // Starts with the previous section's last sample, as the recorder writes it.
                Sampled(512.282, 588.582, 512.182, 512.282, 588.402),
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                    startUT = 588.582, endUT = 9000.0,
                },
            };
        }

        [Theory]
        [InlineData(1, 485.0, true)]
        [InlineData(1, 485.082, true)]
        [InlineData(3, 512.25, true)]
        // Inside the samples the ordinary body-fixed draw answers.
        [InlineData(1, 480.0, false)]
        [InlineData(1, 484.922, false)]
        // The next section is orbit-only: the ghost carries on along its last stretch.
        [InlineData(4, 588.5, true)]
        // Outside the section, or not a Relative one.
        [InlineData(1, 485.1, false)]
        [InlineData(2, 485.1, false)]
        [InlineData(-1, 485.0, false)]
        [InlineData(9, 485.0, false)]
        public void TryGetRelativeSectionEdgeSeam_ReturnCraft(int sectionIndex, double ut, bool seam)
        {
            Assert.Equal(seam, EdgeSeam(
                ReturnCraftSections(), sectionIndex, ut));
        }

        [Theory]
        [InlineData(0.5, true)]
        [InlineData(0.52, false)]
        [InlineData(3.0, false)]
        public void TryGetRelativeSectionEdgeSeam_GapBound_TailAndHead(double gap, bool seam)
        {
            var tail = new List<TrackSection>
            {
                Relative(100.0, 110.0 + gap, 110.0),
                Absolute(110.0 + gap, 150.0),
            };
            Assert.Equal(seam, EdgeSeam(
                tail, 0, 110.0 + gap / 2.0));

            TrackSection late = Relative(110.0, 150.0, 150.0);
            late.bodyFixedFrames = new List<TrajectoryPoint> { Pt(110.0 + gap), Pt(150.0) };
            var head = new List<TrackSection> { Absolute(100.0, 110.0), late };
            Assert.Equal(seam, EdgeSeam(
                head, 1, 110.0 + gap / 2.0));
        }

        [Fact]
        public void TryGetRelativeSectionEdgeSeam_NoSurfaceToDrawBetween_IsNotASeam()
        {
            TrackSection oneSample = Relative(100.0, 110.2, 110.0);
            oneSample.bodyFixedFrames = new List<TrajectoryPoint> { Pt(110.0) };
            Assert.False(EdgeSeam(
                new List<TrackSection> { oneSample, Absolute(110.2, 150.0) }, 0, 110.1));

            Assert.False(EdgeSeam(null, 0, 110.1));
            Assert.False(EdgeSeam(
                ReturnCraftSections(), 1, double.NaN));
        }

        // A probe that left its ship at 100: one sample of the split, then samples of its own flight.
        private static List<TrackSection> SplitProbe(double gap)
        {
            TrackSection split = Relative(100.0, 100.0 + gap, 100.0);
            split.frames = new List<TrajectoryPoint> { Offset(100.0) };
            split.bodyFixedFrames = new List<TrajectoryPoint> { Pt(100.0) };
            return new List<TrackSection> { split, Absolute(100.0 + gap, 150.0) };
        }

        // catches: a probe hidden for its first half second though its recording starts at the split
        // (lane GS-8 2026-12-26_0455: the split at 147.12, the next sample at 147.64).
        [Theory]
        // gap to the first ordinary sample, time after the split, seam
        [InlineData(0.52, 0.0, true)]
        [InlineData(0.52, 0.02, true)]
        [InlineData(0.52, 0.5, true)]
        [InlineData(0.54, 0.53, true)]
        [InlineData(1.0, 0.5, true)]
        [InlineData(1.02, 0.5, false)]
        public void LoneSampleOfASplit_IsDrawnTowardsTheNextSection(double gap, double after, bool seam)
        {
            List<TrackSection> sections = SplitProbe(gap);
            Assert.Equal(seam, EdgeSeam(sections, 0, 100.0 + after));

            var traj = new MockTrajectory
            {
                RecordingId = "probe-rec", IsDebris = false, ParentAnchorRecordingId = "parent-rec", EndUTOverride = 150.0,
            };
            traj.TrackSections.AddRange(sections);
            Assert.Equal(!seam, Retires(traj, 100.0 + after, out string reason));
            Assert.Equal(seam ? DebrisRelativePlaybackPolicy.CoveredBySectionSeamReason
                : "relative-only-without-body-fixed-primary", reason);
            List<TrajectoryPoint> samples = DebrisRelativePlaybackPolicy.RelativeEdgeSeamSamples(
                traj, 0, 100.0 + after, out _);
            Assert.Equal(seam, samples != null);
            if (seam)
                Assert.Equal(new[] { 100.0, 100.0 + gap }, new[] { samples[0].ut, samples[1].ut });
        }

        [Fact]
        public void LoneSample_NotOfASplit_OrWithNothingAfterIt_IsNotASeam()
        {
            List<TrackSection> later = SplitProbe(0.3);
            later.Insert(0, Absolute(50.0, 100.0));
            Assert.False(EdgeSeam(later, 1, 100.1));

            List<TrackSection> alone = SplitProbe(0.3);
            alone.RemoveAt(1);
            Assert.False(EdgeSeam(alone, 0, 100.1));
        }

        // The mother ship of LoneSampleBeforeACoast below, 100 km over Kerbin, its last sample read a physics tick early,
        // 0.1 s after the one before.
        // catches: 1.2 km too far or too short after 2.76 s at a speed read from those two, then a step onto the coast.
        [Theory]
        [InlineData(false, 0.0)]
        [InlineData(true, 0.0)]
        // A piece turned with its planet: its samples are longitudes of their own, so it goes the way the orbit goes and no farther.
        [InlineData(false, 40.0)]
        [InlineData(true, 40.0)]
        public void AStretchFlownOnToACoast_EndsWhereTheCoastStarts(bool twoSamples, double turned)
        {
            const double Last = 265.163, CoastAt = 265.563;
            var kerbin = new TrajectoryMath.BoundaryFrame.BodyRotation
                { BodyName = "Kerbin", Radius = 600000.0, GravParameter = 3.5316e12, RotationPeriod = 21549.425, InitialRotationDeg = 90.0, Rotates = true };
            CoastBridgePlayback.BridgeBodiesForTesting = name => new UnrecordedCoastBridge.BridgeBody { Rotation = kerbin };
            try
            {
                var orbits = new List<OrbitSegment> { new OrbitSegment { startUT = CoastAt, endUT = 24000.0, inclination = 12.0, eccentricity = 0.01, semiMajorAxis = 700000.0, epoch = CoastAt, bodyName = "Kerbin" } };
                TrajectoryPoint On(double ut, double readAt)
                {
                    Assert.True(TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(orbits, readAt, n => kerbin, out _, out double lat, out double lon, out double alt));
                    return Pt(ut, lat, lon + turned, alt);
                }
                Vector3d Place(TrajectoryPoint p) => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude, p.longitude, p.altitude, kerbin.Radius);
                TrackSection before = Relative(233.683, Last, Last), own = Relative(Last, CoastAt, CoastAt);
                TrajectoryPoint early = On(Last - 0.1, Last - 0.1), last = On(Last, Last - 0.02);
                before.bodyFixedFrames = new List<TrajectoryPoint> { early, last };
                own.bodyFixedFrames = twoSamples ? new List<TrajectoryPoint> { early, last } : new List<TrajectoryPoint> { last };
                own.startUT = own.bodyFixedFrames[0].ut;
                before.endUT = own.startUT;
                var sections = new List<TrackSection>
                {
                    before, own,
                    new TrackSection { referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = CoastAt, endUT = 24000.0, checkpoints = orbits },
                };
                Assert.True(DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam(
                    sections, 1, Last + 0.2, out _, out _, out TrajectoryPoint from, out TrajectoryPoint to));
                Assert.Equal(last.longitude, from.longitude);
                Assert.Equal(CoastAt, to.ut);
                // A turned piece keeps the tick it was read early by, 45 m.
                double off = (Place(to) - Place(On(CoastAt, CoastAt))).magnitude;
                Assert.InRange(off, turned == 0.0 ? 0.0 : 35.0, turned == 0.0 ? 0.01 : 50.0);
            }
            finally
            {
                CoastBridgePlayback.BridgeBodiesForTesting = null;
            }
        }

        // A mother ship of the owner's career, UTs less 28019000: the lander it is recorded beside ended 90 s before, the
        // section has the one sample it began with, and an orbit-only one follows. It goes on along the way it came.
        private static List<TrackSection> LoneSampleBeforeACoast(double endUT, double previousEndUT = 265.163)
        {
            TrackSection before = Relative(233.683, previousEndUT, previousEndUT), lone = Relative(265.163, endUT, endUT);
            before.bodyFixedFrames = new List<TrajectoryPoint> { Pt(261.66, lon: 1.0), Pt(264.683, lon: 1.9), Pt(265.163, lon: 2.0) };
            lone.bodyFixedFrames = new List<TrajectoryPoint> { Pt(265.163, lon: 2.0) };
            return new List<TrackSection>
            {
                before, lone,
                new TrackSection { referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = endUT, endUT = 24000.0 },
            };
        }

        // catches: the ghost of a ship gone for the 2.76 s between its last sample beside a lander left behind and its coast
        // (career mission 34), in flight, on the map and at the Space Center: all of them ask here.
        [Theory]
        [InlineData(267.923, 265.2, true)]
        [InlineData(267.923, 267.9, true)]
        [InlineData(268.17, 266.0, false)]
        public void LoneSampleBeforeACoast_GoesOnAlongTheWayItCame(double endUT, double ut, bool seam)
        {
            List<TrackSection> sections = LoneSampleBeforeACoast(endUT);
            Assert.Equal(seam, DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam(
                sections, 1, ut, out _, out bool covers, out TrajectoryPoint before, out TrajectoryPoint after));
            Assert.False(covers);
            if (!seam)
                return;
            Assert.Equal(265.163, before.ut);
            Assert.Equal(endUT, after.ut);
            // The speed of the last stretch: 0.1 degree in 0.48 s.
            Assert.Equal(2.0 + (endUT - 265.163) * 0.1 / 0.48, after.longitude, 9);
            // Not across a hole before it, nor before its own sample.
            Assert.False(EdgeSeam(LoneSampleBeforeACoast(endUT, previousEndUT: 264.6), 1, ut));
            Assert.False(EdgeSeam(sections, 1, 265.163));
        }

        // The next section repeats this one's last sample, so the far sample is its second one, and
        // both come back body-fixed (never the anchor-local metre offsets of the same instants).
        [Fact]
        public void TryGetRelativeSectionEdgeSeam_ReturnsTheBodyFixedSamplesAroundTheUT()
        {
            Assert.True(DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam(
                ReturnCraftSections(), 3, 512.25, out int neighbour, out bool covers,
                out TrajectoryPoint before, out TrajectoryPoint after));
            Assert.Equal(4, neighbour);
            Assert.True(covers);
            Assert.Equal(512.182, before.ut);
            Assert.Equal(512.282, after.ut);
            Assert.Equal(1.0, before.latitude);
            Assert.Equal(1.0, after.latitude);
        }

        // The coast of 34465e0c in the owner's career copy: samples 3 to 5 s apart, and a section that
        // closes 2.2 s after its last one. The next section starts with that sample and draws the same
        // stretch from its own start on, so the wide sample spacing is no hole.
        [Fact]
        public void TryGetRelativeSectionEdgeSeam_NeighbourStartsWithTheLastSample_CoversAWideSpacing()
        {
            var sections = new List<TrackSection>
            {
                Relative(294.732, 299.932, 297.732),
                Sampled(299.932, 302.672, 297.732, 300.732, 302.672),
            };
            Assert.True(EdgeSeam(sections, 0, 299.5));

            // Mirror: the section before runs past this one's start and its first sample.
            var head = new List<TrackSection>
            {
                Sampled(290.0, 295.0, 290.0, 294.0, 298.0),
                Sampled(295.0, 310.0, 298.0, 310.0),
            };
            Assert.True(EdgeSeam(head, 1, 296.0));

            // With no shared sample the same distance is a hole.
            sections[1] = Sampled(299.932, 302.672, 300.732, 302.672);
            Assert.False(EdgeSeam(sections, 0, 299.5));
        }

        // The last section of a recording (an EVA that ends at the boarding), or one an orbit-only
        // section follows: the ghost goes on along its last stretch, at most one of its own sample
        // intervals, 2 s here (todos GHOST-TAIL-LEFTOVERS, REWATCH-ENDS-IN-SECTION-TAIL-HOLE).
        [Theory]
        [InlineData(0.16, false, true)]
        [InlineData(0.16, true, true)]
        [InlineData(1.0, false, true)]
        [InlineData(1.0, true, true)]
        [InlineData(2.1, false, false)]
        [InlineData(2.1, true, false)]
        public void TryGetRelativeSectionEdgeSeam_NothingToDrawTowards_CarriesOnAlongTheLastStretch(
            double gap, bool orbitOnlyNext, bool seam)
        {
            TrackSection last = Relative(100.0, 110.0 + gap, 110.0);
            // Two samples of one instant say nothing about the motion.
            last.bodyFixedFrames = new List<TrajectoryPoint>
                { Pt(108.0, 1.0, 179.9, 5000.0), Pt(109.99, 1.1, -179.9, 5010.0), Pt(110.0, 1.1, -179.9, 5010.0) };
            var sections = new List<TrackSection> { last };
            if (orbitOnlyNext)
                sections.Add(new TrackSection
                {
                    referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 110.0 + gap, endUT = 900.0,
                });

            Assert.Equal(seam, DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam(
                sections, 0, 110.0 + gap / 2.0, out _, out bool covers, out TrajectoryPoint before,
                out TrajectoryPoint after));
            Assert.False(covers);
            if (!seam) return;
            Assert.Equal(110.0, before.ut);
            Assert.Equal(110.0 + gap, after.ut, 9);
            Assert.Equal(1.1 + 0.1 * gap / 2.0, after.latitude, 9);
            Assert.Equal(-179.9 + 0.2 * gap / 2.0, after.longitude, 9);
            Assert.Equal(5010.0 + 10.0 * gap / 2.0, after.altitude, 6);
        }

        // The bound follows the sampling: never under half a second, never over three.
        [Theory]
        [InlineData(0.2, 0.5, true)]
        [InlineData(0.2, 0.6, false)]
        [InlineData(3.0, 2.9, true)]
        [InlineData(20.0, 3.0, true)]
        [InlineData(20.0, 3.1, false)]
        public void TryGetRelativeSectionEdgeSeam_CarryOnBound_IsTheSectionsOwnSampleInterval(
            double spacing, double gap, bool seam)
        {
            var sections = new List<TrackSection>
                { Sampled(100.0, 140.0 + gap, 100.0, 140.0 - spacing, 140.0) };
            Assert.Equal(seam, EdgeSeam(sections, 0, 140.0 + gap / 2.0));
        }

        // A probe that came off its ship: the section on the ship ends a few physics ticks after its
        // last sample, or, on a sparse coast, a second after it with an orbit next.
        private static MockTrajectory Probe(double hole, double spacing, TrackSection? next)
        {
            var traj = new MockTrajectory
            {
                RecordingId = "probe-rec", VesselName = "Probe", IsDebris = false,
                ParentAnchorRecordingId = "parent-rec", EndUTOverride = 500.0,
            };
            traj.TrackSections.Add(Sampled(100.0, 200.0 + hole, 100.0, 200.0 - spacing, 200.0));
            if (next.HasValue) traj.TrackSections.Add(next.Value);
            foreach (TrackSection s in traj.TrackSections)
                if (s.frames != null) traj.Points.AddRange(s.frames);
            return traj;
        }

        private static TrackSection Orbit(double startUT) => new TrackSection
        {
            referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = startUT, endUT = 500.0,
        };

        // Todo REWATCH-ENDS-IN-SECTION-TAIL-HOLE: one frame in the hole retired the probe's ghost,
        // which ended the watch and with it the rewatch.
        [Theory]
        [InlineData("relative", 0.04, 0.5)]
        [InlineData("absolute", 0.04, 0.5)]
        [InlineData("orbit", 0.04, 0.5)]
        [InlineData("orbit", 1.0, 3.0)]
        public void HoleInsideTheSectionsTail_IsDrawn_NotRetired(string nextKind, double hole, double spacing)
        {
            double end = 200.0 + hole;
            TrackSection next = nextKind == "relative" ? Relative(end, 500.0, 500.0)
                : nextKind == "absolute" ? Absolute(end, 500.0) : Orbit(end);
            MockTrajectory traj = Probe(hole, spacing, next);
            double ut = 200.0 + hole / 2.0;

            Assert.False(Retires(traj, ut, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.CoveredBySectionSeamReason, reason);
            Assert.True(GhostPlaybackEngine.AuthoredFrameGapHasShadowCoverage(traj, ut));
            Assert.NotNull(DebrisRelativePlaybackPolicy.RelativeEdgeSeamSamples(traj, 0, ut, out _));
        }

        [Theory]
        [InlineData("absolute", 0.6)]
        [InlineData("orbit", 3.5)]
        public void LongHoleInsideTheSectionsTail_StillRetires(string nextKind, double hole)
        {
            double end = 200.0 + hole;
            MockTrajectory traj = Probe(hole, 3.0, nextKind == "absolute" ? Absolute(end, 500.0) : Orbit(end));

            Assert.True(Retires(traj, 200.0 + hole / 2.0, out string reason));
            Assert.Equal("relative-and-body-fixed-frames-out-of-range", reason);
            Assert.False(GhostPlaybackEngine.AuthoredFrameGapHasShadowCoverage(traj, 200.0 + hole / 2.0));
        }

        [Fact]
        public void BodyFixedPrimary_TriesTheEdgeSeamBeforeItRefuses()
        {
            string source = SourceScanText.StripCSharpComments(ParsekFlightGhostPositionerSourceFiles.ReadAll(
                System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "Source", "Parsek"))));
            int start = source.IndexOf("IGhostPositioner.TryPositionFromBodyFixedPrimary(", StringComparison.Ordinal);
            Assert.True(start > 0);
            int uncovered = source.IndexOf("if (!ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(", start, StringComparison.Ordinal);
            Assert.True(uncovered > start);
            int seam = source.IndexOf("if (TryDrawBodyFixedPrimaryEdgeSeam(", start, StringComparison.Ordinal);
            int refusal = source.IndexOf("return false;", uncovered, StringComparison.Ordinal);
            Assert.InRange(seam, uncovered, refusal);
        }

        private static Recording Seamed(params TrackSection[] sections)
        {
            var rec = new Recording { RecordingId = "seamed", TrackSections = new List<TrackSection>(sections) };
            foreach (TrackSection s in sections) rec.Points.AddRange(s.frames);
            rec.ExplicitEndUT = sections[sections.Length - 1].endUT;
            return rec;
        }

        // The map icon stands where the ghost is drawn, also where the next section's own samples draw it.
        [Fact]
        public void MapIcon_IsPlacedAcrossTheSeam_AndNotAcrossALongerHole()
        {
            GhostMapPlacementResolver.PlacementPlan Plan(Recording rec, double ut)
            {
                int cached = 0;
                return GhostMapPlacementResolver.Plan(rec, ut, ref cached);
            }

            Recording short1 = Seamed(Relative(100.0, 110.2, 110.0), Absolute(110.2, 150.0));
            GhostMapPlacementResolver.PlacementPlan plan = Plan(short1, 110.1);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.None, plan.Refusal);
            Assert.Equal((1.0, 2.0, 5000.0), (plan.Sampled.latitude, plan.Sampled.longitude, plan.Sampled.altitude));
            Assert.True(plan.FromRelativeShadow);
            Assert.Equal("parent-rec", plan.ShadowAnchorRecordingId);

            Recording end = Seamed(Relative(100.0, 110.2, 110.0));
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.None, Plan(end, 110.1).Refusal);

            Recording hole = Seamed(Relative(100.0, 118.5, 110.0), Absolute(118.5, 150.0));
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.RelativeNotCovered, Plan(hole, 111.0).Refusal);

            // A part that came off a parent is placed there too: its ghost no longer retires.
            short1.ParentAnchorRecordingId = "parent-rec";
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.None, Plan(short1, 110.1).Refusal);

            // The next section starts with this one's last sample and is Absolute: a flat sample, no shadow.
            TrackSection next = Absolute(112.0, 150.0);
            next.frames = new List<TrajectoryPoint> { Pt(110.0), Pt(114.0, 3.0), Pt(150.0) };
            plan = Plan(Seamed(Relative(100.0, 112.0, 110.0), next), 111.0);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.None, plan.Refusal);
            Assert.Equal(1.5, plan.Sampled.latitude, 9);
            Assert.False(plan.FromRelativeShadow);
        }

        private static TrajectoryPoint? IconAt(Recording rec, double ut)
        {
            int cached = 0;
            GhostMapPlacementResolver.PlacementPlan plan = GhostMapPlacementResolver.Plan(rec, ut, ref cached);
            Assert.True(plan.Refusal == GhostMapPlacementResolver.PlacementRefusal.None
                || plan.Refusal == GhostMapPlacementResolver.PlacementRefusal.RelativeNotCovered);
            return plan.Refusal == GhostMapPlacementResolver.PlacementRefusal.None ? plan.Sampled : (TrajectoryPoint?)null;
        }

        // catches: a lander with no map icon for 1.3 s past its last sample beside its mother ship (career mission 48), while
        // its replay stands beside that ship. The holes of the fixtures depot-route-ground-stop-derived (5.62 s),
        // duna-depot-undocked (3.82 s) and interbody-route-recorded (2.22 s). A part that came off a parent retires there.
        [Theory]
        [InlineData(1.3, false, true)]
        [InlineData(2.22, false, true)]
        [InlineData(3.82, false, true)]
        [InlineData(5.62, false, true)]
        [InlineData(8.0, false, true)]
        [InlineData(8.1, false, false)]
        [InlineData(1.3, true, false)]
        public void MapIcon_StaysOverALongerHole_BetweenTheSamplesAroundIt(double gap, bool cameOffAParent, bool placed)
        {
            TrackSection early = Relative(100.0, 110.0 + gap, 110.0), after = Absolute(110.0 + gap, 150.0);
            early.bodyFixedFrames = new List<TrajectoryPoint> { Pt(109.5, 1.0), Pt(110.0, 2.0) };
            after.frames = new List<TrajectoryPoint> { Pt(110.0 + gap, 4.0), Pt(150.0, 4.0) };
            Recording tail = Seamed(early, after);

            TrackSection before = Absolute(100.0, 110.0), late = Relative(110.0, 150.0, 150.0);
            before.frames = new List<TrajectoryPoint> { Pt(100.0, 2.0), Pt(110.0, 2.0) };
            late.bodyFixedFrames = new List<TrajectoryPoint> { Pt(110.0 + gap, 4.0), Pt(150.0, 4.0) };
            Recording head = Seamed(before, late);

            foreach (Recording rec in new[] { tail, head })
            {
                rec.ParentAnchorRecordingId = cameOffAParent ? "parent-rec" : null;
                TrajectoryPoint? icon = IconAt(rec, 110.0 + gap / 2.0);
                Assert.Equal(placed, icon.HasValue);
                if (placed) Assert.Equal(3.0, icon.Value.latitude, 9);
            }
        }

        // The same with an orbit after it, or nothing: on along its last stretch, for three seconds whatever its samples' interval.
        [Theory]
        [InlineData(1.3, false, true)]
        [InlineData(3.0, false, true)]
        [InlineData(3.1, false, false)]
        [InlineData(1.3, true, false)]
        public void MapIcon_GoesOnAlongTheLastStretch_WithNothingToDrawTowards(double gap, bool cameOffAParent, bool placed)
        {
            foreach (bool orbitNext in new[] { false, true })
            {
                TrackSection last = Relative(100.0, 110.0 + gap, 110.0);
                last.bodyFixedFrames = new List<TrajectoryPoint> { Pt(109.5, 1.0), Pt(110.0, 2.0) };
                Recording rec = Seamed(last);
                rec.ParentAnchorRecordingId = cameOffAParent ? "parent-rec" : null;
                if (orbitNext)
                {
                    rec.TrackSections.Add(Orbit(110.0 + gap));
                    rec.ExplicitEndUT = 500.0;
                }
                TrajectoryPoint? icon = IconAt(rec, 110.0 + gap / 2.0);
                Assert.Equal(placed, icon.HasValue);
                if (placed) Assert.Equal(2.0 + gap, icon.Value.latitude, 9);
            }
        }

        // Flight asks for the hole of the recording, not of its sections alone, or its replay would go where the icon stays.
        [Fact]
        public void FlightAsksForTheSameHoleAsTheMap()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            string Flat(string text) => System.Text.RegularExpressions.Regex.Replace(SourceScanText.StripCSharpComments(text), "\\s+", " ");
            Assert.Contains("TryGetRelativeSectionEdgeSeam( trajectory, sectionIndex, targetUT,",
                Flat(ParsekFlightGhostPositionerSourceFiles.ReadAll(root)));
            Assert.Contains("TryGetRelativeSectionEdgeSeam( traj, sectionIndex, playbackUT,",
                Flat(FarWatchMunFixTests.Read("Ghost/GhostPlaybackEngine.SectionPositioning.cs")));
        }

        // The Space Center draws a section on a station it holds no recording of from the same samples.
        [Theory]
        [InlineData(0.2, true)]
        [InlineData(2.0, true)]
        [InlineData(8.5, false)]
        public void SpaceCenter_DrawsAForeignAnchoredSectionAcrossTheSeam(double gap, bool drawn)
        {
            TrackSection section = Relative(100.0, 110.0 + gap, 110.0);
            section.anchorRecordingId = null;
            section.anchorVesselId = 77u;
            int cachedIndex = 0;
            int source = ParsekKSC.KscFlatPointFrameSourceKey;
            bool resolved = ParsekKSC.TryInterpolateKscPlaybackPose(
                Seamed(section, Absolute(110.0 + gap, 150.0)), ref cachedIndex, ref source, 110.0 + gap / 2.0,
                (string body, double lat, double lon, double alt, out Vector3d pos, out Quaternion rot) =>
                {
                    pos = new Vector3d(lat, lon, alt);
                    rot = Quaternion.identity;
                    return true;
                },
                null, out ParsekKSC.KscPoseResolution pose);
            Assert.Equal(drawn, resolved);
            if (drawn) Assert.Equal(5000.0, pose.WorldPos.z, 6);
        }

        [Fact]
        public void RelativeSectionEdgeSeam_IsDrawnBeforeTheGhostIsRetired()
        {
            string source = SourceScanText.StripCSharpComments(ParsekFlightGhostPositionerSourceFiles.ReadAll(
                System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "Source", "Parsek"))));
            int fallback = source.IndexOf(
                "private bool TryUseRelativeBodyFixedPrimaryFallback(", StringComparison.Ordinal);
            Assert.True(fallback > 0);
            int end = source.IndexOf("int absolutePlaybackIdx", fallback, StringComparison.Ordinal);
            Assert.Contains("return TryDrawRelativeSectionEdgeSeam(",
                source.Substring(fallback, end - fallback));
            int seam = source.IndexOf(
                "private static bool TryGetRelativeEdgeSeamSurface(", StringComparison.Ordinal);
            int seamEnd = source.IndexOf(
                "private void RetireUnresolvedRecordedRelative(", seam, StringComparison.Ordinal);
            string body = source.Substring(seam, seamEnd - seam);
            // A parent-anchored recording is drawn there too, but never across a station leave.
            Assert.Contains("trajectory.ParentAnchorRecordingId == null && StationLeaveBlend.TryGetSamplesAcross(", body);
            Assert.Contains("TryGetRelativeSectionEdgeSeam(", body);
        }

        // The Duna lander of the owner's Steam rewatch 2026-12-21 (recording 1203a855): the last
        // section closes at the lander's last sample, the row at Bob's EVA two ticks later, where
        // the next recording (533f4e84) starts.
        private const double LanderSectionEnd = 111942734.55722491;
        private const double LanderRowEnd = 111942734.59722491;

        private static MockTrajectory LanderEndingAtAnEva(double rowEnd = LanderRowEnd)
        {
            var traj = new MockTrajectory
            {
                RecordingId = "lander-rec",
                VesselName = "Duna 4 - CL Test 1 Lander",
                IsDebris = false,
                ParentAnchorRecordingId = "parent-rec",
                EndUTOverride = rowEnd,
            };
            traj.TrackSections.Add(Absolute(111942733.61722511, LanderSectionEnd));
            traj.Points.Add(Pt(111942733.61722511));
            traj.Points.Add(Pt(LanderSectionEnd));
            return traj;
        }

        [Theory]
        [InlineData(111942734.557227)]
        [InlineData(111942734.58100887)]     // the frame that ended the watch (K.log line 98288)
        [InlineData(LanderRowEnd)]
        public void RowEndHole_ToTheRecordingsOwnEnd_IsASeam_NotRetired(double ut)
        {
            Assert.False(Retires(LanderEndingAtAnEva(), ut, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.CoveredBySectionSeamReason, reason);
        }

        [Fact]
        public void RowEndHole_LongerThanOneSampleInterval_StillRetires()
        {
            MockTrajectory traj = LanderEndingAtAnEva(rowEnd: LanderSectionEnd + 0.52);

            Assert.True(Retires(traj, LanderSectionEnd + 0.1, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.NoCoveringSectionReason, reason);
        }

        [Fact]
        public void RowEndHole_PastTheRowsOwnEnd_StillRetires()
        {
            Assert.True(Retires(LanderEndingAtAnEva(), LanderRowEnd + 0.01, out string reason));
            Assert.Equal(DebrisRelativePlaybackPolicy.NoCoveringSectionReason, reason);
        }

        [Fact]
        public void RowEndHole_WithARecordedOrbitPastTheSection_IsNotDrawnFromPoints()
        {
            // An orbit segment that is not predicted is never the parent-anchored fallback.
            MockTrajectory traj = LanderEndingAtAnEva();
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = LanderSectionEnd, endUT = LanderRowEnd, bodyName = "Duna",
                semiMajorAxis = 400000.0, isPredicted = false,
            });

            Assert.False(DebrisRelativePlaybackPolicy.IsOnRowEndSeam(traj, 111942734.58100887));
        }

        [Fact]
        public void RowEndHole_WhoseRelativeSectionHasNoShadowAtItsEnd_IsNotASeam()
        {
            MockTrajectory traj = LanderEndingAtAnEva();
            traj.TrackSections[0] = Relative(111942733.61722511, LanderSectionEnd, 111942733.9);

            Assert.False(DebrisRelativePlaybackPolicy.IsOnRowEndSeam(traj, 111942734.58100887));
        }
    }
}
