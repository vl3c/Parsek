using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half of the step cost measurement (lane PP-174, todo MP-GHOST-STEP-GROWS).</summary>
    public class GhostStepCostTests
    {
        // catches: a line the lane's log contract no longer reads, or a total written as a per-ghost time.
        [Fact]
        public void Format_GivesTheStepForEachSteppedGhost()
        {
            var arm = new GhostStepCost.Arm
            {
                Name = "eight-of-64", Stepped = 8, Standing = 64, Drawn = 64, Renderers = 1600, Collections = 2,
            };
            arm.Update.AddRange(new[] { 1.6, 2.4, 0.8 });
            arm.Late.AddRange(new[] { 0.8, 0.8, 0.8 });
            arm.Scan.Add(0.4);
            arm.Move.Add(0.08);
            arm.Frame.AddRange(new[] { 5.0, 5.0 });
            Assert.Equal("Ghost step cost: arm=eight-of-64 stepped=8 standing=64 drawn=64 "
                + "perGhostUpdateMs=(p50=0.2000 p10=0.1200 mean=0.2000) perGhostLateMs=(p50=0.1000 p10=0.1000 mean=0.1000) "
                + "perGhostScanMs=0.0500 perGhostMoveMs=0.0100 renderersPerGhost=200 stepMs=2.40 "
                + "frameMs=(p50=5.00 p95=5.00) collections=2", GhostStepCost.Format(arm));
        }
    }
}
