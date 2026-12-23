using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Only a recording's own flight becomes a real vessel (design 12.7); a looped mission's, supply
    /// route's or looped recording's replay never offers to (todo LOOP-REPLAY-OFFERS-WARP-TO-SPAWN).
    /// Pins <see cref="GhostPlaybackLogic.IsLoopReplay"/>, which greys the Tracking Station's Warp to
    /// Spawn and keeps a replay out of Real Spawn Control.
    /// </summary>
    [Collection("Sequential")]
    public class LoopReplayNeverSpawnsTests
    {
        private const double GlobalInterval = 30.0;

        // Recording [1000, 2000]; with a loop, cycle k launches at 1000 + interval * k.
        private static MockTrajectory Flight(string id = "a")
            => new MockTrajectory { RecordingId = id, VesselName = id }.WithTimeRange(1000, 2000);

        private static bool Replay(IPlaybackTrajectory traj, double ut, long cycle = -1,
            GhostPlaybackLogic.LoopUnitSet units = null)
            => GhostPlaybackLogic.IsLoopReplay(
                0, new List<IPlaybackTrajectory> { traj }, units, GlobalInterval, ut, cycle);

        private static GhostPlaybackLogic.LoopUnitSet UnitOver(int owner, double anchorUT)
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: owner, memberIndices: new[] { owner },
                spanStartUT: 1000.0, spanEndUT: 1500.0, cadenceSeconds: 600.0,
                phaseAnchorUT: anchorUT, overlapCadenceSeconds: 600.0);
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { owner, unit } },
                new Dictionary<int, int> { { owner, owner } });
        }

        [Theory]
        [InlineData(900.0)]
        [InlineData(1500.0)]
        [InlineData(9000.0)]
        public void AFlightThatDoesNotLoop_IsNeverAReplay(double ut)
        {
            Assert.False(Replay(Flight(), ut));
            Assert.False(Replay(Flight(), ut, cycle: 3));
            Assert.False(Replay(Flight(), ut, units: GhostPlaybackLogic.LoopUnitSet.Empty));
        }

        [Fact]
        public void ALoopedMissionOrRoute_IsAReplayFromItsFirstCopyOn()
        {
            // The trimmed loop runs to 1500 only, so the recording's own end (2000) is still ahead.
            var built = UnitOver(0, anchorUT: 1600.0);
            Assert.False(Replay(Flight(), 1400.0, units: built.LiveAt(1400.0)));
            Assert.True(Replay(Flight(), 1700.0, units: built.LiveAt(1700.0)));
            Assert.True(Replay(Flight(), 90000.0, units: built.LiveAt(90000.0)));
        }

        [Fact]
        public void AnotherMissionsLoop_DoesNotTouchThisFlight()
        {
            Assert.False(Replay(Flight(), 1700.0, units: UnitOver(5, anchorUT: 1600.0)));
        }

        [Fact]
        public void ALoopedRecording_IsItsOwnFlightOnTheFirstRunOnly()
        {
            var rec = Flight().WithLoop(3000.0);
            Assert.False(Replay(rec, 900.0));
            Assert.False(Replay(rec, 1000.0));
            Assert.False(Replay(rec, 2000.0));
            Assert.True(Replay(rec, 2001.0));
            Assert.True(Replay(rec, 4500.0));
        }

        [Fact]
        public void AnOverlappingLoop_TellsItsCopiesApartByTheirCycle()
        {
            var rec = Flight().WithLoop(200.0);
            Assert.False(Replay(rec, 1300.0));
            Assert.False(Replay(rec, 1300.0, cycle: 0));
            Assert.True(Replay(rec, 1300.0, cycle: 1));
        }

        [Fact]
        public void BothSpawnControls_AskTheRule()
        {
            string root = Path.Combine(ProjectRoot(), "Source", "Parsek", "Controllers");
            string flight = SourceTextCache.ReadAllText(Path.Combine(root, "ParsekFlightSpawnHost.cs"));
            string station = SourceTextCache.ReadAllText(Path.Combine(root, "ParsekTrackingStation.cs"));
            Assert.Contains("GhostPlaybackLogic.IsLoopReplay(", flight);
            Assert.Contains("GhostPlaybackLogic.IsLoopReplay(", station);
            int press = station.IndexOf("private void MaterializeSelectedGhost(", System.StringComparison.Ordinal);
            int check = station.IndexOf("IsLoopReplaySelection(", press, System.StringComparison.Ordinal);
            int jump = station.IndexOf("ExecuteForwardJump(", press, System.StringComparison.Ordinal);
            Assert.True(press >= 0 && check > press && check < jump);
        }

        private static string ProjectRoot()
            => Path.GetFullPath(Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
    }
}
