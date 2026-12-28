using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for TerrainCorrector pure math and ShouldCorrectTerrain decision,
    /// plus serialization round-trip for the TerrainHeightAtEnd field.
    /// </summary>
    [Collection("Sequential")]
    public class TerrainCorrectorTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TerrainCorrectorTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
        }

        // catches: a ghost on a peak above 10 km (stock Bop, any larger planet) left inside the ground or above it.
        [Theory]
        [InlineData(0.0, 10000.0)] // no terrain known
        [InlineData(6764.1, 10000.0)]
        [InlineData(21800.0, 21803.0)] // Bop, with the room a rover's clearance needs
        [InlineData(double.NaN, 10000.0)]
        [InlineData(double.PositiveInfinity, 10000.0)]
        public void TerrainClampCeiling_IsTheBodysOwnHighestGround(double maxTerrain, double ceiling)
            => Assert.Equal(ceiling, DistanceThresholds.GhostFlight.ResolveTerrainClampCeiling(maxTerrain), 6);

        // ComputeCorrectedAltitude removed (#309): terrain-relative correction buried
        // vessels recorded on mesh objects (Island Airfield, launchpad, KSC buildings)
        // because body.TerrainAltitude() is PQS-only and blind to placed colliders.
        // Replaced by "trust recorded altitude + underground safety floor" semantics
        // in VesselSpawner.ClampAltitudeForLanded and ParsekFlight.ApplyLandedGhostClearance.

        #region ShouldCorrectTerrain

        [Fact]
        public void ShouldCorrectTerrain_Landed_ValidHeight_True()
        {
            bool result = TerrainCorrector.ShouldCorrectTerrain(TerminalState.Landed, 90.0);
            Assert.True(result);

            Assert.Contains(logLines, l =>
                l.Contains("[TerrainCorrect]") && l.Contains("returning true"));
        }

        [Fact]
        public void ShouldCorrectTerrain_Splashed_KeepsItsRecordedDepth_False()
        {
            // Owner ruling 2026-11-17: a Splashed end keeps its recorded depth, so the terrain
            // correction never runs on it.
            bool result = TerrainCorrector.ShouldCorrectTerrain(TerminalState.Splashed, -50.0);
            Assert.False(result);

            Assert.Contains(logLines, l =>
                l.Contains("[TerrainCorrect]") && l.Contains("keeps its recorded depth"));
        }

        [Fact]
        public void ShouldCorrectTerrain_Orbiting_False()
        {
            bool result = TerrainCorrector.ShouldCorrectTerrain(TerminalState.Orbiting, 90.0);
            Assert.False(result);

            Assert.Contains(logLines, l =>
                l.Contains("[TerrainCorrect]") && l.Contains("not surface"));
        }

        [Fact]
        public void ShouldCorrectTerrain_NaNHeight_False()
        {
            bool result = TerrainCorrector.ShouldCorrectTerrain(TerminalState.Landed, double.NaN);
            Assert.False(result);

            Assert.Contains(logLines, l =>
                l.Contains("[TerrainCorrect]") && l.Contains("NaN"));
        }

        [Fact]
        public void ShouldCorrectTerrain_NullTerminal_False()
        {
            bool result = TerrainCorrector.ShouldCorrectTerrain(null, 90.0);
            Assert.False(result);

            Assert.Contains(logLines, l =>
                l.Contains("[TerrainCorrect]") && l.Contains("no terminal state"));
        }

        [Fact]
        public void ShouldCorrectTerrain_Destroyed_False()
        {
            bool result = TerrainCorrector.ShouldCorrectTerrain(TerminalState.Destroyed, 90.0);
            Assert.False(result);
        }

        [Fact]
        public void ShouldCorrectTerrain_SubOrbital_False()
        {
            bool result = TerrainCorrector.ShouldCorrectTerrain(TerminalState.SubOrbital, 90.0);
            Assert.False(result);
        }

        #endregion

        #region ClampAltitude

        [Fact]
        public void ClampAltitude_AboveTerrain_NoChange()
        {
            // Ghost at 75m, terrain at 70m — already above terrain + 0.5m
            double result = TerrainCorrector.ClampAltitude(75.0, 70.0);
            Assert.Equal(75.0, result);
        }

        [Fact]
        public void ClampAltitude_BelowTerrain_ClampsUp()
        {
            // Ghost at 65m, terrain at 70m — below terrain
            double result = TerrainCorrector.ClampAltitude(65.0, 70.0);
            Assert.Equal(70.5, result);
        }

        [Fact]
        public void ClampAltitude_AtTerrain_ClampsUp()
        {
            // Ghost exactly at terrain height — needs clearance
            double result = TerrainCorrector.ClampAltitude(70.0, 70.0);
            Assert.Equal(70.5, result);
        }

        [Fact]
        public void ClampAltitude_NegativeTerrain_Ocean_NoChange()
        {
            // Ghost at sea level (0m), ocean floor at -500m — already above
            double result = TerrainCorrector.ClampAltitude(0.0, -500.0);
            Assert.Equal(0.0, result);
        }

        [Fact]
        public void ClampAltitude_DeepUnderground_ClampsUp()
        {
            // Ghost at -8444m (orbit reconstruction underground), terrain at 70m
            double result = TerrainCorrector.ClampAltitude(-8444.0, 70.0);
            Assert.Equal(70.5, result);
        }

        [Fact]
        public void ClampAltitude_CustomClearance()
        {
            double result = TerrainCorrector.ClampAltitude(70.0, 70.0, 1.0);
            Assert.Equal(71.0, result);
        }

        [Fact]
        public void ClampAltitude_LongRangeWatchRepro_UsesDistanceAwareClearance()
        {
            // Repro from logs/2026-04-13_2136: watched landed ghost #19 was in
            // Visual zone at 18.621 km with alt=283.8 and PQS terrain=283.1.
            // The distance-based clearance at that range is ~2.42 m, so the
            // visual floor should be ~285.52 m instead of the old 283.6 m
            // (terrain + 0.5 m) last-frame floor.
            //
            // Both numbers are pinned as LITERALS. The old expectation was
            // 283.1 + clearance, computed from the very call under test, so any
            // clearance the ramp returned satisfied it and the repro's own figure was
            // never checked. The ramp itself (bubble floor, bubble edge, visual range,
            // midpoint lerp) is pinned by Bug156Tests.ComputeTerrainClearance_*; what
            // this cell owns is the repro's measured visual floor.
            double clearance = ParsekFlight.ComputeTerrainClearance(18621.0);
            Assert.Equal(2.42, clearance, 2);

            double result = TerrainCorrector.ClampAltitude(283.8, 283.1, clearance);
            Assert.Equal(285.52, result, 2);
        }

        [Fact]
        public void ResolveNaNFallbackLandedGhostClearance_BelowLegacyFloor_UsesLegacyMinimum()
        {
            double clearance = ParsekFlight.ResolveNaNFallbackLandedGhostClearanceMeters(2.42);
            Assert.Equal(VesselSpawner.LandedGhostClearanceMeters, clearance, 3);
        }

        [Fact]
        public void ResolveNaNFallbackLandedGhostClearance_AboveLegacyFloor_UsesDistanceAwareFloor()
        {
            double clearance = ParsekFlight.ResolveNaNFallbackLandedGhostClearanceMeters(5.0);
            Assert.Equal(5.0, clearance, 3);
        }

        [Fact]
        public void ResolveImmediateLandedGhostClearanceFallbackReason_AllLive_ReturnsNull()
        {
            string reason = ParsekFlight.ResolveImmediateLandedGhostClearanceFallbackReason(
                hasBody: true, hasActiveVessel: true);
            Assert.Null(reason);
        }

        [Fact]
        public void ResolveImmediateLandedGhostClearanceFallbackReason_NoBody_ReturnsNoBody()
        {
            string reason = ParsekFlight.ResolveImmediateLandedGhostClearanceFallbackReason(
                hasBody: false, hasActiveVessel: true);
            Assert.Equal("no-body", reason);
        }

        [Fact]
        public void ResolveImmediateLandedGhostClearanceFallbackReason_NoActiveVessel_ReturnsNoActiveVessel()
        {
            string reason = ParsekFlight.ResolveImmediateLandedGhostClearanceFallbackReason(
                hasBody: true, hasActiveVessel: false);
            Assert.Equal("no-active-vessel", reason);
        }

        [Fact]
        public void ResolveImmediateLandedGhostClearanceFallbackReason_NeitherLive_ReturnsCombined()
        {
            string reason = ParsekFlight.ResolveImmediateLandedGhostClearanceFallbackReason(
                hasBody: false, hasActiveVessel: false);
            Assert.Equal("no-body-and-no-active-vessel", reason);
        }

        [Fact]
        public void ImmediateLandedGhostClearanceFallbackMeters_MatchesLegacyFloor()
        {
            // #373: Pin the fallback floor at 0.5 m so a future refactor that
            // silently changes this constant immediately breaks the test.
            Assert.Equal(0.5, ParsekFlight.ImmediateLandedGhostClearanceFallbackMeters);
        }

        [Fact]
        public void ShouldApplyImmediateSurfacePositionClearance_NullTerminalNaNTerrain_False()
        {
            Assert.False(ParsekFlight.ShouldApplyImmediateSurfacePositionClearance(
                null, double.NaN, hasSurfacePosition: true));
        }

        [Fact]
        public void ShouldApplyImmediateSurfacePositionClearance_CapturedTerrain_True()
        {
            Assert.True(ParsekFlight.ShouldApplyImmediateSurfacePositionClearance(
                null, 283.1, hasSurfacePosition: false));
        }

        [Fact]
        public void ShouldApplyImmediateSurfacePositionClearance_RecoveredSurfaceNaNTerrain_True()
        {
            Assert.True(ParsekFlight.ShouldApplyImmediateSurfacePositionClearance(
                TerminalState.Recovered, double.NaN, hasSurfacePosition: true));
        }

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        public void ShouldApplyImmediateSurfacePositionClearance_SurfaceTerminalNaNTerrain_True(
            TerminalState terminalState)
        {
            Assert.True(ParsekFlight.ShouldApplyImmediateSurfacePositionClearance(
                terminalState, double.NaN, hasSurfacePosition: true));
        }

        [Fact]
        public void ShouldApplyImmediateSurfacePositionClearance_RecoveredWithoutSurfaceNaNTerrain_False()
        {
            Assert.False(ParsekFlight.ShouldApplyImmediateSurfacePositionClearance(
                TerminalState.Recovered, double.NaN, hasSurfacePosition: false));
        }

        [Theory]
        [InlineData(TerminalState.Landed, false, true)]
        [InlineData(TerminalState.Splashed, false, true)]
        [InlineData(TerminalState.Recovered, true, true)]
        [InlineData(TerminalState.Recovered, false, false)]
        [InlineData(TerminalState.Orbiting, true, false)]
        [InlineData(TerminalState.Destroyed, true, false)]
        public void ShouldApplyImmediatePointSurfaceClearance_SurfaceTerminalsOnly(
            TerminalState terminalState,
            bool hasSurfacePosition,
            bool expected)
        {
            Assert.Equal(expected, ParsekFlight.ShouldApplyImmediatePointSurfaceClearance(
                terminalState, hasSurfacePosition));
        }

        [Fact]
        public void ShouldApplyImmediatePointSurfaceClearance_NullTerminal_False()
        {
            Assert.False(ParsekFlight.ShouldApplyImmediatePointSurfaceClearance(
                null, hasSurfacePosition: true));
        }

        [Fact]
        public void ClampAltitude_JustAboveClearance_NoChange()
        {
            // Ghost at 70.6m, terrain at 70m, clearance 0.5m — just above threshold
            double result = TerrainCorrector.ClampAltitude(70.6, 70.0);
            Assert.Equal(70.6, result);
        }

        #endregion

        #region Serialization round-trip

        [Fact]
        public void TerrainHeight_SerializationRoundTrip()
        {
            // Build Recording with TerrainHeightAtEnd=123.456
            var rec = new Recording();
            rec.RecordingId = "terrain_roundtrip_test";
            rec.TerrainHeightAtEnd = 123.456;
            rec.TerminalStateValue = TerminalState.Landed;

            // Save to ConfigNode via RecordingTree serialization
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, rec);

            // Verify serialized value
            string thtVal = recNode.GetValue("terrainHeightAtEnd");
            Assert.NotNull(thtVal);

            // Load back
            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(recNode, loaded);

            // Verify value preserved
            Assert.Equal(123.456, loaded.TerrainHeightAtEnd);
        }

        [Fact]
        public void TerrainHeight_NaN_NotSerialized()
        {
            // Recording with NaN TerrainHeightAtEnd (default)
            var rec = new Recording();
            rec.RecordingId = "terrain_nan_test";
            Assert.True(double.IsNaN(rec.TerrainHeightAtEnd));

            // Save to ConfigNode
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, rec);

            // Verify no "terrainHeightAtEnd" key in the node
            string thtVal = recNode.GetValue("terrainHeightAtEnd");
            Assert.Null(thtVal);

            // Load back — should remain NaN
            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(recNode, loaded);
            Assert.True(double.IsNaN(loaded.TerrainHeightAtEnd));
        }

        [Fact]
        public void TerrainHeight_DefaultIsNaN()
        {
            var rec = new Recording();
            Assert.True(double.IsNaN(rec.TerrainHeightAtEnd));
        }

        [Fact]
        public void TerrainHeight_ApplyPersistenceArtifacts_Copies()
        {
            var source = new Recording();
            source.TerrainHeightAtEnd = 456.789;

            var target = new Recording();
            Assert.True(double.IsNaN(target.TerrainHeightAtEnd));

            target.ApplyPersistenceArtifactsFrom(source);
            Assert.Equal(456.789, target.TerrainHeightAtEnd);
        }

        [Fact]
        public void TerrainHeight_ApplyPersistenceArtifacts_CopiesNaN()
        {
            var source = new Recording();
            // source.TerrainHeightAtEnd is NaN by default

            var target = new Recording();
            target.TerrainHeightAtEnd = 100.0;

            target.ApplyPersistenceArtifactsFrom(source);
            Assert.True(double.IsNaN(target.TerrainHeightAtEnd));
        }

        [Fact]
        public void TerrainHeight_NegativeValue_RoundTrips()
        {
            // Negative terrain heights occur for ocean floors on bodies with oceans
            var rec = new Recording();
            rec.RecordingId = "terrain_negative_test";
            rec.TerrainHeightAtEnd = -42.5;

            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, rec);

            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(recNode, loaded);
            Assert.Equal(-42.5, loaded.TerrainHeightAtEnd);
        }

        #endregion

        #region Grounded ghost clearance (kerbal / ground part float)

        // Values read from the owner's Minmus save (Steam play 2026-12-13): a standing EVA
        // kerbal's origin is 0.248 m above the PQS terrain, a deployed ground experiment's
        // -0.008 to 0.006 m. The old 0.5 m floor drew both 0.25-0.5 m above the ground.

        [Fact]
        public void GroundedClearance_StandingKerbalInsideBubble_HeldAtRecordedClearance()
        {
            double floor = ParsekFlight.ComputeTerrainClearance(50.0);
            Assert.Equal(0.5, floor);
            Assert.Equal(0.248, ParsekFlight.ResolveGroundedGhostClearance(floor, 0.248), 9);
            // The clamp then leaves a kerbal at terrain + 0.248 where it is.
            Assert.Equal(0.248, TerrainCorrector.ClampAltitude(0.248, 0.0,
                ParsekFlight.ResolveGroundedGhostClearance(floor, 0.248)), 9);
        }

        [Fact]
        public void GroundedClearance_GroundPartBelowPqs_KeepsItsRecordedClearance()
        {
            // On convex ground the terrain mesh lies below the smooth PQS height, so a part
            // standing on it records a negative clearance and is drawn there.
            Assert.Equal(-0.008, ParsekFlight.ResolveGroundedGhostClearance(0.5, -0.008), 9);
            Assert.Equal(-0.19, ParsekFlight.ResolveGroundedGhostClearance(0.5, -0.19), 9);
            Assert.Equal(0.006, ParsekFlight.ResolveGroundedGhostClearance(0.5, 0.006), 9);
        }

        [Fact]
        public void GroundedClearance_BelowTheTrustedMinimum_KeepsTheFloor()
        {
            Assert.Equal(0.5, ParsekFlight.ResolveGroundedGhostClearance(0.5, -10.1), 9);
            Assert.Equal(-10.0, ParsekFlight.ResolveGroundedGhostClearance(0.5, -10.0), 9);
        }

        // catches: a trusted minimum of -1 m (todo REWATCH-EVA-GHOST-HOVER). Bob Kerman walked
        // over a Duna hill whose triangles lie up to 1.9 m below the smooth PQS height, so his
        // samples record down to -1.67 m; the 0.5 m floor then drew him 2.1 m off the ground
        // (rewatch log 2026-12-22: alt=3371.80 terrain=3373.75 -> 3374.25,
        // recordedClearance=-1.600). Both the clamp pass and the held-ghost floor read this.
        [Theory]
        [InlineData(3373.75, -1.600, 3372.15)]
        [InlineData(3373.16, -1.069, 3372.091)]
        [InlineData(3373.75, -1.670, 3372.08)]
        public void GroundedGhost_OnAHillBelowThePqsHeight_SitsWhereItWasRecorded(
            double terrain, double clearance, double expected)
        {
            Assert.Equal(expected, ParsekFlight.ResolveGroundedGhostSnapAltitude(terrain, 0.5, clearance), 6);
            Assert.Equal(clearance, ParsekFlight.ResolveGroundedGhostClearance(0.5, clearance), 9);
        }

        [Fact]
        public void GroundedClearance_RecordedAboveTheFloor_KeepsTheFloor()
        {
            // A lander root 4.7 m up is never near the floor; the floor stays 0.5.
            Assert.Equal(0.5, ParsekFlight.ResolveGroundedGhostClearance(0.5, 4.7), 9);
        }

        [Fact]
        public void GroundedClearance_NoRecordedClearance_KeepsTheFloor()
        {
            Assert.Equal(0.5, ParsekFlight.ResolveGroundedGhostClearance(0.5, double.NaN), 9);
            Assert.Equal(0.5, ParsekFlight.ResolveGroundedGhostClearance(0.5, double.PositiveInfinity), 9);
        }

        [Fact]
        public void GroundedClearance_BeyondTheBubble_KeepsTheFarFloor()
        {
            double far = ParsekFlight.ComputeTerrainClearance(5000.0);
            Assert.True(far > 0.5);
            Assert.Equal(far, ParsekFlight.ResolveGroundedGhostClearance(far, 0.248), 9);
        }

        [Fact]
        public void InterpolateRecordedClearance_BothSurfaceSamples_Lerps()
        {
            Assert.True(ParsekFlight.TryInterpolateRecordedGroundClearance(0.2, 0.6, 0.25f, out double c));
            Assert.Equal(0.3, c, 6);
        }

        [Fact]
        public void InterpolateRecordedClearance_EitherSideNaN_NoClearance()
        {
            Assert.False(ParsekFlight.TryInterpolateRecordedGroundClearance(double.NaN, 0.2, 0.5f, out double c1));
            Assert.True(double.IsNaN(c1));
            Assert.False(ParsekFlight.TryInterpolateRecordedGroundClearance(0.2, double.NaN, 0.5f, out double c2));
            Assert.True(double.IsNaN(c2));
        }

        [Fact]
        public void LandedRecordedClearance_PrefersThePointClearance_ThenTheTerminalTerrain()
        {
            Assert.Equal(0.25, ParsekFlight.ResolveLandedGhostRecordedClearance(10.0, 0.25, 3.0), 9);
            Assert.Equal(7.0, ParsekFlight.ResolveLandedGhostRecordedClearance(10.0, double.NaN, 3.0), 9);
            Assert.True(double.IsNaN(
                ParsekFlight.ResolveLandedGhostRecordedClearance(10.0, double.NaN, double.NaN)));
        }

        [Fact]
        public void GroundedSnap_KerbalInsideBubble_SitsAtLiveTerrainPlusRecordedClearance()
        {
            // The cache can put the ghost above or below; the snap reads the live terrain.
            Assert.Equal(12.248, ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, 0.248), 9);
        }

        [Fact]
        public void GroundedSnap_PartRecordedBelowPqs_SitsWhereItStood()
        {
            Assert.Equal(11.989, ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, -0.011), 9);
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, -10.5)));
        }

        // catches: a standing EVA kerbal whose recorded clearance is above the in-bubble floor
        // (Duna 2026-12-19: 0.7 to 0.9 m above PQS where the collider stands above it) left on
        // a coarse terrain cache, hovering or sinking by up to a metre on a slope (todo
        // REWATCH-EVA-GHOST-HOVER).
        [Fact]
        public void GroundedSnap_KerbalAboveTheFloor_SitsAtLiveTerrainPlusRecordedClearance()
        {
            Assert.Equal(3361.10, ParsekFlight.ResolveGroundedGhostSnapAltitude(3360.25, 0.5, 0.85), 9);
            Assert.Equal(13.2, ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, 1.2), 9);
            Assert.Equal(12.5, ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, 0.5), 9);
            Assert.Equal(15.0, ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5,
                DistanceThresholds.GhostFlight.GroundedGhostMaxSnapClearanceMeters), 9);
        }

        // catches: the snap widened to everything with a clearance: a lander root (4.7 m) or a
        // boat over the sea floor keep the render-time correction.
        [Fact]
        public void GroundedSnap_ClearanceAboveTheSnapBand_NotSnapped()
        {
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, 4.7)));
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(-100.0, 0.5, 70.0)));
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5,
                DistanceThresholds.GhostFlight.GroundedGhostMaxSnapClearanceMeters + 0.001)));
        }

        // catches: a kerbal past the bubble (the far floor) or an untrusted clearance snapped.
        [Fact]
        public void GroundedSnap_KerbalPastTheBubbleOrBelowTheBand_NotSnapped()
        {
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(3360.25, 2.0, 0.85)));
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(3360.25, 0.5, -10.1)));
        }

        [Fact]
        public void GroundedSnap_BeyondBubbleOrNoClearance_NotSnapped()
        {
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 2.0, 0.248)));
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, double.NaN)));
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(12.0, 0.5, double.PositiveInfinity)));
            Assert.True(double.IsNaN(ParsekFlight.ResolveGroundedGhostSnapAltitude(double.NaN, 0.5, 0.248)));
        }

        #endregion
    }
}
