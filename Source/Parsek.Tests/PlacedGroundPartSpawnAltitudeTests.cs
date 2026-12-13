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
        [InlineData(60.0, 63.3, 0.0)]      // recorded below its own terrain height: no clearance
        [InlineData(80.0, 63.3, 0.5)]      // odd large clearance cut to the max
        [InlineData(70.0, double.NaN, 0.15)] // no stored terrain height: the default
        public void ResolvePlacedGroundPartClearance_FromTheRecording(double alt, double terrain, double expected)
        {
            Assert.Equal(expected, VesselSpawner.ResolvePlacedGroundPartClearance(alt, terrain), 6);
        }

        [Fact]
        public void ColliderHit_SeatsAtClearanceAboveTheCollider_Mun9Shape()
        {
            // The Mun 9 OX-Stat-PD: recorded 3774.15 over a stored terrain of 3774.0. The ground
            // collider under it reads 3774.40 on this load: the part is seated on it, 0.15 m up.
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(3774.15, 0.15, 3774.40, 3774.02,
                292, "OX-Stat-PD Photovoltaic Panel", "test");
            Assert.Equal(3774.55, result, 6);
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Placed ground part spawn #292 (OX-Stat-PD Photovoltaic Panel) seated on the ground collider")
                && l.Contains("collider=3774.40") && l.Contains("-> 3774.55"));
            Assert.DoesNotContain(logLines, l => l.Contains("below-pqs-floor"));
        }

        [Fact]
        public void ColliderHit_BelowRecorded_SeatsDownOntoTheGround()
        {
            // The ground on this load is lower than when recorded: the part goes down onto it,
            // so it does not hang over a dip.
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(100.0, 0.1, 99.2, 99.5, 3, "p", "test");
            Assert.Equal(99.3, result, 6);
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
            double result = VesselSpawner.ResolvePlacedGroundPartAltitude(500.0, clearance, 63.0, 63.3, 8, "p", "test");
            Assert.True(result - 63.0 <= VesselSpawner.PlacedGroundPartMaxClearanceMeters + 1e-9);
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
