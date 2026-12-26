using Xunit;

namespace Parsek.Tests
{
    /// <summary>A ship's place beside its live station between two drawn frames (lane LP-17: the far watch followed the
    /// recorded place, 5.7 to 9.7 km away, until the dock).</summary>
    public class LoopStationSpotTests
    {
        private static LoopStationSpot Drawn(params (double UT, double Metres, int Frame)[] frames)
        {
            var spot = new LoopStationSpot();
            foreach ((double ut, double metres, int frame) in frames)
                spot.Note(7u, "g", new Vector3d(metres, 0, 0), ut, frame);
            return spot;
        }

        [Fact]
        public void BetweenTwoFrames_ThePlaceGoesOnAtTheShipsSpeed()
        {
            LoopStationSpot spot = Drawn((100.00, 50.0, 10), (100.04, 49.9, 11));
            Assert.True(spot.TryRead(100.06, 12, out Vector3d at));
            Assert.Equal(49.85, at.x, 6);
            Assert.True(spot.TryRead(100.04, 11, out at));
            Assert.Equal(49.9, at.x, 6);
        }

        [Fact]
        public void ItIsCarriedOnForOneFrameAtMost()
        {
            LoopStationSpot spot = Drawn((100.0, 50.0, 10), (100.1, 49.0, 11));
            Assert.True(spot.TryRead(900.0, 12, out Vector3d at)); // a jump in time
            Assert.Equal(48.0, at.x, 6);
            Assert.False(spot.TryRead(100.2, 13, out _));
            Assert.False(new LoopStationSpot().TryRead(0.0, 0, out _));
        }

        [Fact]
        public void AGapInTheDrawing_OrAnotherStation_StartsWithoutASpeed()
        {
            LoopStationSpot late = Drawn((100.0, 50.0, 10), (100.1, 49.0, 11), (101.0, 20.0, 20));
            Assert.True(late.TryRead(101.1, 21, out Vector3d at));
            Assert.Equal(20.0, at.x, 6);
            LoopStationSpot other = Drawn((100.0, 50.0, 10), (100.1, 49.0, 11));
            other.Note(8u, "h", new Vector3d(5, 0, 0), 100.2, 12);
            Assert.True(other.TryRead(100.3, 13, out at));
            Assert.Equal((5.0, 8u, "h"), (at.x, other.StationPid, other.StationGuid));
        }

        // A frame drawn twice, or a paused game: the clock stands, the speed is kept.
        [Fact]
        public void AFrameWithoutTime_KeepsTheSpeed()
        {
            LoopStationSpot spot = Drawn((100.0, 50.0, 10), (100.1, 49.0, 11), (100.1, 49.0, 12));
            Assert.True(spot.TryRead(100.2, 13, out Vector3d at));
            Assert.Equal(48.0, at.x, 6);
        }
    }
}
