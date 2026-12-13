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

        [Fact]
        public void GroundPart_LowClearance_KeepsRecordedAltitude_Mun9Shape()
        {
            // The Mun 9 OX-Stat-PD: recorded 3774.15, PQS 3774.02. The old floor lifted it to 3776.02.
            double result = VesselSpawner.ClampAltitudeForLanded(3774.15, 3774.02, 292,
                "OX-Stat-PD Photovoltaic Panel", anchoredGroundPart: true);
            Assert.Equal(3774.15, result);
            Assert.DoesNotContain(logLines, l => l.Contains("below-pqs-floor"));
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Placed ground part spawn #292 (OX-Stat-PD Photovoltaic Panel) keeps its recorded altitude")
                && l.Contains("alt=3774.15") && l.Contains("pqsTerrain=3774.02"));
        }

        [Fact]
        public void GroundPart_ExactlyOnTerrain_Kept()
        {
            Assert.Equal(63.3, VesselSpawner.ClampAltitudeForLanded(63.3, 63.3, 1, "p", anchoredGroundPart: true));
        }

        [Fact]
        public void GroundPart_BelowTerrain_RaisedToTerrainNotFloor()
        {
            double result = VesselSpawner.ClampAltitudeForLanded(60.0, 63.3, 4, "Sensor", anchoredGroundPart: true);
            Assert.Equal(63.3, result);
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Placed ground part spawn #4 (Sensor) raised to the terrain")
                && l.Contains("below-pqs-terrain"));
        }

        [Fact]
        public void GroundPart_NonFiniteTerrain_KeepsRecordedAltitude()
        {
            Assert.Equal(70.0, VesselSpawner.ClampAltitudeForLanded(70.0, double.NaN, 5, "p", anchoredGroundPart: true));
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
