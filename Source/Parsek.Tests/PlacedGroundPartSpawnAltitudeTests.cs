using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A placed ground part (deployed science, a deployed ground part) spawns at its recorded
    /// altitude: stock never drops such a part once it loads, so the 2 m landed safety floor
    /// left it hanging in the air (todo PLACED-PART-SPAWN-FLOATS, the 2026-12-13 Mun 9 rewatch:
    /// four parts recorded 0.06 to 0.16 m above the terrain spawned 1.8 to 1.9 m up).
    /// </summary>
    [Collection("Sequential")]
    public class PlacedGroundPartSpawnAltitudeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public PlacedGroundPartSpawnAltitudeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode SnapshotOfType(string type)
        {
            var node = new ConfigNode("VESSEL");
            if (type != null)
                node.AddValue("type", type);
            return node;
        }

        [Theory]
        [InlineData("DeployedSciencePart", true)]
        [InlineData("DeployedScienceController", true)]
        [InlineData("DeployedGroundPart", true)]
        [InlineData(" deployedsciencepart ", true)]
        [InlineData("DroppedPart", false)]
        [InlineData("Ship", false)]
        [InlineData("Lander", false)]
        [InlineData("EVA", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsAnchoredGroundPartSnapshot_ReadsTheVesselType(string type, bool expected)
        {
            Assert.Equal(expected, VesselSpawner.IsAnchoredGroundPartSnapshot(SnapshotOfType(type)));
        }

        [Fact]
        public void IsAnchoredGroundPartSnapshot_NullSnapshot_False()
        {
            Assert.False(VesselSpawner.IsAnchoredGroundPartSnapshot(null));
        }

        [Theory]
        [InlineData(3774.15, 3774.0, 0.15)]
        [InlineData(63.45, 63.3, 0.15)]
        [InlineData(63.8, 63.3, 0.5)]      // at the max: kept
        [InlineData(60.0, 63.3, 0.15)]     // below its own terrain height: untrusted, the default
        [InlineData(80.0, 63.3, 0.15)]     // a PQS height or a height above ground stored: the default
        [InlineData(3774.15, 0.1, 0.15)]   // heightFromTerrain stored in place of an altitude
        [InlineData(70.0, double.NaN, 0.15)] // no stored terrain height: the default
        public void ResolvePlacedGroundPartClearance_FromTheRecording(double alt, double terrain, double expected)
        {
            Assert.Equal(expected, VesselSpawner.ResolvePlacedGroundPartClearance(alt, terrain), 6);
        }

        [Fact]
        public void ColliderHit_GroundDiffersFromTheRecordedRest_RootOnTheHit_Mun9Shape()
        {
            // The Mun 9 OX-Stat-PD: recorded 3774.15. The ground collider under it reads 3774.40
            // on this load, 0.25 m above the recorded rest: the root goes on the hit, and the
            // PQS-based clearance (0.15) is not added on top of it.
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(3774.15, 0.15, 3774.40, 3774.02,
                292, "OX-Stat-PD Photovoltaic Panel", "test", null, 3774.15);
            Assert.Equal(3774.40, result, 6);
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Placed ground part spawn #292 (OX-Stat-PD Photovoltaic Panel) seated on the ground collider")
                && l.Contains("collider=3774.40") && l.Contains("clearance=0.00 source=on-collider -> 3774.40"));
            Assert.DoesNotContain(logLines, l => l.Contains("below-pqs-floor"));
        }

        [Fact]
        public void ColliderHit_BelowRecorded_SeatsDownOntoTheGround()
        {
            // The ground on this load is lower than when recorded: the part goes down onto it,
            // so it does not hang over a dip.
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(100.0, 0.1, 99.2, 99.5, 3, "p", "test",
                null, 100.0);
            Assert.Equal(99.2, result, 6);
        }

        // catches: the PQS-to-collider gap stored as a clearance added again on top of the
        // collider (Duna 2026-12-19: ten parts spawned 0.15 to 0.50 m above stock's rest and
        // stayed there, the rewatch holding every unpack). Numbers from that play test's log
        // and its save: recorded rest, stored PQS terrain, collider found in the rewatch.
        [Theory]
        // part            recordedRest  storedPqs   collider  stock rest (save)
        [InlineData(3361.0366, 3360.5606, 3361.06, 3361.037)] // Seismometer, was 3361.54
        [InlineData(3361.2448, 3360.5924, 3361.25, 3361.245)] // Go-ob ED Monitor, was 3361.40
        [InlineData(3361.176, 3360.736, 3361.21, 3361.176)]   // OX-Stat-PD a301, was 3361.65
        [InlineData(3360.802, 3360.322, 3360.82, 3360.802)]   // OX-Stat-PD 5412, was 3361.30
        public void ColliderHit_DunaPlayTest_SpawnsWhereStockRestsIt(double recordedRest, double storedPqs,
            double collider, double stockRest)
        {
            double clearance = VesselSpawner.ResolvePlacedGroundPartClearance(recordedRest, storedPqs);
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(recordedRest, clearance, collider,
                storedPqs, -1, "part", "test", null, recordedRest);
            Assert.InRange(result - stockRest, -0.005, 0.005);
            Assert.Contains(logLines, l => l.Contains("source=recorded-rest"));
        }

        [Theory]
        [InlineData(10.00, 10.00, 0.0, "recorded-rest")]
        [InlineData(9.96, 10.00, -0.04, "recorded-rest")]  // stock's rest a few cm under the hit
        [InlineData(10.09, 10.00, 0.09, "recorded-rest")]  // a root a little above its base
        [InlineData(9.90, 10.00, 0.0, "on-collider")]      // the ground rose on this load
        [InlineData(10.30, 10.00, 0.0, "on-collider")]     // the ground fell on this load
        [InlineData(double.NaN, 10.00, 0.0, "on-collider")] // no recorded rest
        [InlineData(double.PositiveInfinity, 10.00, 0.0, "on-collider")]
        public void ColliderOffset_KeepsTheRecordedRestOnlyWhenItAgreesWithTheGround(double recordedRest,
            double collider, double expected, string expectedSource)
        {
            string source;
            double offset = VesselSpawner.ResolvePlacedGroundPartColliderOffset(recordedRest, collider, out source);
            Assert.Equal(expected, offset, 6);
            Assert.Equal(expectedSource, source);
        }

        [Fact]
        public void NoCollider_AtOrAbovePqs_KeepsRecordedAltitude()
        {
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(3774.15, 0.15, double.NaN, 3774.02,
                5, "Sensor", "test");
            Assert.Equal(3774.15, result);
            Assert.Contains(logLines, l => l.Contains("Placed ground part spawn #5 (Sensor) keeps its recorded altitude"));
        }

        [Fact]
        public void NoCollider_BelowPqs_RaisedToClearanceAboveTerrainNotFloor()
        {
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(60.0, 0.15, double.NaN, 63.3, 4, "Sensor", "test");
            Assert.Equal(63.45, result, 6);
            Assert.Contains(logLines, l => l.Contains("Placed ground part spawn #4 (Sensor) raised above the terrain")
                && l.Contains("below-pqs-terrain"));
        }

        [Fact]
        public void NoCollider_NonFinitePqs_KeepsRecordedAltitude()
        {
            Assert.Equal(70.0, VesselSpawner.ResolvePlacedGroundPartAltitude(70.0, 0.15, double.NaN, double.NaN, 6, "p", "test"));
        }

        [Fact]
        public void SeatedAltitude_NeverMoreThanMaxClearanceAboveTheGround()
        {
            double clearance = VesselSpawner.ResolvePlacedGroundPartClearance(500.0, 63.3);
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(500.0, clearance, 63.0, 63.3, 8, "p", "test",
                null, 500.0);
            Assert.True(result - 63.0 <= VesselSpawner.PlacedGroundPartRestAboveColliderMeters + 1e-9);
        }

        [Fact]
        public void ColliderInfo_IsAppendedToTheSeatedLine()
        {
            VesselSpawner.ResolvePlacedGroundPartAltitude(63.45, 0.15, 63.3, 63.3, 9, "Sensor", "test",
                "hit=Mun_Terrain dist=3.15");
            Assert.Contains(logLines, l => l.Contains("seated on the ground collider")
                && l.Contains("site=test hit=Mun_Terrain dist=3.15"));
        }

        [Fact]
        public void ClearanceSource_IsTheRecordedRestingAltitude_SoASecondSeatMeasuresTheSame()
        {
            // A de-overlap nudge seats again from the already seated altitude; the clearance
            // must still come from where the part rested when recorded.
            var rec = new Recording
            {
                TerminalPosition = new SurfacePosition { body = "Mun", latitude = 1, longitude = 2, altitude = 3774.15 },
                TerrainHeightAtEnd = 3774.0,
            };
            double fromSeated = VesselSpawner.PlacedGroundPartClearanceSourceAltitude(rec, 3774.85);
            Assert.Equal(3774.15, fromSeated);
            Assert.Equal(0.15, VesselSpawner.ResolvePlacedGroundPartClearance(fromSeated, rec.TerrainHeightAtEnd), 6);
        }

        [Fact]
        public void ClearanceSource_NoTerminalPosition_UsesTheCandidate()
        {
            Assert.Equal(70.0, VesselSpawner.PlacedGroundPartClearanceSourceAltitude(new Recording(), 70.0));
            Assert.Equal(70.0, VesselSpawner.PlacedGroundPartClearanceSourceAltitude(null, 70.0));
        }

        [Fact]
        public void RayStart_IsCloseAboveTheCandidate_SoARoofIsNotTakenForTheGround()
        {
            Assert.True(VesselSpawner.PlacedGroundPartRayStartAboveMeters > 0.5
                && VesselSpawner.PlacedGroundPartRayStartAboveMeters <= 5.0);
        }

        [Fact]
        public void OrdinaryVessel_LowClearance_StillLiftedToSafetyFloor()
        {
            // Mirror direction: a vessel that falls keeps the 2 m floor (#282).
            double result = VesselSpawner.ClampAltitudeForLanded(3774.15, 3774.02, 7, "Mun 9 Lander");
            Assert.Equal(3774.02 + VesselSpawner.UndergroundSafetyFloorMeters, result, 9);
            Assert.Contains(logLines, l => l.Contains("below-pqs-floor"));
        }
    }
}
