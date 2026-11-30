using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Missions window's first-open height (RecordingsTableUI.ComputeInitialWindowHeight):
    /// DefaultWindowHeight, cut to the room left on screen below the window's top, never below
    /// the resize minimum.
    /// </summary>
    public class MissionsWindowInitialHeightTests
    {
        [Fact]
        public void DefaultIsTwiceTheOldContentSizedOpening()
        {
            // The old default collapsed to the content minimum, about 200 units tall.
            Assert.Equal(400f, RecordingsTableUI.DefaultWindowHeight);
        }

        [Fact]
        public void RoomOnScreen_OpensAtTheDefault()
        {
            // 1080p at UI Scale 1.2 is 900 scaled-root units tall.
            Assert.Equal(RecordingsTableUI.DefaultWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(8f, 900f));
            Assert.Equal(RecordingsTableUI.DefaultWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(100f, 1080f));
        }

        [Fact]
        public void LowOnScreen_IsCutToTheRoomBelowTheTop()
        {
            float h = RecordingsTableUI.ComputeInitialWindowHeight(600f, 900f);
            Assert.Equal(900f - 600f - RecordingsTableUI.InitialWindowScreenBottomMargin, h);
        }

        [Fact]
        public void NeverBelowTheResizeMinimum()
        {
            Assert.Equal(RecordingsTableUI.MinWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(850f, 900f));
        }

        [Fact]
        public void UnknownScreen_SkipsTheCut()
        {
            Assert.Equal(RecordingsTableUI.DefaultWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(100f, 0f));
        }
    }
}
