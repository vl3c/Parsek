using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure halves of the watch's screen marker diagnostic (todo REWATCH-MARKER-OVER-KERBAL).
    /// </summary>
    public class ScreenMarkerProbeTests
    {
        // The reported marker: 19 x 20 px with its lower tip on the point it is stuck to.
        [Fact]
        public void Near_MarkerStandingOnThePoint_IsListed()
        {
            Assert.True(WatchModeController.IsScreenMarkerNear(950f, 540f, 969f, 560f, 960f, 540f));
        }

        [Fact]
        public void Near_LabelAFewPixelsOff_IsListed_FarOneIsNot()
        {
            Assert.True(WatchModeController.IsScreenMarkerNear(990f, 540f, 1009f, 560f, 960f, 540f));
            Assert.False(WatchModeController.IsScreenMarkerNear(1001f, 540f, 1020f, 560f, 960f, 540f));
            Assert.False(WatchModeController.IsScreenMarkerNear(950f, 581f, 969f, 600f, 960f, 540f));
        }

        // A full-screen panel holds every point; it is not a marker.
        [Fact]
        public void Near_PanelOrEmptyRect_IsNotListed()
        {
            Assert.False(WatchModeController.IsScreenMarkerNear(0f, 0f, 1920f, 1080f, 960f, 540f));
            Assert.False(WatchModeController.IsScreenMarkerNear(940f, 540f, 1005f, 550f, 960f, 540f));
            Assert.False(WatchModeController.IsScreenMarkerNear(960f, 540f, 960f, 540f, 960f, 540f));
        }

        [Fact]
        public void Near_NonFiniteInput_IsNotListed()
        {
            Assert.False(WatchModeController.IsScreenMarkerNear(950f, 540f, 969f, 560f, float.NaN, 540f));
            Assert.False(WatchModeController.IsScreenMarkerNear(float.NaN, 540f, 969f, 560f, 960f, 540f));
        }

        [Fact]
        public void Format_NamesTheOwnerAndTheRect()
        {
            string marker = WatchModeController.FormatScreenMarker("Image", "labels/label/icon", "tri", null,
                "MainCanvas", 950f, 540f, 969f, 560f, "182,182,182,255");
            Assert.Equal("[Image path=labels/label/icon sprite=tri owner=none canvas=MainCanvas "
                + "rect=(950,540)-(969,560) color=182,182,182,255]", marker);
            Assert.Equal("Screen marker probe: watched=#506 ghostScreen=(1,2,3) centre=(4,5,0) graphics=812 "
                + "near=0 ms=0.25 none",
                WatchModeController.FormatScreenMarkerProbe(506, "(1,2,3)", "(4,5,0)", 812, 0, "", 0.25));
        }
    }
}
