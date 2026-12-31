using Xunit;

namespace Parsek.Tests
{
    /// <summary>The Missions list opens at its newest mission the first time it is drawn
    /// (<see cref="OpenAtLastBlock"/>); in game: lane MWS-2.</summary>
    [Collection("Sequential")]
    public class OpenAtLastBlockTests
    {
        [Fact]
        public void TheFirstPassStandsAtTheEnd_ThenOnTheBlock_UntilTwoPassesAgree()
        {
            var open = new OpenAtLastBlock();
            Assert.Equal(OpenAtLastBlock.PastTheEnd, open.ScrollY(0f));
            Assert.False(open.Measured(300f));
            Assert.Equal(300f, open.ScrollY(0f));
            Assert.False(open.Measured(345f));      // rows above it wrapped on their second draw
            Assert.Equal(345f, open.ScrollY(300f));
            Assert.True(open.Pending);
            Assert.True(open.Measured(345.2f));
            Assert.False(open.Pending);
        }

        // catches: a list that jumps back to its end after the player has scrolled away.
        [Fact]
        public void OncePlaced_TheScrollIsThePlayers()
        {
            var open = new OpenAtLastBlock();
            open.Measured(300f);
            open.Measured(300f);
            Assert.Equal(12f, open.ScrollY(12f));
            Assert.False(open.Measured(500f));
            Assert.Equal(12f, open.ScrollY(12f));
        }

        [Fact]
        public void ACancelledOne_NeverMovesTheList()
        {
            var open = new OpenAtLastBlock();
            open.Cancel();
            Assert.False(open.Pending);
            Assert.Equal(0f, open.ScrollY(0f));
            Assert.False(open.Measured(300f));
            Assert.Equal(0f, open.ScrollY(0f));
        }

        [Fact]
        public void AFreshMissionsWindow_IsArmed_AndAScrollSetByHandWins()
        {
            ParsekUI ui = ParsekWindowSet.BuildUI(UIMode.KSC);
            try
            {
                MissionsWindowUI missions = ParsekWindowSet.Of(ui).GetMissionsUI();
                Assert.True(missions.OpenAtNewestPendingForTesting);
                missions.ScrollPosForTesting = new UnityEngine.Vector2(0f, 40f);
                Assert.False(missions.OpenAtNewestPendingForTesting);
                Assert.Equal(40f, missions.ScrollPosForTesting.y);
            }
            finally
            {
                ParsekUI.ResetUiComplexityModeForTesting();
            }
        }
    }
}
