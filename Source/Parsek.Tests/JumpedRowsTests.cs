using Xunit;

namespace Parsek.Tests
{
    /// <summary>The rows of Real Spawn Control over a time jump (lane RSC-7, 2026-12-31_2026: the window closed
    /// itself a second after a Warp).</summary>
    public class JumpedRowsTests
    {
        private static NearbySpawnCandidate[] Rows(params string[] ids)
        {
            var rows = new NearbySpawnCandidate[ids.Length];
            for (int i = 0; i < ids.Length; i++)
                rows[i] = new NearbySpawnCandidate { recordingId = ids[i] };
            return rows;
        }

        // The flight: 88.6 m from the station before and after a jump of 278 s, a seventh of an orbit. The old
        // sample reads as a ghost flying past.
        [Fact]
        public void ASampleFromBeforeAJump_ReadsAsAGhostFlyingPast()
        {
            double turn = 2.0 * System.Math.PI * 278.0 / 1970.0;
            var before = new Vector3d(88.6, 0.0, 0.0);
            var after = new Vector3d(88.6 * System.Math.Cos(turn), 0.0, 88.6 * System.Math.Sin(turn));
            double speed = SelectiveSpawnUI.ComputeRelativeSpeed(
                Vector3d.zero, after, Vector3d.zero, before, 1.94f, 0.5f, 5f);
            Assert.True(speed > ParsekFlight.MaxListRelativeSpeed, speed.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        [Fact]
        public void OneJump_IsSeenOnce_AndNoneIsNone()
        {
            var rows = new JumpedRows();
            Assert.False(rows.IsNewJump(int.MinValue));
            Assert.True(rows.IsNewJump(8840));
            rows.Begin(8840, 10f, Rows("a"));
            Assert.False(rows.IsNewJump(8840));
            Assert.True(rows.IsNewJump(9000));
            // A new scene forgets the last jump, and that is no jump.
            Assert.False(rows.IsNewJump(int.MinValue));
        }

        [Fact]
        public void ACarriedRow_StaysUntilItsSpeedIsMeasured()
        {
            var rows = new JumpedRows();
            rows.Begin(1, 10f, Rows("station", "tug", null));
            Assert.Equal(2, rows.Count);
            Assert.True(rows.Keeps("station"));
            Assert.False(rows.Keeps("stranger"));
            Assert.False(rows.Keeps(null));
            rows.Measured("station");
            Assert.False(rows.Keeps("station"));
            Assert.True(rows.Waiting);
            rows.Measured("tug");
            Assert.False(rows.Waiting);
        }

        [Fact]
        public void OnlyWhileRowsAreCarried_RailsAndPhysicsAreNotCompared()
        {
            var rows = new JumpedRows();
            Assert.True(rows.CanCompare(true, false));
            rows.Begin(1, 10f, Rows("station"));
            Assert.False(rows.CanCompare(true, false));
            Assert.False(rows.CanCompare(false, true));
            Assert.True(rows.CanCompare(true, true));
            Assert.True(rows.CanCompare(false, false));
        }

        [Fact]
        public void ARowThatIsGone_EndsAfterTheGrace()
        {
            var rows = new JumpedRows();
            rows.Begin(1, 10f, Rows("station", "tug"));
            rows.KeepOnly(Rows("tug"), 10.6f);
            Assert.True(rows.Keeps("station"));
            rows.KeepOnly(Rows("tug"), 13.1f);
            Assert.False(rows.Keeps("station"));
            Assert.True(rows.Keeps("tug"));
            rows.KeepOnly(Rows(), 14f);
            Assert.False(rows.Waiting);
        }

        [Fact]
        public void TheWindow_StaysOpenWhileRowsAreCarried()
        {
            Assert.Equal("zero-candidates", SpawnControlUI.ResolveAutoCloseReason(true, true, 0));
            Assert.Null(SpawnControlUI.ResolveAutoCloseReason(true, true, 0, rowsSettling: true));
            Assert.Equal("not-in-flight", SpawnControlUI.ResolveAutoCloseReason(false, true, 0, rowsSettling: true));
        }
    }
}
