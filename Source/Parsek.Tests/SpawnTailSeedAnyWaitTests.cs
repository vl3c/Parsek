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
            LiveVesselSnapshot.BodyResolverForTesting = null;
            OrbitSeedResolver.ResetForTesting();
            GhostMapPresence.ResetForTesting();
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

        // The host of lane WSH-7. catches: a save in which the map would read the stored end orbit, so the lane
        // is green without drawing an orbit made from the last samples. The map's seed passes the same gates and
        // resolves the same pair; it builds a stock Orbit, which needs the game, so the spawn's is asked here.
        [Fact]
        public void TailSeedOfTheWaitingStation_IsAccepted_AndIsTheOrbitItFlew()
        {
            Recording rec = WaitingStation();
            CelestialBody kerbin = Kerbin();

            Assert.True(OrbitSeedResolver.TryDeriveTailOrbitSeed(
                rec, kerbin, rec.EndUT + 0.5, TailSeedUse.Spawn, out TailDerivedOrbitSeed seed), seed.DeclineReason);
            Assert.InRange(seed.TailUT - rec.TerminalOrbitEpoch, 0.019, 0.021);
            Assert.InRange(Math.Abs(seed.Segment.semiMajorAxis - rec.TerminalOrbitSemiMajorAxis), 0.0, 500.0);
        }

        // Two parts make the map draw a waiting ship on the orbit made from its last samples: an orbit stored inside
        // the flight (a flight begun by switching to the ship stores its first moment that way) and a last sample
        // newer than the stored end orbit. The first row has the owner's lab as recorded; the second is the
        // committed save WSH-7 flies. catches: a save or a resolver that no longer meets that map source, and a
        // recorded stretch kept as the window of an orbit that has no end, which hides line and icon at once.
        [Theory]
        [InlineData("lab", true, true, "EndpointTail")]
        [InlineData("lab", false, true, "TerminalOrbit")]
        [InlineData("lab", true, false, "TerminalOrbit")]
        [InlineData("dkn-dock-rewound", true, true, "EndpointTail")]
        [InlineData("dkn-dock-rewound", false, true, "TerminalOrbit")]
        [InlineData("dkn-dock-rewound", true, false, "TerminalOrbit")]
        public void MapOrbitOfAWaitingShip_ComesFromTheLastSamples_AndHasNoWindow(
            string ship, bool orbitInsideTheFlight, bool sampleNewerThanEndOrbit, string expected)
        {
            Recording rec = ship == "lab" ? OwnersLab() : WaitingStation();
            if (!orbitInsideTheFlight)
            {
                rec.OrbitSegments.Clear();
                rec.TrackSections.RemoveAt(0);
            }
            if (!sampleNewerThanEndOrbit)
                rec.TerminalOrbitEpoch = rec.EndUT;
            CelestialBody kerbin = Kerbin();
            GhostMapPresence.FindBodyByNameForTesting = name => name == "Kerbin" ? kerbin : null;
            OrbitSeedResolver.TailSeedResolverForTesting = MapSeedWithoutAStockOrbit;

            double ut = rec.EndUT + 14.45;
            string skip = null;
            GhostMapPresence.TrackingStationGhostSource source = GhostMapPresence.ResolveTerminalOrbitMapPresenceSource(
                rec, ut, rec.StartUT, terminalMapPresenceRegion: true, acceptTerminalOrbitForLoopSynthesis: false,
                null, ref skip, out OrbitSegment segment, out string detail);

            Assert.True(expected == source.ToString(), source + " " + skip + " " + detail);
            Assert.InRange(Math.Abs(segment.semiMajorAxis - rec.TerminalOrbitSemiMajorAxis), 0.0, 500.0);
            // Without its window the orbit is drawn whole; with it the clock is already past the end.
            Assert.Equal(expected == "EndpointTail",
                GhostMapPresence.CoastsPastEndOnEndpointTail(source, 0.0, segment.endUT, ut));
        }

        // The map's seed passes the same gates and resolves the same pair as the spawn's, then builds a stock Orbit,
        // which needs the game; the spawn's elements stand in for it, over the map's stretch.
        private static bool MapSeedWithoutAStockOrbit(IPlaybackTrajectory traj, CelestialBody body, double ut,
            TailSeedUse use, out TailDerivedOrbitSeed seed)
        {
            OrbitSeedResolver.TailSeedResolverForTesting = null;
            bool accepted = OrbitSeedResolver.TryDeriveTailOrbitSeed(traj, body, ut, TailSeedUse.Spawn, out seed);
            OrbitSeedResolver.TailSeedResolverForTesting = MapSeedWithoutAStockOrbit;
            seed.Segment.startUT = traj.StartUT;
            seed.Segment.endUT = traj.EndUT;
            return accepted;
        }

        private static Recording WaitingStation()
        {
            foreach (RecordingTree tree in StructureListBdockFixtureTests.LoadFixtureTrees("dkn-dock-rewound", -1))
                if (tree.Recordings.TryGetValue("b8f3ad341e6b4215883cdc4fdaa356ae", out Recording found))
                    return found;
            return null;
        }

        /// <summary>The numbers of the lab the owner could not find in orbit after a rewind (2026-12-30).</summary>
        private static Recording OwnersLab()
        {
            const double start = 286933799.23275042, coastEnd = 286933799.27275038, end = 286933811.15273905;
            OrbitSegment first = Orbit("Kerbin", 750140.75342052954, 0.00014218892397509011,
                0.29767745438238657, 217.60763149633104, 264.2851742384255, 0.20565643015935847);
            first.epoch = 286933786.51276255;
            first.startUT = start;
            first.endUT = coastEnd;
            var frames = new List<TrajectoryPoint>
            {
                LabFrame(coastEnd, -0.29441136713535709, -7.7131968107767523, 150037.21589673532,
                    new Vector3(2139.87524f, 1.84366345f, -360.748566f)),
                LabFrame(286933809.69274044, -0.29299966563001045, -6.1598962830289405, 150038.03527474997,
                    new Vector3(2142.94434f, 1.94076467f, -342.040131f)),
                LabFrame(end, -0.29278054632068867, -5.9422556650862273, 150038.15753967175,
                    new Vector3(2144.36963f, 1.98765481f, -332.9862f)),
            };
            var rec = new Recording
            {
                RecordingId = "lab",
                VesselName = "Lab",
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = TerminalState.Orbiting,
                EndpointPhase = RecordingEndpointPhase.TrajectoryPoint,
                EndpointBodyName = "Kerbin",
                TerminalOrbitInclination = 0.29767745437763021,
                TerminalOrbitEccentricity = 0.00014218900003013996,
                TerminalOrbitSemiMajorAxis = 750140.75350425311,
                TerminalOrbitLAN = 217.60763149461411,
                TerminalOrbitArgumentOfPeriapsis = 264.28516770349893,
                TerminalOrbitMeanAnomalyAtEpoch = 0.27686953860153046,
                TerminalOrbitEpoch = 286933811.13273907,
                TerminalOrbitBody = "Kerbin",
            };
            rec.Points.AddRange(frames);
            rec.OrbitSegments.Add(first);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = start,
                endUT = coastEnd,
                checkpoints = new List<OrbitSegment> { first },
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = coastEnd,
                endUT = end,
                frames = frames,
            });
            return rec;
        }

        private static TrajectoryPoint LabFrame(double ut, double lat, double lon, double alt, Vector3 velocity)
            => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, velocity = velocity,
                rotation = Quaternion.identity, bodyName = "Kerbin",
            };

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

        // ---------- a wait long enough to reach a moon ----------

        /// <summary>
        /// The spawn asks for the seed twice: with the planet, to find the sphere the ship is in by
        /// now, then with that sphere's body (ClosedTerminalOrbitCarryTests' debris conic, in Mun's
        /// sphere 32,500 s after its end). With the older stored orbit in the second answer the two
        /// disagree and the ship is marked as one that cannot spawn.
        /// </summary>
        [Fact]
        public void SpawnSeed_AskedForWithTheMoonTheShipHasReached_IsStillTheFlownOrbitRoundThePlanet()
        {
            CelestialBody kerbin = Kerbin();
            CelestialBody mun = Mun();
            OrbitSegment flown = Orbit("Kerbin", 6407480.3, 0.8908, 3.0, 80.0, 40.0, 0.018319);
            Recording rec = Recorded(flown, kerbin, gap: 1.0, yawDeg: 57.0);
            StoreTerminalOrbit(rec, Orbit("Kerbin", 700000.0, 0.01, 3.0, 80.0, 40.0, 1.1), epoch: TailUT - 300.0);

            OrbitSegment[] seeds = SeedsFor(rec, kerbin, mun, wait: 32500.0, out string[] sources);

            Assert.Equal(VesselSpawner.TerminalOrbitSeedTrajectoryTail, sources[0]);
            Assert.Equal(VesselSpawner.TerminalOrbitSeedTrajectoryTail, sources[1]);
            Assert.Equal("Kerbin", seeds[1].bodyName);
            Assert.Equal(seeds[0], seeds[1]);
            Assert.InRange(MissMeters(flown, seeds[1], KerbinMu, TailUT), 0.0, 1e-3);
            Assert.Contains(logLines, l => l.Contains("Spawn tail body: rec=late endBody=Kerbin spawnBody=Mun found=True"));
        }

        [Fact]
        public void SpawnSeed_AskedForWithTheMoon_NeverComesFromAnEarlierPassOfThatMoon()
        {
            CelestialBody kerbin = Kerbin();
            CelestialBody mun = Mun();
            OrbitSegment flown = Orbit("Kerbin", 6407480.3, 0.8908, 3.0, 80.0, 40.0, 0.018319);
            Recording rec = Recorded(flown, kerbin, gap: 1.0, yawDeg: 57.0);
            StoreTerminalOrbit(rec, Orbit("Kerbin", 700000.0, 0.01, 3.0, 80.0, 40.0, 1.1), epoch: TailUT - 300.0);
            OrbitSegment pass = Orbit("Mun", 300000.0, 0.1, 5.0, 10.0, 20.0, 0.5);
            rec.TrackSections.Insert(0, new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute,
                startUT = TailUT - 9001.0, endUT = TailUT - 9000.0,
                frames = new List<TrajectoryPoint>
                {
                    Frame(pass, mun, TailUT - 9001.0, 57.0, surfaceRelative: false),
                    Frame(pass, mun, TailUT - 9000.0, 57.0, surfaceRelative: false),
                },
            });

            OrbitSegment[] seeds = SeedsFor(rec, kerbin, mun, wait: 32500.0, out _);

            Assert.Equal("Kerbin", seeds[1].bodyName);
            Assert.Equal(seeds[0], seeds[1]);
        }

        // ---------- an Orbiting recording with no terminal orbit ----------

        private static void KnowKerbin(CelestialBody kerbin)
        {
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody found) =>
            {
                found = name == "Kerbin" ? kerbin : null;
                return !object.ReferenceEquals(found, null);
            };
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(5000000.0)]
        public void NoTerminalOrbit_SpawnsOnTheOrbitOfTheLastCoast(double wait)
        {
            CelestialBody kerbin = Kerbin();
            KnowKerbin(kerbin);
            OrbitSegment truth = Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1);
            Recording rec = Recorded(truth, kerbin, gap: 1.0, yawDeg: 57.0);
            Assert.False(VesselSpawner.HasRecordedTerminalOrbit(rec));

            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));

            Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                rec, kerbin, TailUT + wait, out OrbitSegment seed, out _, out string decline), decline);
            Assert.InRange(MissMeters(truth, seed, KerbinMu, TailUT + 2000.0), 0.0, 25.0);
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("without a terminal orbit spawns on its last coast's orbit: rec=late"));
        }

        [Fact]
        public void NoTerminalOrbit_ABurnAfterTheCoast_KeepsTheLastPoint()
        {
            CelestialBody kerbin = Kerbin();
            KnowKerbin(kerbin);
            Recording rec = Recorded(
                Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1), kerbin, gap: 1.0, yawDeg: 57.0);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive, referenceFrame = ReferenceFrame.Absolute,
                startUT = TailUT, endUT = TailUT + 20.0, frames = new List<TrajectoryPoint>(),
            });

            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
            Assert.Contains(logLines, l => l.Contains("spawns at its last point: rec=late")
                && l.Contains("reason=flown-after-the-coast"));
        }

        [Fact]
        public void NoTerminalOrbit_PointsAfterTheCoast_KeepTheLastPoint()
        {
            CelestialBody kerbin = Kerbin();
            KnowKerbin(kerbin);
            Recording rec = Recorded(
                Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1), kerbin, gap: 1.0, yawDeg: 57.0);
            TrajectoryPoint later = rec.Points[1];
            later.ut = TailUT + 0.5;
            rec.Points.Add(later);
            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
            later.ut = TailUT + 5.0;
            rec.Points.Add(later);
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
        }

        [Fact]
        public void NoTerminalOrbit_ACoastThatGivesNoOrbit_KeepsTheLastPoint()
        {
            CelestialBody kerbin = Kerbin();
            KnowKerbin(kerbin);
            OrbitSegment truth = Orbit("Kerbin", 750000.0, 0.03, 12.0, 80.0, 40.0, 1.1);

            // One frame: neither the frame nor the axes of its velocity can be told.
            Recording single = Recorded(truth, kerbin, gap: 1.0, yawDeg: 57.0);
            single.TrackSections[0].frames.RemoveAt(0);
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(single));
            Assert.Contains(logLines, l => l.Contains("spawns at its last point: rec=late")
                && l.Contains("reason=tail-velocity-single-frame"));

            // No velocities (the b9-upper-b fixture's points) and no sections at all.
            Recording still = Recorded(truth, kerbin, gap: 1.0, yawDeg: 57.0);
            List<TrajectoryPoint> frames = still.TrackSections[0].frames;
            for (int i = 0; i < frames.Count; i++)
            {
                TrajectoryPoint p = frames[i];
                p.velocity = UnityEngine.Vector3.zero;
                frames[i] = p;
            }
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(still));
            still.TrackSections.Clear();
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(still));

            // The other endings never read the coast.
            Recording landed = Recorded(truth, kerbin, gap: 1.0, yawDeg: 57.0);
            landed.TerminalStateValue = TerminalState.Landed;
            Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(landed));
        }

        // ---------- helpers ----------

        private static OrbitSegment[] SeedsFor(Recording rec, CelestialBody planet, CelestialBody moon, double wait,
            out string[] sources)
        {
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody found) =>
            {
                found = name == "Kerbin" ? planet : name == "Mun" ? moon : null;
                return !object.ReferenceEquals(found, null);
            };
            var seeds = new OrbitSegment[2];
            sources = new string[2];
            var asked = new[] { planet, moon };
            for (int i = 0; i < 2; i++)
                Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                    rec, asked[i], TailUT + wait, out seeds[i], out sources[i], out string decline), decline);
            return seeds;
        }

        private static CelestialBody Mun()
            => Body("Mun", 200000.0, 6.5138398e10, 138984.38, 230.0, 0f);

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
