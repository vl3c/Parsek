using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// A densified OrbitalCheckpoint frame is lowered to body-fixed lat / lon / alt with the
    /// body's rotation of the frame's OWN UT, so playback (which raises it back through the
    /// rotation of that UT) puts it on its conic (todo COAST-CHECKPOINT-FRAME-ROTATION-RECORDER;
    /// the owner's Duna rewatch of 2026-12-19 drew a densified capture orbit 94 deg off its conic
    /// because the frames were lowered with Duna's rotation at the recorder stop).
    /// These cells raise a frame back with the same rotation angle they lowered it with, so they
    /// prove the lowering is the inverse of that raise at the frame's own UT, not that the frame
    /// convention matches the game's: the cell that proves the convention against live game
    /// samples is <c>AnchorEpsilonRebuildClockTests.FixtureBubbleBoundaries_StoredFrameKeplerAndSampleAgreeAtTheBoundaryUT</c>
    /// (stored-frame Kepler lowered through the same <c>BoundaryFrame</c> path agrees with the
    /// recorder's own boundary samples of the committed fixtures).
    /// </summary>
    public class OrbitalCheckpointSampleFrameTests
    {
        private const double KerbinRadius = 600000.0;
        private const double KerbinMu = 3.5316e12;
        private const double KerbinRotationPeriod = 21549.425;

        // Ike is tidally locked to Duna, and Duna's rotation period equals Ike's orbital period
        // (stock's config), so a Duna orbit at Ike's period is synchronous.
        private const double DunaRadius = 320000.0;
        private const double DunaMu = 3.0136321e11;
        private const double DunaRotationPeriod = 65517.859375;

        private static BodyRotation Kerbin()
        {
            return new BodyRotation
            {
                BodyName = "Kerbin",
                Radius = KerbinRadius,
                GravParameter = KerbinMu,
                RotationPeriod = KerbinRotationPeriod,
                InitialRotationDeg = 90.0,
                Rotates = true,
            };
        }

        private static BodyRotation Duna()
        {
            return new BodyRotation
            {
                BodyName = "Duna",
                Radius = DunaRadius,
                GravParameter = DunaMu,
                RotationPeriod = DunaRotationPeriod,
                InitialRotationDeg = 90.0,
                Rotates = true,
            };
        }

        private static OrbitSegment Segment(
            string body, double startUT, double endUT, double sma, double ecc, double incDeg,
            double lanDeg, double argPeDeg, double meanAnomalyAtEpochRad)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                inclination = incDeg,
                eccentricity = ecc,
                semiMajorAxis = sma,
                longitudeOfAscendingNode = lanDeg,
                argumentOfPeriapsis = argPeDeg,
                meanAnomalyAtEpoch = meanAnomalyAtEpochRad,
                epoch = startUT,
                bodyName = body,
            };
        }

        private static double AngleDiffDeg(double a, double b)
        {
            return Math.Abs(TrajectoryMath.BoundaryFrame.WrapLongitudeDeg(a - b));
        }

        /// <summary>
        /// The frame raised back the way playback raises it (body-fixed lon + rotationAngle of
        /// the frame's UT) must equal the conic's stored-frame position at that UT.
        /// </summary>
        private static double DistanceFromConic(
            OrbitSegment segment, in BodyRotation body, double ut, double lat, double lon, double alt)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, body.GravParameter, out TwoBodyOrbit orbit));
            Vector3d conic = orbit.GetPositionAtUT(ut);
            Vector3d raised = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
                lat, lon + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut), alt, body.Radius);
            Vector3d d = conic - raised;
            return Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
        }

        [Fact]
        public void EquatorialCircular_LongitudeIsInertialLongitudeMinusRotationAtSampleUT()
        {
            // Independent of the propagator: a circular equatorial prograde orbit from LAN 0,
            // argPe 0 is at inertial longitude = mean anomaly, latitude 0, altitude sma - R.
            BodyRotation kerbin = Kerbin();
            const double startUT = 171496.6;
            const double sma = 1200000.0;
            const double m0Rad = 0.4;
            double period = 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / KerbinMu);
            OrbitSegment seg = Segment("Kerbin", startUT, startUT + 3.0 * period, sma, 0.0, 0.0, 0.0, 0.0, m0Rad);

            double meanMotionDegPerS = 360.0 / period;
            foreach (double dt in new[] { 0.0, 600.0, 0.37 * period, period, 2.6 * period, 3.0 * period })
            {
                double ut = startUT + dt;
                Assert.True(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                    seg, ut, kerbin, out double lat, out double lon, out double alt));

                double inertialLonDeg = m0Rad * 180.0 / Math.PI + meanMotionDegPerS * dt;
                double expectedLon = TrajectoryMath.BoundaryFrame.WrapLongitudeDeg(
                    inertialLonDeg - (kerbin.InitialRotationDeg + 360.0 * ut / KerbinRotationPeriod));
                Assert.True(AngleDiffDeg(lon, expectedLon) < 1e-6,
                    $"ut={ut:R} lon={lon:R} expected={expectedLon:R}");
                Assert.Equal(0.0, lat, 6);
                Assert.Equal(sma - KerbinRadius, alt, 3);
            }
        }

        [Fact]
        public void RotatingBody_EveryFrameRaisedAtItsOwnUT_LiesOnTheConic()
        {
            BodyRotation kerbin = Kerbin();
            const double startUT = 85488091.6;
            OrbitSegment seg = Segment("Kerbin", startUT, startUT + 40000.0,
                2400000.0, 0.45, 28.5, 117.0, 63.0, 2.1);

            for (double ut = startUT; ut <= seg.endUT; ut += 1733.0)
            {
                Assert.True(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                    seg, ut, kerbin, out double lat, out double lon, out double alt));
                double miss = DistanceFromConic(seg, kerbin, ut, lat, lon, alt);
                Assert.True(miss < 1.0, $"ut={ut:R} frame is {miss:F3} m off its conic");
            }
        }

        [Fact]
        public void DunaSpinEqualsIkePeriod_SynchronousOrbitStaysOnOneBodyFixedLongitude()
        {
            // A circular equatorial orbit whose period is Duna's rotation period is Ike's: it is
            // fixed in Duna's rotating frame, so every frame of it must carry one longitude. A
            // frame lowered with the rotation at the recorder stop instead drifts by
            // 360 deg per rotation period between its UT and the stop.
            BodyRotation duna = Duna();
            double sma = Math.Pow(DunaMu * Math.Pow(DunaRotationPeriod / (2.0 * Math.PI), 2.0), 1.0 / 3.0);
            const double startUT = 111893999.2;
            const double endUT = 111911166.8;
            OrbitSegment seg = Segment("Duna", startUT, endUT, sma, 0.0, 0.0, 0.0, 0.0, 1.0);

            Assert.True(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                seg, startUT, duna, out _, out double firstLon, out double firstAlt));
            for (double ut = startUT; ut <= endUT; ut += 1000.0)
            {
                Assert.True(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                    seg, ut, duna, out double lat, out double lon, out double alt));
                Assert.True(AngleDiffDeg(lon, firstLon) < 1e-6,
                    $"ut={ut:R} lon={lon:R} drifted from {firstLon:R}");
                Assert.Equal(0.0, lat, 6);
                Assert.Equal(firstAlt, alt, 3);
            }
        }

        [Fact]
        public void DunaSpinEqualsIkePeriod_CaptureOrbitFramesLieOnTheirConic()
        {
            // The owner's section[56]: a 17,168 s elliptic capture orbit at Duna that ends at the
            // recorder stop. Lowered with the stop's rotation, its first frame was turned
            // 94 deg about the spin axis (about 640 km at 436 km radius).
            BodyRotation duna = Duna();
            const double startUT = 111893999.2;
            const double endUT = 111911166.8;
            OrbitSegment seg = Segment("Duna", startUT, endUT, 1900000.0, 0.78, 6.0, 210.0, 15.0, 0.0);

            foreach (double ut in new[] { startUT, startUT + 1.0, startUT + 5000.0, startUT + 11111.1, endUT })
            {
                Assert.True(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                    seg, ut, duna, out double lat, out double lon, out double alt));
                double miss = DistanceFromConic(seg, duna, ut, lat, lon, alt);
                Assert.True(miss < 1.0, $"ut={ut:R} frame is {miss:F3} m off its conic");
            }
        }

        [Fact]
        public void TidallyLockedMun_FramesLieOnTheirConic()
        {
            // A tidally locked body: stock's CBUpdate overwrites its rotationPeriod with its own
            // orbital period (decompiled 1.12.5), here the Mun's around Kerbin. The lowering needs
            // nothing special for it; this pins that a period read that way is used as is.
            const double munSmaAroundKerbin = 12000000.0;
            double munOrbitalPeriod = 2.0 * Math.PI * Math.Sqrt(
                Math.Pow(munSmaAroundKerbin, 3.0) / KerbinMu);
            var mun = new BodyRotation
            {
                BodyName = "Mun",
                Radius = 200000.0,
                GravParameter = 6.5138398e10,
                RotationPeriod = munOrbitalPeriod,
                InitialRotationDeg = 230.0,
                Rotates = true,
            };
            const double startUT = 2400000.0;
            OrbitSegment seg = Segment("Mun", startUT, startUT + 9000.0, 700000.0, 0.5, 20.0, 75.0, 120.0, 2.0);

            foreach (double ut in new[] { startUT, startUT + 777.0, startUT + 4500.0, startUT + 9000.0 })
            {
                Assert.True(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                    seg, ut, mun, out double lat, out double lon, out double alt));
                double miss = DistanceFromConic(seg, mun, ut, lat, lon, alt);
                Assert.True(miss < 1.0, $"ut={ut:R} frame is {miss:F3} m off its conic");
            }
        }

        [Fact]
        public void NonRotatingBody_UsesItsFixedRotationAngle()
        {
            BodyRotation still = Kerbin();
            still.Rotates = false;
            still.FixedRotationAngleDeg = 33.0;
            const double startUT = 5000.0;
            OrbitSegment seg = Segment("Kerbin", startUT, startUT + 5000.0, 1200000.0, 0.1, 10.0, 40.0, 50.0, 0.3);

            foreach (double ut in new[] { startUT, startUT + 2500.0, startUT + 5000.0 })
            {
                Assert.True(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                    seg, ut, still, out double lat, out double lon, out double alt));
                Assert.True(DistanceFromConic(seg, still, ut, lat, lon, alt) < 1.0);
            }
        }

        [Fact]
        public void UnusableBodyOrSegment_Refused()
        {
            BodyRotation bad = Kerbin();
            bad.RotationPeriod = 0.0;
            OrbitSegment seg = Segment("Kerbin", 0.0, 1000.0, 1200000.0, 0.0, 0.0, 0.0, 0.0, 0.0);
            Assert.False(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                seg, 10.0, bad, out double lat, out double lon, out double alt));
            Assert.True(double.IsNaN(lat) && double.IsNaN(lon) && double.IsNaN(alt));

            OrbitSegment degenerate = seg;
            degenerate.semiMajorAxis = 0.0;
            Assert.False(OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                degenerate, 10.0, Kerbin(), out _, out _, out _));
        }

        [Fact]
        public void DensifySection_WithTheSameInstantLowering_PutsEveryAddedFrameOnItsConic()
        {
            BodyRotation duna = Duna();
            const double startUT = 111893999.2;
            const double endUT = 111911166.8;
            OrbitSegment seg = Segment("Duna", startUT, endUT, 1900000.0, 0.78, 6.0, 210.0, 15.0, 0.0);
            var section = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = startUT,
                endUT = endUT,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment> { seg },
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            };

            TryResolveOrbitalCheckpointBody resolve = (string name, out double radius, out double mu) =>
            {
                radius = DunaRadius;
                mu = DunaMu;
                return name == "Duna";
            };
            TryBuildOrbitalCheckpointPoint build = (OrbitSegment s, double ut, double radius, double mu, out TrajectoryPoint p) =>
            {
                p = default(TrajectoryPoint);
                if (!OrbitalCheckpointDensifier.TryLowerCheckpointSampleToBodyFixed(
                        s, ut, duna, out double lat, out double lon, out double alt))
                    return false;
                p = new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = s.bodyName };
                return true;
            };

            OrbitalCheckpointDensifyResult result = OrbitalCheckpointDensifier.DensifySection(ref section, resolve, build);

            Assert.Equal("densified", result.Reason);
            Assert.True(section.frames.Count > 10, "frames=" + section.frames.Count);
            for (int i = 0; i < section.frames.Count; i++)
            {
                TrajectoryPoint f = section.frames[i];
                double miss = DistanceFromConic(seg, duna, f.ut, f.latitude, f.longitude, f.altitude);
                Assert.True(miss < 1.0, $"frame[{i}] ut={f.ut:R} is {miss:F3} m off its conic");
            }
        }
    }
}
