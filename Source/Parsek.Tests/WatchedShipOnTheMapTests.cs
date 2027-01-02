using System;
using System.IO;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The map goes by the active vessel, in a far watch the hidden camera: the ship being watched gets
    /// what stock grants the ship you fly (todo WATCHED-SHIP-HIDDEN-BY-THE-MAP-FILTER,
    /// COMMNET-VIEW-CHANGES-IN-A-FAR-WATCH).
    /// </summary>
    public class WatchedShipOnTheMapTests
    {
        // catches: every ship without a map vessel let through while nothing is watched.
        [Theory]
        [InlineData(7u, 7u, true)]
        [InlineData(7u, 8u, false)]
        [InlineData(0u, 0u, false)]
        [InlineData(7u, 0u, false)]
        public void OnlyTheWatchedShipIsLetThrough(uint pid, uint watched, bool expected)
            => Assert.Equal(expected, WatchedShipOnTheMap.IsTheWatchedShip(pid, watched));

        // catches: a real ship without a connection (debris) taken away from stock, a second connection
        // over a ship's own, and a stand-in with no network to read.
        [Theory]
        [InlineData(true, false, true, true)]
        [InlineData(false, false, true, false)]
        [InlineData(true, true, true, false)]
        [InlineData(true, false, false, false)]
        public void AStandInConnection_OnlyForAReplayOrTheCamera(bool replay, bool connected, bool network, bool expected)
            => Assert.Equal(expected, GhostCommNetView.IsNeeded(replay, connected, network));

        // catches: the stand-in left on the vessel, where science, control and the signal gauge read it.
        [Fact]
        public void TheStandIn_IsTakenBackInAFinalizer()
        {
            string code = SourceScanText.ReadCode(Path.Combine(
                OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek", "Patches", "WatchedShipMapPatches.cs"));
            int finalizer = code.IndexOf("static void Finalizer(Vessel __state)", StringComparison.Ordinal);
            Assert.True(finalizer > 0);
            Assert.True(code.IndexOf("GhostCommNetView.TakeBack(__state);", finalizer, StringComparison.Ordinal) > finalizer);
        }
    }
}
