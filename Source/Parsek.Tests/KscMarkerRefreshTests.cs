using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that comes back while the player stands at the Space Center gets its stock marker
    /// (CI-18, 2026-12-30: no marker, so no Fly, until the scene was left).
    /// </summary>
    public class KscMarkerRefreshTests
    {
        [Fact]
        public void RefreshesOnceStockBuiltItsOwnAndNoBuildingScreenIsOpen()
        {
            int up = KscMarkerRefresh.FirstBuildFrames + 1;
            Assert.True(KscMarkerRefresh.ShouldRefresh(stale: true, framesSinceHost: up, screenOpen: false));

            Assert.False(KscMarkerRefresh.ShouldRefresh(stale: false, framesSinceHost: up, screenOpen: false));
            // Stock's first build clears nothing: a refresh before it would double every marker.
            Assert.False(KscMarkerRefresh.ShouldRefresh(true, KscMarkerRefresh.FirstBuildFrames, false));
            Assert.True(KscMarkerRefresh.FirstBuildFrames >= 15);
            // Markers are away while a building screen is open, and its close builds them.
            Assert.False(KscMarkerRefresh.ShouldRefresh(true, up, screenOpen: true));
        }

        [Fact]
        public void TheSpaceCenterHostDrivesIt()
        {
            string source = SourceScanText.ReadCode(Path.Combine(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..")),
                "Source", "Parsek", "Controllers", "ParsekKSC.cs"));
            int update = source.IndexOf("void Update()", StringComparison.Ordinal);
            int tick = source.IndexOf("markerRefresh.Tick();", StringComparison.Ordinal);
            Assert.True(update >= 0 && tick > update);
            Assert.True(tick < source.IndexOf("if (committed.Count == 0) return;", update, StringComparison.Ordinal));
            Assert.Contains("markerRefresh.Subscribe();", source);
            Assert.Contains("markerRefresh.Unsubscribe();", source);
        }
    }
}
