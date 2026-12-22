using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek.Patches;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The flight map ghost marker menu (owner ruling 2026-11-29): which marker click opens it,
    /// what its Watch entry reads (the ProtoVessel ghost menu's own resolution), when it closes,
    /// and the shared popup rules it takes from the Tracking Station ghost popup.
    /// </summary>
    public class FlightGhostMarkerMenuTests
    {
        // ------------------------------------------------------------ which click opens it

        [Theory]
        [InlineData(0, 3, "rec-a", "rec-a", true)]          // left click on a recording's marker
        [InlineData(0, 3, "rec-a", "rec-a#2", true)]        // an overlap instance marker
        [InlineData(1, 3, "rec-a", "rec-a", false)]         // right click stays the sticky label
        [InlineData(2, 3, "rec-a", "rec-a", false)]         // middle click passes through
        [InlineData(0, -1, null, "preview", false)]         // the manual preview ghost
        [InlineData(0, 3, null, "rec-a", false)]            // index past the committed list
        [InlineData(0, 3, "", "rec-a", false)]
        [InlineData(0, 3, "rec-a", null, false)]            // no marker key
        [InlineData(0, 3, "rec-a", "", false)]
        public void ShouldOpenGhostMarkerMenu_LeftClickOnARecordingMarkerOnly(
            int button, int recordingIndex, string recordingId, string markerKey, bool expected)
        {
            Assert.Equal(expected, ParsekFlightMapMarkers.ShouldOpenGhostMarkerMenu(
                recordingIndex, recordingId, markerKey, button));
        }

        // ------------------------------------------------------------ the Watch entry

        // The menu resolves exactly as the ProtoVessel ghost menu does (toggle = true), so each
        // marker state reads the same label, enabled state and hover reason there and here.
        [Theory]
        // a flying ghost the near or far watch takes
        [InlineData(4, -1, true, true, true, null, "Watch", true, "")]
        // the ghost being watched: click to stop
        [InlineData(4, 4, true, true, true, null, "Stop Watching", true, "")]
        // a ghost-less marker (no live ghost state): inactive
        [InlineData(4, -1, false, true, true, null, "Watch (Inactive)", false, "")]
        // the far watch refuses: plain Watch, greyed with the far refusal
        [InlineData(4, -1, true, true, false, "Your ship must be landed", "Watch", false,
            "Your ship must be landed")]
        // out of range with no far reason
        [InlineData(4, -1, true, true, false, null, "Watch", false,
            GhostMapWatchHelper.TooFarReasonText)]
        // another body with no far watch available
        [InlineData(4, -1, true, false, false, null, "Watch", false,
            GhostMapWatchHelper.OtherBodyReasonText)]
        public void WatchEntry_ReadsTheProtoVesselMenusResolution(
            int recordingIndex, int watchedIndex, bool hasActiveGhost, bool bodyWatchable,
            bool inRange, string farRefusal,
            string expectedLabel, bool expectedEnabled, string expectedReason)
        {
            GhostMapWatchAction action = GhostMapWatchHelper.ResolveWatchAction(
                recordingIndex, watchedIndex, hasActiveGhost, bodyWatchable, inRange,
                toggleIfAlreadyWatching: true);

            Assert.Equal(expectedLabel, GhostMapWatchHelper.GetWatchButtonLabel(action));
            Assert.Equal(expectedEnabled, GhostMapWatchHelper.IsWatchActionEnabled(action));
            Assert.Equal(expectedReason, GhostMapWatchHelper.GetWatchButtonReason(action, farRefusal));

            string opened = ParsekFlightMapMarkers.FormatGhostMarkerMenuOpenedLine(
                "Mun Hopper", recordingIndex, "rec-a", "rec-a", action);
            Assert.Contains("Ghost marker menu opened:", opened);
            Assert.Contains("watch=" + action, opened);
            Assert.Contains("label='" + expectedLabel + "'", opened);
        }

        [Fact]
        public void WatchPressedLine_CarriesTheResolvedAction()
        {
            string line = ParsekFlightMapMarkers.FormatGhostMarkerMenuWatchPressedLine(
                "Mun Hopper", 7, "rec-b", GhostMapWatchAction.Start);
            Assert.Equal(
                "Ghost marker menu Watch pressed: ghost='Mun Hopper' rec=7 recId=rec-b action=Start",
                line);
        }

        [Fact]
        public void MenuSource_ReadsTheSameWatchHelperAsTheProtoVesselMenu()
        {
            string src = StripComments(ReadSource("Controllers", "ParsekFlightMapMarkers.GhostMenu.cs"));
            Assert.Contains("GhostMapWatchHelper.ResolveLiveWatchAction(", src);
            Assert.Contains("toggleIfAlreadyWatching: true, out farRefusal", src);
            Assert.Contains("GhostMapWatchHelper.GetWatchButtonLabel(", src);
            Assert.Contains("GhostMapWatchHelper.GetWatchButtonReason(", src);
            Assert.Contains("GhostMapWatchHelper.IsWatchActionEnabled(", src);
            Assert.Contains("GhostMapWatchHelper.HandleWatchRequest(", src);
            Assert.Contains("\"ParsekFlightGhostMarkerMenu\"", src);

            // The ProtoVessel menu reads the same calls with the same toggle.
            string patch = StripComments(ReadSource("Patches", "GhostVesselLoadPatch.cs"));
            Assert.Contains("ParsekFlight.Instance, recIndex, toggleIfAlreadyWatching: true, out farRefusal", patch);
        }

        // ------------------------------------------------------------ dismissal

        [Theory]
        [InlineData(true, true, false, true, 0, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.PauseMenu)]
        [InlineData(false, false, false, true, 0, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.MapClosed)]
        [InlineData(false, true, true, true, 0, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.Escape)]
        [InlineData(false, true, false, false, 0, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.RecordingMoved)]
        [InlineData(false, true, false, true, 11, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.GhostGone)]
        [InlineData(false, true, false, true, 10, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.None)]   // boundary: still drawn recently
        [InlineData(false, true, false, true, 1, (int)GhostMarkerPopup.OutsideClickResult.Dismiss,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.OutsideClick)]
        [InlineData(false, true, false, true, 1, (int)GhostMarkerPopup.OutsideClickResult.InsideIgnored,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.None)]   // a press on its own button
        [InlineData(false, true, false, true, 0, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.None)]
        // order: the pause menu outranks every other reason
        [InlineData(true, false, true, false, 99, (int)GhostMarkerPopup.OutsideClickResult.Dismiss,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.PauseMenu)]
        // the map closing outranks a lost marker (markers stop drawing when the map closes)
        [InlineData(false, false, false, true, 99, (int)GhostMarkerPopup.OutsideClickResult.None,
            (int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.MapClosed)]
        public void DecideGhostMarkerMenuDismiss_MirrorsTheTrackingStationRulesPlusTheMap(
            bool pauseMenuOpen, bool mapOpen, bool escape, bool recordingStillThere,
            int framesSinceMarkerDrawn, int click, int expected)
        {
            Assert.Equal(
                (ParsekFlightMapMarkers.GhostMarkerMenuDismissReason)expected,
                ParsekFlightMapMarkers.DecideGhostMarkerMenuDismiss(
                    pauseMenuOpen, mapOpen, escape, recordingStillThere, framesSinceMarkerDrawn,
                    (GhostMarkerPopup.OutsideClickResult)click));
        }

        [Theory]
        [InlineData((int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.PauseMenu, "pause-menu-open")]
        [InlineData((int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.MapClosed, "map-closed")]
        [InlineData((int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.Escape, "escape")]
        [InlineData((int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.RecordingMoved, "recording-moved")]
        [InlineData((int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.GhostGone, "ghost-gone")]
        [InlineData((int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.OutsideClick, "outside-click")]
        [InlineData((int)ParsekFlightMapMarkers.GhostMarkerMenuDismissReason.None, "none")]
        public void DismissReasonTokens(int reason, string token)
        {
            Assert.Equal(token, ParsekFlightMapMarkers.FormatGhostMarkerMenuDismissReason(
                (ParsekFlightMapMarkers.GhostMarkerMenuDismissReason)reason));
        }

        [Fact]
        public void IsGhostMarkerMenuRecordingStillAt_ChecksTheSlotStillHoldsTheRecording()
        {
            var committed = new List<Recording>
            {
                new Recording { RecordingId = "rec-a" },
                new Recording { RecordingId = "rec-b" },
                null,
            };
            Assert.True(ParsekFlightMapMarkers.IsGhostMarkerMenuRecordingStillAt(committed, 1, "rec-b"));
            // a mid-list insert shifted it
            Assert.False(ParsekFlightMapMarkers.IsGhostMarkerMenuRecordingStillAt(committed, 0, "rec-b"));
            Assert.False(ParsekFlightMapMarkers.IsGhostMarkerMenuRecordingStillAt(committed, 2, "rec-b"));
            Assert.False(ParsekFlightMapMarkers.IsGhostMarkerMenuRecordingStillAt(committed, 3, "rec-b"));
            Assert.False(ParsekFlightMapMarkers.IsGhostMarkerMenuRecordingStillAt(committed, -1, "rec-b"));
            Assert.False(ParsekFlightMapMarkers.IsGhostMarkerMenuRecordingStillAt(committed, 1, null));
            Assert.False(ParsekFlightMapMarkers.IsGhostMarkerMenuRecordingStillAt(null, 1, "rec-b"));
        }

        // ------------------------------------------------------------ the shared popup

        [Theory]
        [InlineData(10, true, false, (int)GhostMarkerPopup.OutsideClickResult.Dismiss)]
        [InlineData(10, true, true, (int)GhostMarkerPopup.OutsideClickResult.InsideIgnored)]
        [InlineData(10, false, false, (int)GhostMarkerPopup.OutsideClickResult.None)]
        [InlineData(10, false, true, (int)GhostMarkerPopup.OutsideClickResult.None)]
        [InlineData(5, true, false, (int)GhostMarkerPopup.OutsideClickResult.Dismiss)]
        [InlineData(4, true, false, (int)GhostMarkerPopup.OutsideClickResult.None)]   // the opening press
        [InlineData(4, true, true, (int)GhostMarkerPopup.OutsideClickResult.None)]
        [InlineData(0, true, false, (int)GhostMarkerPopup.OutsideClickResult.None)]
        public void ClassifyOutsideClick_DismissesOnAFreshArmedOutsidePressOnly(
            int framesSinceOpen, bool freshClick, bool mouseOverPopup, int expected)
        {
            Assert.Equal((GhostMarkerPopup.OutsideClickResult)expected,
                GhostMarkerPopup.ClassifyOutsideClick(framesSinceOpen, freshClick, mouseOverPopup));
        }

        [Theory]
        [InlineData(EventType.MouseDown, true)]
        [InlineData(EventType.MouseUp, true)]
        [InlineData(EventType.Repaint, false)]
        [InlineData(EventType.Layout, false)]
        [InlineData(EventType.MouseDrag, false)]
        public void IsMarkerClickEvent_PressAndReleaseOnly(EventType type, bool expected)
        {
            Assert.Equal(expected, GhostMarkerPopup.IsMarkerClickEvent(type));
        }

        [Fact]
        public void BothGhostPopupsSpawnThroughTheSharedHelper()
        {
            string ts = StripComments(ReadSource("Controllers", "ParsekTrackingStation.cs"));
            string menu = StripComments(ReadSource("Controllers", "ParsekFlightMapMarkers.GhostMenu.cs"));
            string shared = StripComments(ReadSource("Controllers", "GhostMarkerPopup.cs"));

            Assert.DoesNotContain("PopupDialog.SpawnPopupDialog(", ts);
            Assert.DoesNotContain("PopupDialog.SpawnPopupDialog(", menu);
            Assert.Contains("ghostPopup.Show(", ts);
            Assert.Contains("ghostMarkerMenu.Show(", menu);
            Assert.Contains("PopupDialog.SpawnPopupDialog(", shared);
            Assert.Contains("ghostMarkerMenu.PollOutsideClick()", menu);
            Assert.Contains("ghostPopup.PollOutsideClick()", ts);
        }

        [Fact]
        public void FlightHostDrivesAndTearsDownTheMenu()
        {
            string flight = StripComments(ReadSource("Controllers", "ParsekFlight.cs"));
            int lateUpdate = flight.IndexOf("void LateUpdate()", StringComparison.Ordinal);
            Assert.True(lateUpdate >= 0);
            int tick = flight.IndexOf("mapMarkers?.TickGhostMarkerMenu();", lateUpdate, StringComparison.Ordinal);
            Assert.True(tick > lateUpdate, "LateUpdate must tick the ghost marker menu");

            int sceneChange = flight.IndexOf("void OnSceneChangeRequested(GameScenes scene)", StringComparison.Ordinal);
            Assert.True(sceneChange >= 0);
            int dismiss = flight.IndexOf("mapMarkers?.DismissGhostMarkerMenu(\"scene-change\");",
                sceneChange, StringComparison.Ordinal);
            Assert.True(dismiss > sceneChange, "a scene change must close the ghost marker menu");

            string markers = StripComments(ReadSource("Controllers", "ParsekFlightMapMarkers.cs"));
            int draw = markers.IndexOf("public void DrawMapMarkers(int parsekWindowUnderPress = -1)", StringComparison.Ordinal);
            Assert.True(draw >= 0, "DrawMapMarkers signature moved");
            int block = markers.IndexOf("IsMarkerClickBlockedByGhostMarkerMenu()", draw, StringComparison.Ordinal);
            int windowBlock = markers.IndexOf("IsMarkerClickBlockedByParsekWindow(parsekWindowUnderPress)", draw, StringComparison.Ordinal);
            int firstStatement = markers.IndexOf("bool isMapView", draw, StringComparison.Ordinal);
            Assert.True(block > draw && block < firstStatement,
                "the click-through block must run before the marker pass draws anything");
            Assert.True(windowBlock > draw && windowBlock < firstStatement,
                "the Parsek-window press block must run before the marker pass draws anything");

            // The host hands the pass the Parsek window under a MouseDown, read before any
            // window of this pass draws.
            int onGui = flight.IndexOf("void OnGUI()", StringComparison.Ordinal);
            Assert.True(onGui >= 0);
            int lookup = flight.IndexOf("ParsekUiScale.DrawnWindowIdAt(guiEvent.mousePosition)", onGui, StringComparison.Ordinal);
            int pass = flight.IndexOf("mapMarkers.DrawMapMarkers(parsekWindowUnderPress);", onGui, StringComparison.Ordinal);
            int windows = flight.IndexOf("DrawFlightWindows();", onGui, StringComparison.Ordinal);
            Assert.True(lookup > onGui && pass > lookup && windows > pass,
                "the window lookup must feed the marker pass, which runs before the windows draw");
        }

        // ------------------------------------------------------------ presses over Parsek windows

        [Theory]
        [InlineData(EventType.MouseDown, 3, true)]
        [InlineData(EventType.MouseDown, 0, true)]
        [InlineData(EventType.MouseDown, -1, false)]   // no Parsek window under the press
        [InlineData(EventType.MouseUp, 3, false)]      // the pass acts on presses only
        [InlineData(EventType.Repaint, 3, false)]      // drawing is never blocked
        [InlineData(EventType.Layout, 3, false)]
        [InlineData(EventType.MouseDrag, 3, false)]
        public void ShouldSkipMarkerClickOverParsekWindow_PressOverAWindowOnly(
            EventType type, int windowId, bool expected)
        {
            Assert.Equal(expected,
                ParsekFlightMapMarkers.ShouldSkipMarkerClickOverParsekWindow(type, windowId));
        }

        // ------------------------------------------------------------ the Watch press re-check

        [Fact]
        public void WatchPress_RechecksTheSlotBeforeWatching()
        {
            string menu = StripComments(ReadSource("Controllers", "ParsekFlightMapMarkers.GhostMenu.cs"));
            int recheck = menu.IndexOf(
                "IsGhostMarkerMenuRecordingStillAt(RecordingStore.CommittedRecordings, recIndex, recId)",
                StringComparison.Ordinal);
            int refused = menu.IndexOf("FormatGhostMarkerMenuWatchRefusedLine(", recheck, StringComparison.Ordinal);
            int watch = menu.IndexOf("GhostMapWatchHelper.HandleWatchRequest(", StringComparison.Ordinal);
            Assert.True(recheck >= 0, "the Watch press must re-check the committed slot");
            Assert.True(refused > recheck && watch > refused,
                "a moved slot must close the menu before the press can watch");
        }

        [Fact]
        public void WatchRefusedLine_NamesTheReasonAndTheRecording()
        {
            string line = ParsekFlightMapMarkers.FormatGhostMarkerMenuWatchRefusedLine("Kerbal X", 4, "rec-a");
            Assert.Contains("Ghost marker menu closed: reason=recording-moved-at-press", line);
            Assert.Contains("ghost='Kerbal X' rec=4 recId=rec-a", line);
            Assert.Contains("nothing watched", line);
            Assert.Contains("ghost='(null)'", ParsekFlightMapMarkers.FormatGhostMarkerMenuWatchRefusedLine(null, -1, null));
        }

        private static string ReadSource(string folder, string file)
        {
            string path = Path.Combine(ResolveRepoRoot(), "Source", "Parsek", folder, file);
            Assert.True(File.Exists(path), "source moved: " + path);
            return File.ReadAllText(path);
        }

        private static string StripComments(string src)
        {
            src = Regex.Replace(src, @"/\*.*?\*/", " ", RegexOptions.Singleline);
            return Regex.Replace(src, @"//[^\n]*", " ");
        }

        private static string ResolveRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts"))
                    && Directory.Exists(Path.Combine(dir, "Source")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException(
                "Could not locate repo root from " + AppContext.BaseDirectory);
        }
    }
}
