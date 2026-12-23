using Xunit;

namespace Parsek.Tests
{
    /// <summary><see cref="RivalGhostRoom"/> (multiplayer R3W-14).</summary>
    public class RivalGhostRoomTests
    {
        private readonly RivalGhostRoom room = new RivalGhostRoom();

        [Theory]
        [InlineData(0, RivalGhostRoom.MaxGhosts)]
        [InlineData(RivalGhostRoom.MaxGhosts - 1, 1)]
        [InlineData(RivalGhostRoom.MaxGhosts, 0)]
        [InlineData(RivalGhostRoom.MaxGhosts + 50, 0)]
        public void NewGhosts_FillWhatIsLeft_AndNoMore(int built, int fit)
        {
            room.Begin(built);
            for (int i = 0; i < fit; i++)
                Assert.True(room.Take(counted: false));
            Assert.False(room.Take(counted: false));
            Assert.False(room.Take(counted: false));
            Assert.Equal(2, room.Refused);
        }

        [Fact]
        public void AGhostThatStandsOrIsBeingBuilt_StaysInAFullScene_AndTakesNoSecondPlace()
        {
            room.Begin(RivalGhostRoom.MaxGhosts + 1);
            Assert.True(room.Take(counted: true));
            room.Begin(RivalGhostRoom.MaxGhosts - 1);
            Assert.True(room.Take(counted: true));
            Assert.True(room.Take(counted: false));
            Assert.Equal(0, room.Refused);
        }

        [Fact]
        public void TheRoomIsTheLimit_UnlessATestMakesMore()
        {
            Assert.Equal(RivalGhostRoom.MaxGhosts, room.Max);
            room.Max = int.MaxValue;
            room.Begin(RivalGhostRoom.MaxGhosts);
            Assert.True(room.Take(counted: false));
        }

        [Fact]
        public void EachFrameCountsAnew()
        {
            room.Begin(RivalGhostRoom.MaxGhosts);
            Assert.False(room.Take(counted: false));
            room.Begin(0);
            Assert.Equal(0, room.Refused);
            Assert.True(room.Take(counted: false));
        }
    }
}
