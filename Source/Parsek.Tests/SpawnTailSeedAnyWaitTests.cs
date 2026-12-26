using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// TAIL-SEED-ROTATION-DRIFT-AT-SPAWN: the orbit a real ship spawns on, when it comes from the
    /// recording's last two coast frames, is the one it flew, however long after the end the spawn
    /// fires (a warp, a taken spot, a ghost held for a safe altitude). Each truth is an orbit in
    /// the stored element frame; its frames are lowered to body-fixed positions at their own UTs
    /// and the velocities put in a recording session's world axes, as the recorder writes them.
    /// </summary>
    [Collection("Sequential")]
    public class SpawnTailSeedAnyWaitTests : IDisposable
    {
        private const double KerbinMu = 3.5316e12;
        private const double KerbinPeriod = 21549.425183089825;
        private const double TailUT = 150000.0;

        private readonly List<string> logLines = new List<string>();

        public SpawnTailSeedAnyWaitTests()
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

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(29.0)]
        [InlineData(31.0)]
        [InlineData(3600.0)]
        [InlineData(5000000.0)]
        public void SpawnSeed_IsTheFlownOrbit_HoweverLongTheSpawnWaits(double wait)
        {
            CelestialBody kerbin = Kerbin();
            OrbitSegment truth = Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1);
            Recording rec = Recorded(truth, kerbin, gap: 1.0, yawDeg: 57.0);

            Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                rec, kerbin, TailUT + wait, out OrbitSegment seed, out string source, out string decline), decline);

            Assert.Equal(VesselSpawner.TerminalOrbitSeedTrajectoryTail, source);
            Assert.Equal(TailUT, seed.epoch);
            // One degree of node is 13 km here; the planet turns one in 60 s.
            Assert.InRange(MissMeters(truth, seed, KerbinMu, TailUT), 0.0, 1e-3);
            Assert.InRange(MissMeters(truth, seed, KerbinMu, TailUT + 2000.0), 0.0, 25.0);
            Assert.Contains(logLines, l => l.Contains("Tail-derived terminal orbit: rec=late")
                && l.Contains("waited=" + wait.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "s"));
        }

        [Fact]
        public void SpawnSeed_LowOrbitTailRecordedOverTheTurningGround_IsTheFlownOrbit()
        {
            CelestialBody kerbin = Kerbin();
            OrbitSegment truth = Orbit("Kerbin", 693000.0, 0.001, 0.1, 10.0, 0.0, 2.0);
            Recording rec = Recorded(truth, kerbin, gap: 1.0, yawDeg: -120.0, surfaceRelative: true);

            Assert.True(OrbitSeedResolver.TryDeriveTailOrbitSeed(
                rec, kerbin, TailUT + 900.0, TailSeedUse.Spawn, out TailDerivedOrbitSeed seed), seed.DeclineReason);
            Assert.True(seed.VelocityWasRotatingFrame);
            Assert.InRange(MissMeters(truth, seed.Segment, KerbinMu, TailUT + 900.0), 0.0, 100.0);
        }

        [Fact]
        public void SpawnSeed_RoundABodyThatDoesNotTurn_UsesItsFixedAngle()
        {
            CelestialBody body = Kerbin();
            body.rotates = false;
            body.rotationAngle = 33.0;
            OrbitSegment truth = Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1);
            Recording rec = Recorded(truth, body, gap: 1.0, yawDeg: 57.0);

            Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                rec, body, TailUT + 500.0, out OrbitSegment seed, out _, out string decline), decline);
            Assert.InRange(MissMeters(truth, seed, KerbinMu, TailUT + 500.0), 0.0, 25.0);
        }

        [Fact]
        public void SpawnSeed_RoundTheSun_IsTheFlownOrbit()
        {
            const double sunMu = 1.1723327948324908e18;
            CelestialBody sun = Body("Sun", 261600000.0, sunMu, 432000.0, 0.0, 0f);
            OrbitSegment truth = Orbit("Sun", 4.0e10, 0.35, 1.5, 200.0, 75.0, 1.9);
            Recording rec = Recorded(truth, sun, gap: 1.0, yawDeg: 11.0);

            Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                rec, sun, TailUT + 25.0, out OrbitSegment seed, out _, out string decline), decline);
            // The live rotation put it 580 km further round for every second waited.
            Assert.InRange(MissMeters(truth, seed, sunMu, TailUT + 25.0), 0.0, 1000.0);
        }

        // ---------- the stored orbit the last frame still flies ----------

        [Fact]
        public void StoredOrbitTheTailStillFlies_IsUsedInsteadOfTheTail()
        {
            CelestialBody kerbin = Kerbin();
            OrbitSegment truth = Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1);
            Recording rec = Recorded(truth, kerbin, gap: 1.0, yawDeg: 57.0);
            StoreTerminalOrbit(rec, truth, epoch: TailUT - 0.02);

            Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                rec, kerbin, TailUT + 4000.0, out OrbitSegment seed, out string source, out string decline), decline);
            Assert.Equal(VesselSpawner.TerminalOrbitSeedStoredSegment, source);
            Assert.Equal(rec.TerminalOrbitEpoch, seed.epoch);
            Assert.Contains(logLines, l => l.Contains("Spawn orbit seed choice: rec=late use=stored-segment"));
        }

        [Theory]
        [InlineData(1.0)]     // a last burn of about 1.5 m/s
        [InlineData(100.0)]
        public void StoredOrbitFromBeforeTheLastBurn_LosesToTheTail_AtAnyWait(double burnKilometres)
        {
            CelestialBody kerbin = Kerbin();
            OrbitSegment flown = Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1);
            OrbitSegment before = flown;
            before.semiMajorAxis -= burnKilometres * 1000.0;
            Recording rec = Recorded(flown, kerbin, gap: 1.0, yawDeg: 57.0);
            StoreTerminalOrbit(rec, before, epoch: TailUT - 300.0);

            foreach (double wait in new[] { 5.0, 4000.0 })
            {
                Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                    rec, kerbin, TailUT + wait, out OrbitSegment seed, out string source, out string decline), decline);
                Assert.Equal(VesselSpawner.TerminalOrbitSeedTrajectoryTail, source);
                Assert.InRange(MissMeters(flown, seed, KerbinMu, TailUT + wait), 0.0, 50.0);
            }
        }

        [Fact]
        public void PreferStoredOrbitOverTail_NeedsTheSameBody()
        {
            OrbitSegment orbit = Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1);
            OrbitSegment other = orbit;
            other.bodyName = "Mun";
            Assert.True(VesselSpawner.PreferStoredOrbitOverTail(orbit, orbit, KerbinMu));
            Assert.False(VesselSpawner.PreferStoredOrbitOverTail(other, orbit, KerbinMu));
        }

        // ---------- helpers ----------

        private static CelestialBody Kerbin()
            => Body("Kerbin", 600000.0, KerbinMu, KerbinPeriod, 90.0, 100000f);

        private static CelestialBody Body(string name, double radius, double mu, double period,
            double initialRotation, float inverseRotThreshold)
        {
            CelestialBody body = TestBodyRegistry.CreateBody(name, radius, mu);
            body.rotates = true;
            body.rotationPeriod = period;
            body.initialRotation = initialRotation;
            body.inverseRotThresholdAltitude = inverseRotThreshold;
            return body;
        }

        private static OrbitSegment Orbit(string body, double sma, double ecc, double inc, double lan,
            double argPe, double mna)
        {
            return new OrbitSegment
            {
                bodyName = body, semiMajorAxis = sma, eccentricity = ecc, inclination = inc,
                longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe, meanAnomalyAtEpoch = mna,
                epoch = TailUT, startUT = TailUT, endUT = TailUT,
            };
        }

        private static void StoreTerminalOrbit(Recording rec, OrbitSegment orbit, double epoch)
        {
            double n = Math.Sqrt(KerbinMu / Math.Pow(orbit.semiMajorAxis, 3));
            rec.TerminalOrbitBody = orbit.bodyName;
            rec.TerminalOrbitSemiMajorAxis = orbit.semiMajorAxis;
            rec.TerminalOrbitEccentricity = orbit.eccentricity;
            rec.TerminalOrbitInclination = orbit.inclination;
            rec.TerminalOrbitLAN = orbit.longitudeOfAscendingNode;
            rec.TerminalOrbitArgumentOfPeriapsis = orbit.argumentOfPeriapsis;
            rec.TerminalOrbitMeanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch + n * (epoch - orbit.epoch);
            rec.TerminalOrbitEpoch = epoch;
        }

        private static Recording Recorded(OrbitSegment truth, CelestialBody body, double gap, double yawDeg,
            bool surfaceRelative = false)
        {
            var rec = new Recording { RecordingId = "late", TerminalStateValue = TerminalState.Orbiting };
            var frames = new List<TrajectoryPoint>
            {
                Frame(truth, body, TailUT - gap, yawDeg, surfaceRelative),
                Frame(truth, body, TailUT, yawDeg, surfaceRelative),
            };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute,
                startUT = TailUT - gap, endUT = TailUT, frames = frames,
            });
            rec.Points.AddRange(frames);
            return rec;
        }

        private static TrajectoryPoint Frame(OrbitSegment truth, CelestialBody body, double ut, double yawDeg,
            bool surfaceRelative)
        {
            State(truth, body.gravParameter, ut, out Vector3d pos, out Vector3d vel);
            double angle = body.rotates
                ? body.initialRotation + 360.0 * ut / body.rotationPeriod : body.rotationAngle;
            double r = pos.magnitude;
            Vector3d recorded = vel;
            double yaw = yawDeg * Math.PI / 180.0;
            if (surfaceRelative)
            {
                // Axes that turn with the ground: the vector loses the ground's own speed.
                double omega = 2.0 * Math.PI / body.rotationPeriod;
                recorded = new Vector3d(vel.x + omega * pos.y, vel.y - omega * pos.x, vel.z);
                yaw -= angle * Math.PI / 180.0;
            }
            double c = Math.Cos(yaw), s = Math.Sin(yaw);
            var turned = new Vector3d(c * recorded.x - s * recorded.y, s * recorded.x + c * recorded.y, recorded.z);
            return new TrajectoryPoint
            {
                ut = ut,
                bodyName = truth.bodyName,
                latitude = Math.Asin(pos.z / r) * 180.0 / Math.PI,
                longitude = Wrap(Math.Atan2(pos.y, pos.x) * 180.0 / Math.PI - angle),
                altitude = r - body.Radius,
                rotation = Quaternion.identity,
                // Recorded vectors are world axes: Y up.
                velocity = new Vector3((float)turned.x, (float)turned.z, (float)turned.y),
            };
        }

        private static double Wrap(double deg)
        {
            deg %= 360.0;
            return deg > 180.0 ? deg - 360.0 : deg <= -180.0 ? deg + 360.0 : deg;
        }

        private static void State(OrbitSegment orbit, double mu, double ut, out Vector3d pos, out Vector3d vel)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, mu, out TwoBodyOrbit solved));
            solved.GetStateAtUT(ut, out pos, out vel);
        }

        private static double MissMeters(OrbitSegment truth, OrbitSegment seed, double mu, double ut)
        {
            State(truth, mu, ut, out Vector3d a, out _);
            State(seed, mu, ut, out Vector3d b, out _);
            return (a - b).magnitude;
        }
    }
}
