using Xunit;

namespace Parsek.Tests
{
    public class TerrainCorrectorTailLiftTests
    {
        [Fact]
        public void BuildTailLiftPlan_ReturnsInactive_OnNullTerminal()
        {
            TerrainCorrector.TailLiftPlan plan = TerrainCorrector.BuildTailLiftPlan(
                null, 100.0, 112.0, 200.0, 30.0, 2.0);

            Assert.False(plan.Active);
        }

        [Fact]
        public void BuildTailLiftPlan_ReturnsInactive_OnNonSurfaceTerminal()
        {
            TerrainCorrector.TailLiftPlan plan = TerrainCorrector.BuildTailLiftPlan(
                TerminalState.Destroyed, 100.0, 112.0, 200.0, 30.0, 2.0);

            Assert.False(plan.Active);
        }

        [Fact]
        public void BuildTailLiftPlan_ReturnsInactive_OnNaNTerrain()
        {
            Assert.False(TerrainCorrector.BuildTailLiftPlan(
                TerminalState.Landed, double.NaN, 112.0, 200.0, 30.0, 2.0).Active);
            Assert.False(TerrainCorrector.BuildTailLiftPlan(
                TerminalState.Landed, 100.0, double.NaN, 200.0, 30.0, 2.0).Active);
        }

        [Fact]
        public void BuildTailLiftPlan_ReturnsInactive_OnNonPositiveRampSeconds()
        {
            Assert.False(TerrainCorrector.BuildTailLiftPlan(
                TerminalState.Landed, 100.0, 112.0, 200.0, 0.0, 2.0).Active);
            Assert.False(TerrainCorrector.BuildTailLiftPlan(
                TerminalState.Landed, 100.0, 112.0, 200.0, -1.0, 2.0).Active);
        }

        [Fact]
        public void BuildTailLiftPlan_ReturnsInactive_OnSmallDelta()
        {
            TerrainCorrector.TailLiftPlan plan = TerrainCorrector.BuildTailLiftPlan(
                TerminalState.Landed, 100.0, 101.0, 200.0, 30.0, 2.0);

            Assert.False(plan.Active);
        }

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        [InlineData(TerminalState.Recovered)]
        public void BuildTailLiftPlan_ReturnsActive_WithCorrectRampEndpoints(
            TerminalState terminalState)
        {
            TerrainCorrector.TailLiftPlan plan = TerrainCorrector.BuildTailLiftPlan(
                terminalState, 100.0, 112.0, 200.0, 30.0, 2.0);

            Assert.True(plan.Active);
            Assert.Equal(200.0, plan.TerminalUT);
            Assert.Equal(170.0, plan.RampStartUT);
            Assert.Equal(12.0, plan.TerrainDelta);
        }

        /// <summary>
        /// Rows: the four fixture boosters (stored value, terminal altitude; the bare ground
        /// near the pad is 64.5 m); high ground; a Mun basin below the datum; stock's -1 for "no
        /// ground found"; then legit values on high ground, at sea level, below the datum, on the
        /// KSC pad grounds and after a terrain change either way; then unknown inputs.
        /// </summary>
        [Theory]
        [InlineData(0.636, 61.90, 61.26, true)]
        [InlineData(0.215, 67.99, 64.5, true)]
        [InlineData(0.298, 68.14, 64.5, true)]
        [InlineData(0.599, 64.95, 64.5, true)]
        [InlineData(4.7, 4196.8, 4192.0, true)]
        [InlineData(3.0, -197.0, -200.0, true)]
        [InlineData(-1.0, 65.0, 64.5, true)]
        [InlineData(4192.0, 4196.8, 4192.0, false)]
        [InlineData(4192.0, 4196.8, 4180.0, false)]
        [InlineData(0.4, 1.9, 0.4, false)]
        [InlineData(-200.0, -197.0, -194.0, false)]
        [InlineData(67.8, 68.0, 64.5, false)]
        [InlineData(100.0, 101.5, 112.0, false)]
        [InlineData(double.NaN, 68.0, 64.5, false)]
        [InlineData(0.215, double.NaN, 64.5, false)]
        [InlineData(0.215, 67.99, double.NaN, false)]
        public void StoredTerrainIsHeightAboveGround_ByTheNearerReading(
            double stored, double altitude, double currentTerrain, bool expected)
        {
            Assert.Equal(expected, TerrainCorrector.StoredTerrainIsHeightAboveGround(
                stored, altitude, currentTerrain));
        }

        [Fact]
        public void EvaluateTailLift_BeforeRamp_ReturnsZero()
        {
            var plan = new TerrainCorrector.TailLiftPlan(
                terminalUT: 100.0, rampStartUT: 70.0, terrainDelta: 12.0);

            Assert.Equal(0.0, TerrainCorrector.EvaluateTailLift(69.9, in plan));
            Assert.Equal(0.0, TerrainCorrector.EvaluateTailLift(70.0, in plan));
        }

        [Fact]
        public void EvaluateTailLift_AfterTerminal_ReturnsDelta()
        {
            var plan = new TerrainCorrector.TailLiftPlan(
                terminalUT: 100.0, rampStartUT: 70.0, terrainDelta: 12.0);

            Assert.Equal(12.0, TerrainCorrector.EvaluateTailLift(100.0, in plan));
            Assert.Equal(12.0, TerrainCorrector.EvaluateTailLift(101.0, in plan));
        }

        [Fact]
        public void EvaluateTailLift_AtMidpoint_ReturnsHalfDelta()
        {
            var plan = new TerrainCorrector.TailLiftPlan(
                terminalUT: 100.0, rampStartUT: 70.0, terrainDelta: 12.0);

            Assert.Equal(6.0, TerrainCorrector.EvaluateTailLift(85.0, in plan));
        }

        [Fact]
        public void EvaluateTailLift_InactivePlan_ReturnsZero()
        {
            TerrainCorrector.TailLiftPlan plan = TerrainCorrector.TailLiftPlan.Inactive;

            Assert.Equal(0.0, TerrainCorrector.EvaluateTailLift(100.0, in plan));
        }

        [Fact]
        public void EvaluateTailLift_ZeroSpanRamp_ReturnsDeltaAtOrAfterTerminal()
        {
            var plan = new TerrainCorrector.TailLiftPlan(
                terminalUT: 100.0, rampStartUT: 100.0, terrainDelta: 12.0);

            Assert.Equal(0.0, TerrainCorrector.EvaluateTailLift(99.9, in plan));
            Assert.Equal(12.0, TerrainCorrector.EvaluateTailLift(100.0, in plan));
            Assert.Equal(12.0, TerrainCorrector.EvaluateTailLift(101.0, in plan));
        }
    }
}
