using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    public class FarWatchTerrainResetTests
    {
        // catches: the sphere of a body left from high up kept alive, so the return rebuilds it
        // near the ground (Duna 4 rewatch, 2026-12-21: 2.13 s at the Kerbin parachutes).
        [Fact]
        public void LeftFromHighUp_Resets()
        {
            Assert.True(FarWatchTerrainReset.ShouldReset(true, isStarted: true, isAlive: true, isActive: false, isDisabled: false));
        }

        // catches: resetting beside stock's own reset (active), a sphere already waiting for its
        // body, a disabled one, or an install without Parallax, where nothing rebuilds.
        [Theory]
        [InlineData(true, true, true, true, false)]
        [InlineData(true, false, false, false, false)]
        [InlineData(true, true, false, false, false)]
        [InlineData(true, true, true, false, true)]
        [InlineData(false, true, true, false, false)]
        public void EverythingElse_IsLeftAlone(bool parallax, bool started, bool alive, bool active, bool disabled)
        {
            Assert.False(FarWatchTerrainReset.ShouldReset(parallax, started, alive, active, disabled));
        }

        [Theory]
        [InlineData("Parallax", true)]
        [InlineData("ParallaxContinued", true)]
        [InlineData("Kopernicus", false)]
        [InlineData(null, false)]
        public void ParallaxAssembly(string name, bool expected)
        {
            Assert.Equal(expected, FarWatchTerrainReset.IsParallaxAssembly(name));
        }

        [Fact]
        public void ResetLine_IsInvariant()
        {
            Assert.Equal("terrain of the left body reset body=Kerbin now=Sun ms=12.5: a return starts it at the SOI entry",
                FarWatchTerrainReset.FormatReset("Kerbin", "Sun", 12.5));
        }

        // catches: the reset not run by the far watch, run before a change of the main body (the
        // waiting sphere would start the left body again at once), or kept across two watches.
        [Fact]
        public void Controller_TicksItWhileTheWatchRuns()
        {
            string dir = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Controllers");
            string controller = SourceTextCache.ReadAllText(Path.Combine(dir, "FarWatchController.cs"));
            int clear = controller.IndexOf("terrainReset.Clear();", StringComparison.Ordinal);
            int tick = controller.IndexOf("terrainReset.Tick();", StringComparison.Ordinal);
            Assert.True(clear > 0 && tick > clear);
            string reset = SourceTextCache.ReadAllText(Path.Combine(dir, "FarWatchTerrainReset.cs"));
            int changed = reset.IndexOf("ReferenceEquals(now, lastBody)", StringComparison.Ordinal);
            Assert.True(changed > 0 && reset.IndexOf("sphere.ResetAndWait();", StringComparison.Ordinal) > changed);
        }
    }
}
