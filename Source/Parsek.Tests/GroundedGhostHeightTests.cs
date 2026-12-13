using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    public class GroundedGhostHeightTests
    {
        [Fact]
        public void StandingKerbalAtItsRecordedClearance_IsOnTheGround()
        {
            Assert.True(GroundedGhostHeight.IsOnTheGround(0.249, 0.248, 0.0));
        }

        [Fact]
        public void KerbalLiftedByTheOldHalfMetreFloor_IsOffTheGround()
        {
            Assert.False(GroundedGhostHeight.IsOnTheGround(0.5, 0.248, 0.001));
        }

        [Fact]
        public void GroundPartRecordedBelowThePqsHeight_ExpectedWhereItStood()
        {
            Assert.Equal(-0.19, GroundedGhostHeight.ExpectedClearance(-0.19));
            Assert.True(GroundedGhostHeight.IsOnTheGround(-0.19, -0.19, 0.0));
            Assert.True(GroundedGhostHeight.IsOnTheGround(-0.008, -0.008, 0.0));
            Assert.False(GroundedGhostHeight.IsOnTheGround(0.0, -0.19, 0.0));
            Assert.False(GroundedGhostHeight.IsOnTheGround(0.5, -0.008, 0.0));
        }

        [Fact]
        public void FloatGridWidensTheTolerance()
        {
            Assert.False(GroundedGhostHeight.IsOnTheGround(0.33, 0.248, 0.0));
            Assert.True(GroundedGhostHeight.IsOnTheGround(0.33, 0.248, 0.05));
        }

        [Fact]
        public void NonFiniteReadings_AreNotOnTheGround()
        {
            Assert.False(GroundedGhostHeight.IsOnTheGround(double.NaN, 0.2, 0.0));
            Assert.False(GroundedGhostHeight.IsOnTheGround(0.2, double.NaN, 0.0));
        }

        [Fact]
        public void Lines_CarryTheTokensTheLanePins()
        {
            string line = GroundedGhostHeight.FormatSampleLine(GroundedGhostHeight.GhostKind.Eva, 3,
                "abc", "Jebediah Kerman", "Kerbin", 1300.5, 0.248, 0.249, true);
            Assert.Equal("GroundedGhostHeight: kind=eva ghost=3 rec=abc vessel='Jebediah Kerman' body=Kerbin "
                + "ut=1300.50 recordedClearance=0.248 renderedClearance=0.249 delta=0.001 verdict=ok", line);
            string summary = GroundedGhostHeight.FormatSummary("FLIGHT", 10, 2, 20, 20, 0, 10, 10, 1, 2, 3, 0.004);
            Assert.Equal("GroundedGhostHeight summary: scene=FLIGHT frames=10 ghosts=2 compared=20 ok=20 bad=0 "
                + "eva=10 vessel=10 noClearance=1 otherSurface=2 skipped=3 worstDelta=0.004", summary);
        }
    }
}
