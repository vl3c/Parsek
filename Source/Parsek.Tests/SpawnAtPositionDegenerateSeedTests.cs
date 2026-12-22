using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SPAWN-RESEED-FROM-ZERO-VELOCITY: <see cref="VesselSpawner.SpawnAtPosition"/>'s no-override
    /// branch seeded an orbit from the recorded endpoint state vector even when that seed
    /// builds a NaN conic (lane V1-map-dwell-mun-orbit: the b9-upper-b preset's last point
    /// carries a zero velocity, `|vel|=0.00`, and stock removed the spawned vessel as a NaN
    /// orbit, so the spawn died once before a later attempt survived). The spawner now reads
    /// <see cref="OrbitReseed.ClassifyDegenerateStateVectorSeed"/> before it seeds: a
    /// degenerate seed on a surface spawn keeps the existing seed (the canonical surface orbit
    /// substitution covers it), any other degenerate seed is refused so the caller falls back
    /// to the validated snapshot respawn (the vessel's own recorded orbit).
    /// </summary>
    [Collection("Sequential")]
    public class SpawnAtPositionDegenerateSeedTests : IDisposable
    {
        private const double KerbinRadius = 600000.0;

        private readonly List<string> logLines = new List<string>();
        private double clock = 1000.0;

        public SpawnAtPositionDegenerateSeedTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ClockOverrideForTesting = () => clock;
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
        }

        // A body far from the world origin, as in flight (floating origin on the vessel).
        private static readonly Vector3d BodyPos = new Vector3d(-12000.0, -678000.0, 3000.0);

        private static Vector3d WorldPosAtAltitude(double alt)
        {
            return BodyPos + new Vector3d(0.0, KerbinRadius + alt, 0.0);
        }

        // ---------- the seed classification at the spawner ----------

        [Fact]
        public void ClassifySeed_B9UpperBEndpoint_ZeroVelocityIsDegenerate()
        {
            // The V1 repro: the last b9-upper-b point (78 km above Kerbin) with no velocity.
            Assert.Equal(OrbitReseed.DegenerateSeedVelocityZero,
                VesselSpawner.ClassifyNoOverrideSpawnSeed(
                    WorldPosAtAltitude(78000.0), BodyPos, Vector3d.zero));
        }

        [Fact]
        public void ClassifySeed_OrbitalVelocityIsUsable()
        {
            Assert.Null(VesselSpawner.ClassifyNoOverrideSpawnSeed(
                WorldPosAtAltitude(78000.0), BodyPos, new Vector3d(2280.0, 0.0, 0.0)));
        }

        [Fact]
        public void ClassifySeed_RadialVelocityIsDegenerate()
        {
            Assert.Equal(OrbitReseed.DegenerateSeedVelocityRadial,
                VesselSpawner.ClassifyNoOverrideSpawnSeed(
                    WorldPosAtAltitude(78000.0), BodyPos, new Vector3d(0.0, 900.0, 0.0)));
        }

        [Fact]
        public void ClassifySeed_NonFiniteVelocityIsDegenerate()
        {
            Assert.Equal(OrbitReseed.DegenerateSeedVelocityNonFinite,
                VesselSpawner.ClassifyNoOverrideSpawnSeed(
                    WorldPosAtAltitude(78000.0), BodyPos, new Vector3d(double.NaN, 0.0, 0.0)));
        }

        // ---------- the decision ----------

        [Fact]
        public void Decide_UsableSeed_SeedsInEverySituation()
        {
            foreach (string sit in new[] { "ORBITING", "FLYING", "SUB_ORBITAL", "LANDED", "SPLASHED", "PRELAUNCH", null })
            {
                Assert.Equal(VesselSpawner.NoOverrideSpawnSeedDecision.Seed,
                    VesselSpawner.DecideNoOverrideSpawnSeed(sit, null));
            }
        }

        [Theory]
        [InlineData("LANDED")]
        [InlineData("SPLASHED")]
        [InlineData("PRELAUNCH")]
        [InlineData("landed")]
        public void Decide_DegenerateSeedOnASurfaceSpawn_KeepsTheSeed(string sit)
        {
            // A landed endpoint passes a zero velocity on purpose (the walkback fallback); the
            // canonical surface orbit substitution below the seed covers the NaN elements.
            Assert.Equal(VesselSpawner.NoOverrideSpawnSeedDecision.SurfaceSeed,
                VesselSpawner.DecideNoOverrideSpawnSeed(sit, OrbitReseed.DegenerateSeedVelocityZero));
        }

        [Theory]
        [InlineData("ORBITING")]
        [InlineData("FLYING")]
        [InlineData("SUB_ORBITAL")]
        [InlineData("ESCAPING")]
        [InlineData(null)]
        public void Decide_DegenerateSeedOffTheSurface_Refuses(string sit)
        {
            Assert.Equal(VesselSpawner.NoOverrideSpawnSeedDecision.Refuse,
                VesselSpawner.DecideNoOverrideSpawnSeed(sit, OrbitReseed.DegenerateSeedVelocityZero));
            Assert.Equal(VesselSpawner.NoOverrideSpawnSeedDecision.Refuse,
                VesselSpawner.DecideNoOverrideSpawnSeed(sit, OrbitReseed.DegenerateSeedVelocityRadial));
        }

        [Fact]
        public void Decide_B9UpperBRepro_Refuses()
        {
            // Terminal Orbiting with no recorded terminal orbit: the FLYING classification is
            // overridden to ORBITING, and the zero velocity is degenerate.
            string sit = VesselSnapshotOps.OverrideSituationFromTerminalState(
                VesselSnapshotOps.DetermineSituation(78000.0, false, 0.0, 2280.0),
                TerminalState.Orbiting);
            Assert.Equal("ORBITING", sit);
            string reason = VesselSpawner.ClassifyNoOverrideSpawnSeed(
                WorldPosAtAltitude(78000.0), BodyPos, Vector3d.zero);
            Assert.Equal(VesselSpawner.NoOverrideSpawnSeedDecision.Refuse,
                VesselSpawner.DecideNoOverrideSpawnSeed(sit, reason));
        }

        // ---------- the wiring ----------

        [Fact]
        public void SpawnAtPosition_DecidesTheSeedBeforeItReseeds_AndRefusesWithZero()
        {
            string repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(
                repoRoot, "Source", "Parsek", "Controllers", "VesselSpawner.cs")));
            int start = text.IndexOf("public static uint SpawnAtPosition(", StringComparison.Ordinal);
            Assert.True(start >= 0, "SpawnAtPosition not found");
            int reseed = text.IndexOf("OrbitReseed.FromWorldPosAndRecordedVelocity(", start, StringComparison.Ordinal);
            Assert.True(reseed > start, "the no-override reseed not found in SpawnAtPosition");
            string head = text.Substring(start, reseed - start);

            int classify = head.IndexOf("ClassifyNoOverrideSpawnSeed(worldPos, body.position, velocity)", StringComparison.Ordinal);
            int decide = head.IndexOf("DecideNoOverrideSpawnSeed(sit, degenerateSeed)", StringComparison.Ordinal);
            int refuse = head.IndexOf("seedDecision == NoOverrideSpawnSeedDecision.Refuse", StringComparison.Ordinal);
            Assert.True(classify >= 0 && decide > classify && refuse > decide,
                "SpawnAtPosition must classify and decide the seed before it reseeds");
            string refuseBranch = head.Substring(refuse);
            int log = refuseBranch.IndexOf("LogNoOverrideSpawnSeedRefused(", StringComparison.Ordinal);
            int ret = refuseBranch.IndexOf("return 0;", StringComparison.Ordinal);
            Assert.True(log >= 0 && ret > log, "the refused seed must log, then return 0 before the reseed");
        }

        // ---------- the log line ----------

        [Fact]
        public void RefusedLine_NamesTheVesselReasonAndFallback_OncePerRateWindow()
        {
            VesselSpawner.LogNoOverrideSpawnSeedRefused(
                "B9 Upper B", "b9-upper-b", OrbitReseed.DegenerateSeedVelocityZero,
                "ORBITING", "Kerbin", 133.84, 78000.0, 0.0);
            VesselSpawner.LogNoOverrideSpawnSeedRefused(
                "B9 Upper B", "b9-upper-b", OrbitReseed.DegenerateSeedVelocityZero,
                "ORBITING", "Kerbin", 133.9, 78000.0, 0.0);

            List<string> refused = logLines.FindAll(l => l.Contains("degenerate orbit seed refused"));
            Assert.Single(refused);
            string line = refused[0];
            Assert.Contains("[WARN][Spawner]", line);
            Assert.Contains("SpawnAtPosition: degenerate orbit seed refused: vessel=\"B9 Upper B\" rec=b9-upper-b", line);
            Assert.Contains("reason=velocity-zero sit=ORBITING body=Kerbin ut=133.84 alt=78000 |vel|=0.000", line);
            Assert.Contains("no orbit built, falling back to the validated snapshot respawn", line);

            // A changed reason prints at once; the same key prints again after the window.
            VesselSpawner.LogNoOverrideSpawnSeedRefused(
                "B9 Upper B", "b9-upper-b", OrbitReseed.DegenerateSeedVelocityRadial,
                "ORBITING", "Kerbin", 134.0, 78000.0, 900.0);
            clock += 10.0;
            VesselSpawner.LogNoOverrideSpawnSeedRefused(
                "B9 Upper B", "b9-upper-b", OrbitReseed.DegenerateSeedVelocityZero,
                "ORBITING", "Kerbin", 144.0, 78000.0, 0.0);
            Assert.Equal(3, logLines.FindAll(l => l.Contains("degenerate orbit seed refused")).Count);
        }
    }
}
