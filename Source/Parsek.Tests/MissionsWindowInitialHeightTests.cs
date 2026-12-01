using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Missions window's first-open height (RecordingsTableUI.ComputeInitialWindowHeight):
    /// twice the main window's height (DefaultWindowHeight when that is not known), cut to the
    /// room left on screen below the window's top, never below the resize minimum.
    /// </summary>
    public class MissionsWindowInitialHeightTests
    {
        [Fact]
        public void OpensAtTwiceTheMainWindowHeight()
        {
            Assert.Equal(2f, RecordingsTableUI.MainWindowHeightFactor);
            Assert.Equal(640f, RecordingsTableUI.ComputeInitialWindowHeight(320f, 8f, 1080f));
            Assert.Equal(900f, RecordingsTableUI.ComputeInitialWindowHeight(450f, 100f, 1080f));
        }

        [Fact]
        public void UnknownMainHeight_OpensAtTheDefault()
        {
            // The main window's rect reads height 0 on a Layout pass until a fitted pass is seen.
            Assert.Equal(400f, RecordingsTableUI.DefaultWindowHeight);
            Assert.Equal(RecordingsTableUI.DefaultWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(0f, 8f, 900f));
            Assert.Equal(RecordingsTableUI.DefaultWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(0.5f, 8f, 900f));
        }

        [Fact]
        public void TallerThanTheRoom_IsCutToTheRoomBelowTheTop()
        {
            // 1080p at UI Scale 1.2 is 900 scaled-root units tall.
            float h = RecordingsTableUI.ComputeInitialWindowHeight(500f, 8f, 900f);
            Assert.Equal(900f - 8f - RecordingsTableUI.InitialWindowScreenBottomMargin, h);
            h = RecordingsTableUI.ComputeInitialWindowHeight(0f, 600f, 900f);
            Assert.Equal(900f - 600f - RecordingsTableUI.InitialWindowScreenBottomMargin, h);
        }

        [Fact]
        public void NeverBelowTheResizeMinimum()
        {
            Assert.Equal(RecordingsTableUI.MinWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(300f, 850f, 900f));
            Assert.Equal(RecordingsTableUI.MinWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(40f, 8f, 900f));
        }

        [Fact]
        public void UnknownScreen_SkipsTheCut()
        {
            Assert.Equal(1400f, RecordingsTableUI.ComputeInitialWindowHeight(700f, 100f, 0f));
            Assert.Equal(RecordingsTableUI.DefaultWindowHeight,
                RecordingsTableUI.ComputeInitialWindowHeight(0f, 100f, 0f));
        }
    }
}
