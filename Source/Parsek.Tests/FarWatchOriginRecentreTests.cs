using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The far watch puts the floating origin back on the active drone every physics tick
    /// (design-far-watch.md 6.3 step 6), because the drone is held packed at 1x and has no
    /// Krakensbane to keep it at the origin.
    /// </summary>
    public class FarWatchOriginRecentreTests
    {
        // catches: a recentre while the ship holds focus (the origin follows the active vessel,
        // so shifting onto the drone would move the ship's world).
        [Fact]
        public void Recentre_OnlyWhileTheDroneHoldsFocus()
        {
            Assert.True(FarWatchDecisions.ShouldRecentreOriginOnDrone(true, false, 40.0));
            Assert.False(FarWatchDecisions.ShouldRecentreOriginOnDrone(false, false, 40.0));
        }

        // catches: a recentre during Teardown, while the hand-back moves focus to the ship.
        [Fact]
        public void Recentre_NeverDuringTeardown()
        {
            Assert.False(FarWatchDecisions.ShouldRecentreOriginOnDrone(true, true, 40.0));
        }

        // catches: a shift every tick for a drone already at the origin (a surface hold in the
        // rotating frame does not move), or a non-finite position shifting the world.
        [Theory]
        [InlineData(0.0, false)]
        [InlineData(1.0, false)]
        [InlineData(1.0001, true)]
        [InlineData(500.0, true)]
        [InlineData(double.NaN, false)]
        [InlineData(double.PositiveInfinity, false)]
        public void Recentre_PastTheThresholdOnly(double distanceM, bool expected)
        {
            Assert.Equal(expected, FarWatchDecisions.ShouldRecentreOriginOnDrone(true, false, distanceM));
        }

        [Fact]
        public void RecentreSuffix_IsInvariant()
        {
            Assert.Equal(" recentres=42", FarWatchTransitions.FormatRecentreSuffix(42));
        }

        [Theory]
        [InlineData(1.0, 12.5, true)]
        [InlineData(0.0, 12.5, true)]
        [InlineData(2.0, 12.5, false)]
        [InlineData(1000.0, 12.5, false)]
        [InlineData(double.NaN, 12.5, false)]
        [InlineData(1.0, double.NaN, false)]
        [InlineData(1.0, double.PositiveInfinity, false)]
        public void OriginDistanceSample_At1xAndFiniteOnly(double rate, double distanceM, bool expected)
        {
            Assert.Equal(expected, FarWatchDecisions.ShouldSampleOriginDistance(rate, distanceM));
        }

        [Fact]
        public void OriginDistanceLine_IsInvariantAndNamesTheGhost()
        {
            Assert.Equal("origin distance over the watch samples=240 maxOriginDistM=37.5 ghostRec=abc",
                FarWatchTransitions.FormatOriginDistanceLine(37.46, 240, "abc"));
            Assert.Equal("origin distance over the watch samples=0 maxOriginDistM=n/a ghostRec=(none)",
                FarWatchTransitions.FormatOriginDistanceLine(0.0, 0, null));
        }

        // catches: the render-time sample dropped from the LateUpdate check (FW-33 reads its line).
        [Fact]
        public void SampleGhostDeviation_SamplesTheOriginDistance()
        {
            string root = Path.GetFullPath(Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(root, "Source", "Parsek", "Controllers", "FarWatchController.cs")));
            int sample = src.IndexOf("internal void SampleGhostDeviation()", System.StringComparison.Ordinal);
            Assert.True(sample >= 0);
            int call = src.IndexOf("SampleOriginDistance();", sample, System.StringComparison.Ordinal);
            int next = src.IndexOf("internal ", sample + 10, System.StringComparison.Ordinal);
            Assert.True(call > sample && call < next, "SampleGhostDeviation must call SampleOriginDistance");
            Assert.Contains("FarWatchTransitions.FormatOriginDistanceLine(", src);
        }

        // catches: the recentre call dropped from the physics tick, or moved before the mover
        // (it must run after the drone is written, as Krakensbane runs after physics).
        [Fact]
        public void Tick_RecentresAfterTheMover()
        {
            string root = Path.GetFullPath(Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(root, "Source", "Parsek", "Controllers", "FarWatchController.cs")));
            int tick = src.IndexOf("internal void Tick()", System.StringComparison.Ordinal);
            Assert.True(tick >= 0);
            int mover = src.IndexOf("WriteHoldPoint();", tick, System.StringComparison.Ordinal);
            int recentre = src.IndexOf("RecentreOriginOnDrone();", tick, System.StringComparison.Ordinal);
            int end = src.IndexOf("ApplyRailsWarpMode(\"tick\");", tick, System.StringComparison.Ordinal);
            Assert.True(mover > tick && recentre > mover && end > recentre,
                "RecentreOriginOnDrone must run in Tick after the mover and before the warp mode");
        }
    }
}
