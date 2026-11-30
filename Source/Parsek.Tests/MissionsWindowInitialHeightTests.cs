using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Missions window's first-open height (RecordingsTableUI.ComputeInitialWindowHeight):
    /// twice the main window's height in FLIGHT, four times elsewhere, cut to the room left
    /// on screen below the window's top, never below the resize minimum.
    /// </summary>
    public class MissionsWindowInitialHeightTests
    {
        [Fact]
        public void Flight_OpensAtTwiceTheMainWindowHeight()
        {
            Assert.Equal(700f, RecordingsTableUI.ComputeInitialWindowHeight(350f, true, 100f, 1080f));
        }

        [Fact]
        public void OutsideFlight_OpensAtFourTimesTheMainWindowHeight()
        {
            Assert.Equal(800f, RecordingsTableUI.ComputeInitialWindowHeight(200f, false, 100f, 1080f));
        }

        [Fact]
        public void TallerThanTheScreen_IsCutToTheRoomBelowTheTop()
        {
            // 1080p at UI Scale 1.2 is 900 scaled-root units tall.
            float h = RecordingsTableUI.ComputeInitialWindowHeight(300f, false, 100f, 900f);
            Assert.Equal(900f - 100f - RecordingsTableUI.InitialWindowScreenBottomMargin, h);
        }

        [Fact]
        public void NeverBelowTheResizeMinimum()
        {
            Assert.Equal(RecordingsTableUI.MinWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(10f, true, 100f, 1080f));
            Assert.Equal(RecordingsTableUI.MinWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(300f, true, 850f, 900f));
        }

        [Fact]
        public void UnknownScreen_SkipsTheCut()
        {
            Assert.Equal(1200f, RecordingsTableUI.ComputeInitialWindowHeight(300f, false, 100f, 0f));
        }
    }
}
