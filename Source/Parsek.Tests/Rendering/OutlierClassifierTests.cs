using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Rendering;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.Rendering
{
    /// <summary>
    /// Tests for the Phase 8 <see cref="OutlierClassifier"/> (design doc
    /// §14, §18 Phase 8, §19.2 Outlier Rejection rows). Touches shared
    /// static <c>ParsekLog</c> state so runs in the Sequential collection.
    /// </summary>
    [Collection("Sequential")]
    public class OutlierClassifierTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CelestialBody fakeKerbin;

        public OutlierClassifierTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            // Use fakeKerbin with a known SOI so altitude tests exercise the
            // upper bound. radius 600000, gravParameter 3.5316e12, soi 84M.
            fakeKerbin = TestBodyRegistry.CreateBody("Kerbin", radius: 600000.0, gravParameter: 3.5316e12);
            typeof(CelestialBody).GetField("sphereOfInfluence")?.SetValue(fakeKerbin, 84_159_286.0);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording MakeRecording(string id, TrackSection section)
        {
            var rec = new Recording { RecordingId = id };
            rec.TrackSections.Add(section);
            return rec;
        }

        private static TrackSection MakeSection(SegmentEnvironment env, ReferenceFrame refFrame,
            List<TrajectoryPoint> frames)
        {
            return new TrackSection
            {
                environment = env,
                referenceFrame = refFrame,
                source = TrackSectionSource.Active,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                startUT = frames.Count > 0 ? frames[0].ut : 0.0,
                endUT = frames.Count > 0 ? frames[frames.Count - 1].ut : 0.0,
            };
        }

        private static TrajectoryPoint MakePoint(double ut, double lat, double lon, double alt,
            Vector3 velocity = default(Vector3), string bodyName = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt,
                rotation = Quaternion.identity, velocity = velocity, bodyName = bodyName,
            };
        }

        // ----- acceleration -----

        [Fact]
        public void OutlierClassifier_ExoBallistic_RejectsKrakenAccel()
        {
            // Velocity-based: prev v=10 m/s, cur v=2010 m/s, dt=1 → a=2000 m/s².
            // ExoBallistic ceiling is 50 m/s² → rejected.
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100, 0, 0, 80000, new Vector3(10, 0, 0)),
                MakePoint(101, 0.001, 0.001, 80100, new Vector3(10, 0, 0)),
                MakePoint(102, 0.002, 0.002, 80200, new Vector3(2010, 0, 0)), // kraken accel
                MakePoint(103, 0.003, 0.003, 80300, new Vector3(2010, 0, 0)),
                MakePoint(104, 0.004, 0.004, 80400, new Vector3(2010, 0, 0)),
                MakePoint(105, 0.005, 0.005, 80500, new Vector3(2010, 0, 0)),
            };
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-accel", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.True(flags.IsRejected(2), "Sample 2 (kraken-accel) should be rejected");
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.Acceleration) != 0,
                "Acceleration bit must be set on classifierMask");
        }

        [Fact]
        public void OutlierClassifier_ExoPropulsive_AcceptsHighTwrBurn()
        {
            // 100 m/s²burn (10g) is OK under the 200 m/s² ExoPropulsive ceiling.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
            {
                frames.Add(MakePoint(100 + i, 0.0001 * i, 0.0001 * i, 80000 + 10 * i,
                    new Vector3(100 * i, 0, 0))); // velocity rises by 100 each second
            }
            var sec = MakeSection(SegmentEnvironment.ExoPropulsive, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-burn", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.Equal(0, flags.RejectedCount);
            Assert.Equal(0, flags.ClassifierMask);
        }

        [Fact]
        public void OutlierClassifier_VelocityZero_SkipsAccelTest()
        {
            // Plan deviation: when velocity is unavailable (Vector3.zero on
            // both samples), the position-2nd-derivative fallback would
            // wildly over-flag normal orbital trajectories. Phase 8 ships
            // skipping the test outright when velocity is zero. This pins
            // the deviation so any future re-introduction of the fallback
            // surfaces here.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
            {
                frames.Add(MakePoint(100 + i, 0.01 * i, 0.05 * i, 80000 + 100 * i));
            }
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-novel", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.Equal(0, flags.RejectedCount);
        }

        // ----- bubble radius -----

        [Fact]
        public void OutlierClassifier_BubbleRadius_RejectsTeleport()
        {
            // 10° latitude jump → ~104 km position delta, well over 2500 m cap.
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100, 0.0, 0.0, 80000),
                MakePoint(101, 0.001, 0.001, 80100),
                MakePoint(102, 10.001, 0.002, 80200), // kraken teleport
                MakePoint(103, 10.002, 0.003, 80300),
                MakePoint(104, 10.003, 0.004, 80400),
                MakePoint(105, 10.004, 0.005, 80500),
            };
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-bub", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.True(flags.IsRejected(2));
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.BubbleRadius) != 0);
        }

        [Fact]
        public void OutlierClassifier_BubbleRadius_SparseFastAscentNotRejected()
        {
            // Regression for s18 upper-stage false positives: these samples
            // move ~6 km over ~3 s at ~2.2 km/s with only ~6.5 m/s^2 delta-v.
            // That is ordinary ExoBallistic ascent/coast spacing, not a
            // single-tick teleport.
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(16922.542872685848, -0.16649755643677111, -43.778479122627921,
                    70009.2171392627, new Vector3(-424.037048f, -4.56134272f, -2188.33057f)),
                MakePoint(16925.582872685914, -0.1674615796382424, -43.204349460566412,
                    70862.233326295391, new Vector3(-404.2505f, -4.49172544f, -2189.03442f)),
                MakePoint(16926.142872685927, -0.16763672799253798, -43.098762352898973,
                    71020.147707400378, new Vector3(-400.61087f, -4.478877f, -2189.1416f)),
                MakePoint(16929.174057988723, -0.16857165153462, -42.528177686166181,
                    71879.04830166616, new Vector3(-380.9396f, -4.40920544f, -2189.60181f)),
                MakePoint(16931.168771733865, -0.16918077406755144, -42.149813421100376,
                    72453.114339397522, new Vector3(-368.022034f, -4.36324739f, -2189.79688f)),
            };
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-s18-sparse-ascent", sec);
            CelestialBody capturedKerbin = fakeKerbin;

            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);

            Assert.Equal(0, flags.RejectedCount);
            Assert.Equal(0, flags.ClassifierMask);
        }

        [Fact]
        public void OutlierClassifier_BubbleRadius_RejectsTeleportBeyondVelocityEnvelope()
        {
            // The velocity-aware allowance must not turn the bubble-radius
            // classifier off for fast vessels. A 10° latitude jump is still
            // far beyond what a 2.2 km/s vessel can cover in 3 seconds.
            Vector3 fast = new Vector3(2200f, 0f, 0f);
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100, 0.0, 0.0, 80000, fast),
                MakePoint(103, 0.01, 0.01, 81000, fast),
                MakePoint(106, 10.01, 0.02, 82000, fast), // teleport beyond speed envelope
                MakePoint(109, 10.02, 0.03, 83000, fast),
                MakePoint(112, 10.03, 0.04, 84000, fast),
            };
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-fast-teleport", sec);
            CelestialBody capturedKerbin = fakeKerbin;

            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);

            Assert.True(flags.IsRejected(2));
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.BubbleRadius) != 0);
        }

        [Fact]
        public void OutlierClassifier_BubbleRadius_PolarKraken_DetectsLongitudeFlip()
        {
            // Regression for P2-2: the previous flat-earth approximation
            // (Δlon × R × cos(meanLat)) collapsed to ≈ 0 at the poles
            // because cos(±89°) ≈ 0.0175. A 180° longitude flip at lat
            // ±89° still represents a real >2× radius arc near the pole;
            // haversine catches it. Without the haversine fix, this test
            // fails because the classifier underestimates the horizontal
            // component to a few hundred metres and the bubble cap (2500 m)
            // never trips.
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100, 89.0, 0.0, 80000),
                MakePoint(101, 89.0, 1.0, 80000),
                MakePoint(102, 89.0, 181.0, 80000), // 180° longitude flip at ~pole
                MakePoint(103, 89.0, 182.0, 80000),
                MakePoint(104, 89.0, 183.0, 80000),
                MakePoint(105, 89.0, 184.0, 80000),
            };
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-polar", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.True(flags.IsRejected(2),
                "Polar 180° longitude flip should trip the bubble-radius cap (haversine math)");
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.BubbleRadius) != 0);
        }

        // ----- altitude -----

        [Fact]
        public void OutlierClassifier_AltitudeOOR_RejectsBelowFloor()
        {
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100, 0, 0, -200), // below -100 m floor
                MakePoint(101, 0.001, 0, 50),
                MakePoint(102, 0.002, 0, 60),
                MakePoint(103, 0.003, 0, 70),
            };
            var sec = MakeSection(SegmentEnvironment.SurfaceMobile, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-alt-floor", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.True(flags.IsRejected(0));
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.AltitudeOutOfRange) != 0);
        }

        [Fact]
        public void OutlierClassifier_AltitudeOOR_RejectsAboveSOI()
        {
            // fakeKerbin SOI is 84M; altitude 100M is above SOI + 1000m margin.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 5; i++)
                frames.Add(MakePoint(100 + i, 0.001 * i, 0.001 * i, 80000));
            // Inject one above-SOI sample at index 2.
            var p = frames[2];
            p.altitude = 100_000_000.0; // 100M > 84M + 1000
            frames[2] = p;
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-alt-soi", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.True(flags.IsRejected(2));
        }

        [Fact]
        public void OutlierClassifier_AltitudeOOR_NullBody_NoRejection()
        {
            // bodyResolver returns null → altitude check is a no-op even
            // for absurd values (HR-9 visible: no rejection).
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 5; i++)
                frames.Add(MakePoint(100 + i, 0, 0, 999_999_999.0)); // absurd alt
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-nobody", sec);
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                bodyResolver: name => null);
            Assert.Equal(0, flags.RejectedCount);
        }

        // ----- cluster -----

        // How many of the 16 samples the four injected kraken spikes actually reject. Pinned as a
        // constant so the positive Cluster case and the under-the-rate mirror below read against the
        // same measured number instead of a test-side recompute of the production gate.
        private const int ClusterRejectedSamples = 8;

        [Fact]
        public void OutlierClassifier_Cluster_FlagsSection_WhenRejectionRateIsOverTheGate()
        {
            // 16 samples with four alternating kraken spikes; the measured rejection rate is over
            // the 0.20 ClusterRateThreshold, so the section-wide Cluster bit is set.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 16; i++)
            {
                Vector3 v = new Vector3(i * 10, 0, 0);
                frames.Add(MakePoint(100 + i, 0.001 * i, 0.001 * i, 80000 + i * 10, v));
            }
            // Inject kraken acceleration spikes at ALTERNATING indices (all velocity-based, much
            // larger jump than the 10 m/s baseline). The original run of four CONSECUTIVE indices
            // only rejected 2 of 16 - a rate of 0.125, UNDER the 0.20 gate - because the interior
            // samples of a run share their neighbours' velocity, so the old cell's rate condition
            // was false and its Cluster assertion never executed at all.
            foreach (int idx in new[] { 4, 6, 8, 10 })
            {
                var p = frames[idx];
                p.velocity = new Vector3(100000, 0, 0); // huge accel from both neighbours
                frames[idx] = p;
            }
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-cluster", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            // The rejected count is pinned FIRST and unconditionally: the old cell wrapped the
            // Cluster assertion in a test-side recompute of the production rate gate, so any change
            // that lowered the rejection count silently disabled the assertion the name claims.
            Assert.Equal(16, flags.SampleCount);
            Assert.Equal(ClusterRejectedSamples, flags.RejectedCount);
            Assert.True(flags.RejectedCount > flags.SampleCount * 0.20); // over the 0.20 gate
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.Cluster) != 0);
        }

        /// <summary>
        /// Mirror of the Cluster cell just above: a rejection rate at or under the 0.20 gate leaves
        /// the section-wide Cluster bit CLEAR while the per-sample rejections still stand. Without
        /// this case a classifier that set Cluster whenever anything was rejected passed.
        /// </summary>
        [Fact]
        public void OutlierClassifier_Cluster_NotFlagged_WhenUnderTheRate()
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 16; i++)
            {
                Vector3 v = new Vector3(i * 10, 0, 0);
                frames.Add(MakePoint(100 + i, 0.001 * i, 0.001 * i, 80000 + i * 10, v));
            }
            // One kraken sample instead of four: the transitions into and out of it reject a
            // handful of samples, which must stay at or below 0.20 * 16 for this mirror to mean
            // anything - the assertion below pins that, so a threshold move reds rather than
            // quietly turning this into a second copy of the positive case.
            var p = frames[6];
            p.velocity = new Vector3(100000, 0, 0);
            frames[6] = p;
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-cluster-under", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);

            Assert.Equal(16, flags.SampleCount);
            Assert.True(flags.RejectedCount >= 1);
            Assert.False(flags.RejectedCount > flags.SampleCount * 0.20); // under the gate
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.Cluster) == 0);
        }

        // ----- endpoint handling -----

        [Fact]
        public void OutlierClassifier_FirstAndLastSamples_NoNeighborChecksSkipped()
        {
            // Samples 0 and 5 are endpoints — even with a far successor / predecessor,
            // delta-based bits don't fire on them (one-sided delta would double false
            // positive probability per plan §2.2).
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100, 0, 0, 80000, new Vector3(0, 0, 0)),
                // Kraken between 0 and 1 — still not flagged on sample 0.
                MakePoint(101, 0.001, 0.001, 80100, new Vector3(50000, 0, 0)),
                MakePoint(102, 0.002, 0.002, 80200, new Vector3(50001, 0, 0)),
                MakePoint(103, 0.003, 0.003, 80300, new Vector3(50002, 0, 0)),
                MakePoint(104, 0.004, 0.004, 80400, new Vector3(50003, 0, 0)),
                MakePoint(105, 10.0, 10.0, 80500, new Vector3(50004, 0, 0)), // last; teleport from prior
            };
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-edge", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.False(flags.IsRejected(0)); // first sample never flagged by delta-based tests
            Assert.False(flags.IsRejected(5)); // last sample never flagged by delta-based tests
        }

        // ----- HR-1 / HR-3 -----

        [Fact]
        public void OutlierClassifier_HR1_DoesNotMutateRecording()
        {
            // The classifier is read-only on Recording / TrackSection state.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
                frames.Add(MakePoint(100 + i, 0.001 * i, 0.001 * i, 80000 + i * 10));
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-hr1", sec);

            object pointsRef = rec.Points;
            object sectionsRef = rec.TrackSections;
            object framesRef = rec.TrackSections[0].frames;
            int countBefore = rec.TrackSections[0].frames.Count;

            // HR-1 is a WHOLE-PAYLOAD read-only invariant, so every sample's values are snapshotted,
            // not just sample 0's ut: an in-place rewrite of an interior sample (exactly the shape a
            // future write-back of rejection state would take) left the old assertion set green.
            var before = new List<TrajectoryPoint>(rec.TrackSections[0].frames);

            CelestialBody capturedKerbin = fakeKerbin;
            OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);

            Assert.Same(pointsRef, rec.Points);
            Assert.Same(sectionsRef, rec.TrackSections);
            Assert.Same(framesRef, rec.TrackSections[0].frames);
            Assert.Equal(countBefore, rec.TrackSections[0].frames.Count);
            for (int i = 0; i < before.Count; i++)
            {
                TrajectoryPoint b = before[i];
                TrajectoryPoint a = rec.TrackSections[0].frames[i];
                Assert.Equal(b.ut, a.ut);
                Assert.Equal(b.latitude, a.latitude);
                Assert.Equal(b.longitude, a.longitude);
                Assert.Equal(b.altitude, a.altitude);
                Assert.Equal(b.velocity, a.velocity);
                Assert.Equal(b.bodyName, a.bodyName);
                Assert.Equal(b.rotation, a.rotation);
                Assert.Equal(b.flags, a.flags);
            }
        }

        [Fact]
        public void OutlierClassifier_Determinism_SameInputSameOutput()
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
                frames.Add(MakePoint(100 + i, 0.001 * i, 0.001 * i, 80000 + i * 10,
                    new Vector3(i * 10, 0, 0)));
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-hr3", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            Func<string, CelestialBody> resolver = n => n == "Kerbin" ? capturedKerbin : null;
            OutlierFlags a = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default, resolver);
            OutlierFlags b = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default, resolver);
            Assert.Equal(a.ClassifierMask, b.ClassifierMask);
            Assert.Equal(a.RejectedCount, b.RejectedCount);
            Assert.Equal(a.SampleCount, b.SampleCount);
            Assert.Equal(a.PackedBitmap, b.PackedBitmap);
        }

        // ----- HR-7: RELATIVE / OrbitalCheckpoint short-circuit -----

        [Fact]
        public void OutlierClassifier_RelativeFrame_ReturnsEmptyFlags()
        {
            // RELATIVE frames store metre-offsets, not body-fixed lat/lon/alt.
            // Geographic-distance math would mis-flag everything.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
                frames.Add(MakePoint(100 + i, 100 + i * 5, 200 + i * 5, 50 + i));
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, frames);
            var rec = MakeRecording("rec-rel", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.Equal(0, flags.RejectedCount);
            Assert.Equal(0, flags.ClassifierMask);
        }

        [Fact]
        public void OutlierClassifier_RelativeFrame_EmitsNoSectionSummary()
        {
            // P2-3: ineligible-section early returns (RELATIVE /
            // OrbitalCheckpoint / null frames) MUST NOT emit the per-section
            // Info summary because no classifier actually ran. A misleading
            // "rejectedCount=0" line would suggest the section was inspected
            // when it wasn't. Production never reaches this path —
            // SmoothingPipeline.ShouldFitSection gates these out before
            // Classify is called.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
                frames.Add(MakePoint(100 + i, 100 + i * 5, 200 + i * 5, 50 + i));
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, frames);
            var rec = MakeRecording("rec-rel-nolog", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.DoesNotContain(logLines, l => l.Contains("[INFO][Pipeline-Outlier]")
                && l.Contains("Per-section rejection summary")
                && l.Contains("recordingId=rec-rel-nolog"));
        }

        // ----- non-monotonic UT -----

        [Fact]
        public void OutlierClassifier_NonMonotonicUT_SkipsAccelTest()
        {
            // dt <= 0 between samples 1 and 2 → skip delta-based tests for
            // sample 2 (no rejection); the spline pre-fit gates monotonicity
            // separately.
            var frames = new List<TrajectoryPoint>
            {
                MakePoint(100, 0, 0, 80000, new Vector3(10, 0, 0)),
                MakePoint(105, 0.001, 0.001, 80100, new Vector3(10, 0, 0)),
                MakePoint(105, 0.002, 0.002, 80200, new Vector3(10000, 0, 0)), // dt=0
                MakePoint(106, 0.003, 0.003, 80300, new Vector3(10, 0, 0)),
                MakePoint(107, 0.004, 0.004, 80400, new Vector3(10, 0, 0)),
            };
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-nonmono", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.False(flags.IsRejected(2));
        }

        [Fact]
        public void OutlierClassifier_PerSectionSummary_Always_Emitted()
        {
            // HR-9: even a clean section emits the per-section summary so the
            // path is visibly run.
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 4; i++)
                frames.Add(MakePoint(100 + i, 0.001 * i, 0.001 * i, 80000 + i * 10,
                    new Vector3(i * 10, 0, 0)));
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-summary", sec);
            CelestialBody capturedKerbin = fakeKerbin;
            OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Kerbin" ? capturedKerbin : null);
            Assert.Contains(logLines, l => l.Contains("[INFO][Pipeline-Outlier]")
                && l.Contains("Per-section rejection summary")
                && l.Contains("recordingId=rec-summary")
                && l.Contains("rejectedCount=0"));
        }

        // ----- bubble radius: the body's rotation (todo STEAM-JOOL2-LOW-SUSPECTS item b) -----

        private static CelestialBody MakeRotatingSun()
        {
            CelestialBody sun = TestBodyRegistry.CreateBody("Sun", radius: 261600000.0, gravParameter: 1.1723328e18);
            typeof(CelestialBody).GetField("rotates")?.SetValue(sun, true);
            typeof(CelestialBody).GetField("rotationPeriod")?.SetValue(sun, 432000.0);
            return sun;
        }

        [Fact]
        public void OutlierClassifier_BubbleRadius_FarCoastInRotatingBodyFrame_NotRejected()
        {
            // Save 46, c5afbc35 section 2 (14 samples, 3 s apart): a probe coasting in the
            // Sun's SOI 67 million km out. Its Sun-fixed longitude drifts by the Sun's own
            // rotation (-0.002494 deg per tick), which the radius-scaled delta reads as
            // 11.4 km per tick against a 9.8 km speed envelope: 12 of 14 samples were rejected.
            Vector3 vel = new Vector3(-2374.426f, 29.1619415f, -528.3206f);
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 14; i++)
                frames.Add(MakePoint(221902616.85927179 + 3.0 * i, 1.0699650925793207,
                    -131.295019225753 - 0.002494 * i, 66966963669.961365 - 551.4 * i, vel, "Sun"));
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-sun-coast", sec);
            CelestialBody sun = MakeRotatingSun();

            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Sun" ? sun : null);

            Assert.Equal(0, flags.RejectedCount);
            Assert.Equal(0, flags.ClassifierMask);
        }

        [Fact]
        public void OutlierClassifier_BubbleRadius_TeleportOnRotatingBody_StillRejected()
        {
            // The rotation allowance is one tick of surface drift, not a blanket pass: a
            // 1 degree latitude jump on the same Sun is 4.6 million km.
            Vector3 vel = new Vector3(-2374.426f, 29.1619415f, -528.3206f);
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 6; i++)
                frames.Add(MakePoint(1000.0 + 3.0 * i, i == 3 ? 2.07 : 1.07,
                    -131.0 - 0.002494 * i, 66966963669.0, vel, "Sun"));
            var sec = MakeSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, frames);
            var rec = MakeRecording("rec-sun-teleport", sec);
            CelestialBody sun = MakeRotatingSun();

            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default,
                name => name == "Sun" ? sun : null);

            Assert.True(flags.IsRejected(3));
            Assert.True((flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.BubbleRadius) != 0);
        }

        [Fact]
        public void BodyRotationAllowance_IsSurfaceSpeedTimesDt()
        {
            double a = OutlierClassifier.ComputeBodyRotationAllowance(
                261600000.0, true, 432000.0, 0.0, 0.0, 3.0);
            Assert.Equal(261600000.0 * 2.0 * Math.PI / 432000.0 * 3.0, a, 6);

            double atLat60 = OutlierClassifier.ComputeBodyRotationAllowance(
                261600000.0, true, 432000.0, 60.0, 60.0, 3.0);
            Assert.Equal(a * 0.5, atLat60, 6);
        }

        [Theory]
        [InlineData(false, 432000.0, 3.0)]
        [InlineData(true, 0.0, 3.0)]
        [InlineData(true, double.NaN, 3.0)]
        [InlineData(true, 432000.0, 0.0)]
        [InlineData(true, 432000.0, -1.0)]
        public void BodyRotationAllowance_NoRotationOrBadInput_IsZero(bool rotates, double period, double dt)
        {
            Assert.Equal(0.0, OutlierClassifier.ComputeBodyRotationAllowance(
                261600000.0, rotates, period, 0.0, 0.0, dt));
        }
    }
}
