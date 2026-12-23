using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// WATCH-MAP-ZOOMS-OUT-AT-SOI: a map focus move the player did not ask for keeps the zoom
    /// (stock's SetTarget widens it to half the target's semi-major axis).
    /// </summary>
    public class MapCameraZoomTests
    {
        [Theory]
        // catches: the hand-over to the solar leg pushing the camera out to half a solar orbit
        [InlineData(true, false, 5000f, 150000f, true)]
        // stock changed nothing: nothing to write, no log line
        [InlineData(true, false, 5000f, 5000f, false)]
        // catches: the camera put back inside the planet a dying ghost's focus moved to
        [InlineData(true, true, 5f, 200f, false)]
        // map closed: stock writes the zoom itself when the map opens
        [InlineData(false, false, 5000f, 150000f, false)]
        [InlineData(true, false, float.NaN, 150000f, false)]
        [InlineData(true, false, float.PositiveInfinity, 150000f, false)]
        [InlineData(true, false, 0f, 150000f, false)]
        // a zoom stock would have narrowed is the player's too
        [InlineData(true, false, 9000f, 6000f, true)]
        public void ShouldPutBack(bool mapOpen, bool body, float before, float after, bool expected)
        {
            Assert.Equal(expected, MapCameraZoom.ShouldPutBack(mapOpen, body, before, after));
        }

        [Fact]
        public void KeptLine_NamesBothDistancesInvariantly()
        {
            Assert.Equal(
                "Map zoom kept: distance=5000.5 (the focus move had set 150000.0, was 5000.5) reason=watch-focus-restore",
                MapCameraZoom.FormatKeptLine(5000.5f, 150000f, 5000.5f, "watch-focus-restore"));
        }

        // catches: a far watch start or end with the map open, where stock itself focuses the
        // vessel it switches to.
        [Fact]
        public void ForceSwitch_ReadsTheZoomBeforeTheSwitchAndPutsItBackAfter()
        {
            string src = Read("Controllers", "FarWatchController.cs");
            int start = src.IndexOf("private bool ForceSwitch(Vessel target, string role)", StringComparison.Ordinal);
            int read = src.IndexOf("MapCameraZoom.ReadDistance()", start, StringComparison.Ordinal);
            int force = src.IndexOf("FlightGlobals.ForceSetActiveVessel(target)", start, StringComparison.Ordinal);
            int put = src.IndexOf("MapCameraZoom.PutBack(mapZoom", start, StringComparison.Ordinal);
            Assert.True(start >= 0 && read > start && force > read && put > force);
        }

        // catches: a new automatic focus move that calls stock's SetTarget directly. What is left
        // of direct calls in these files is the player's own: Tab in a rewatch.
        [Theory]
        [InlineData("Controllers", "WatchModeController.cs", 0)]
        [InlineData("Controllers", "WatchModeController.MapFocus.cs", 0)]
        [InlineData("Controllers", "WatchModeController.RewatchTab.cs", 1)]
        [InlineData("Controllers", "ParsekFlight.cs", 0)]
        [InlineData("Ghost", "GhostMapPresence.CameraRetarget.cs", 0)]
        [InlineData("Ghost", "GhostMapPresence.TargetingAndSelection.cs", 0)]
        public void AutomaticFocusMoves_GoThroughTheZoomKeeper(string folder, string file, int direct)
        {
            Assert.Equal(direct, Regex.Matches(Read(folder, file), @"\.SetTarget\(").Count);
        }

        private static string Read(string folder, string file)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(
                Path.Combine(root, "Source", "Parsek", folder, file)));
        }
    }
}
