using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    // WATCH-EXIT-LINE-RAW-VESSEL-NAME: the watch-exit line names the vessel the camera
    // returns to through the localizer, so a stock craft's "#autoLOC_..." key reads as
    // its name in game. Headless the localizer is absent and the key passes through.
    [Collection("Sequential")]
    public class WatchExitTargetNameTests : IDisposable
    {
        public WatchExitTargetNameTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void SavedCameraVessel_NameWins()
        {
            Assert.Equal("Ship A",
                WatchModeController.ResolveWatchExitTargetName(true, "Ship A", "Ship B"));
        }

        [Fact]
        public void NoSavedCameraVessel_ActiveVesselName()
        {
            Assert.Equal("Ship B",
                WatchModeController.ResolveWatchExitTargetName(false, null, "Ship B"));
        }

        [Fact]
        public void NoVesselAtAll_Unknown()
        {
            Assert.Equal("unknown",
                WatchModeController.ResolveWatchExitTargetName(false, null, null));
        }

        [Fact]
        public void LocalizationKey_GoesThroughTheLocalizer_FallsBackHeadless()
        {
            Assert.Equal("#autoLOC_501224",
                WatchModeController.ResolveWatchExitTargetName(true, "#autoLOC_501224", "Ship B"));
        }

        [Fact]
        public void ExitLine_ReadsTheResolvedName()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "WatchModeController.cs");
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int exit = src.IndexOf("private void RestoreCameraAfterWatchExit(", StringComparison.Ordinal);
            Assert.True(exit >= 0);
            int line = src.IndexOf("Exiting watch mode for recording #", exit, StringComparison.Ordinal);
            Assert.True(line > exit);
            string body = src.Substring(exit, line - exit);
            Assert.Contains("ResolveWatchExitTargetName(", body);
            Assert.DoesNotContain("? savedCameraVessel.vesselName", body);
        }
    }
}
