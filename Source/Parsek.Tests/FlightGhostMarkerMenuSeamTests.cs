using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The seam ops that drive the flight map ghost marker menu (todo MAP-MARKER-GHOST-MENU):
    /// <c>FarWatch op=markermenu</c> opens it with one left click on the ghost's marker through
    /// the marker's own click handler, <c>op=markerwatch</c> presses its Watch entry through the
    /// live button's callback. The pure halves, and the source wiring that keeps the seam click
    /// on the player's path.
    /// </summary>
    public class FlightGhostMarkerMenuSeamTests
    {
        // ------------------------------------------------------------ the parse

        [Theory]
        [InlineData("1", null, null, 1)]
        [InlineData(null, "t", null, -1)]
        [InlineData(null, null, "rec-a", -1)]
        public void Parse_MarkerMenu_TakesOneTarget(string index, string tree, string rec, int expectedIndex)
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("markermenu", index, tree, null, null, rec, null,
                out TestCommandFarWatch.Args a));
            Assert.Equal(FarWatchOp.MarkerMenu, a.Op);
            Assert.Equal(expectedIndex, a.Index);
            Assert.Equal(tree, a.Tree);
            Assert.Equal(rec, a.Rec);
        }

        [Theory]
        [InlineData(null, null, null, null, null, null, "target-missing")]
        [InlineData("1", "t", null, null, null, null, "target-ambiguous")]
        [InlineData("x", null, null, null, null, null, "index-invalid")]
        [InlineData("1", null, null, "follow", null, null, "marker-arg-unread")]
        [InlineData("1", null, null, null, "map", null, "marker-arg-unread")]
        [InlineData("1", null, null, null, null, "5", "marker-arg-unread")]
        public void Parse_MarkerMenu_Refusals(string index, string tree, string rec, string mode, string via,
            string dt, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.TryParseArgs("markermenu", index, tree, mode, via, rec, dt, out _));
        }

        [Theory]
        [InlineData(null, null, null, null, null)]
        [InlineData("1", null, null, null, "marker-arg-unread")]
        [InlineData(null, "t", null, null, "marker-arg-unread")]
        [InlineData(null, null, "r", null, "marker-arg-unread")]
        [InlineData(null, null, null, "hold", "marker-arg-unread")]
        public void Parse_MarkerWatch_TakesNothing(string index, string tree, string rec, string mode, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.TryParseArgs("markerwatch", index, tree, mode, null, rec, null,
                out TestCommandFarWatch.Args a));
            if (expected == null)
                Assert.Equal(FarWatchOp.MarkerWatch, a.Op);
        }

        [Fact]
        public void OpTable_NamesTheMarkerOps()
        {
            Assert.Contains("markermenu", TestCommandFarWatch.OpValues);
            Assert.Contains("markerwatch", TestCommandFarWatch.OpValues);
            Assert.True(TestCommandFarWatch.MarkerMenuBudgetSeconds < TestCommandFarWatch.BudgetSeconds);
        }

        // ------------------------------------------------------------ the open completion

        [Theory]
        // the menu stands for the ghost: OK, whatever else
        [InlineData(true, false, true, 0.1, (int)MarkerMenuCompletion.Opened)]
        [InlineData(false, false, true, 99.0, (int)MarkerMenuCompletion.Opened)]
        // waiting for the marker to draw
        [InlineData(true, true, false, 1.0, (int)MarkerMenuCompletion.KeepWaiting)]
        // the map closed under the wait
        [InlineData(false, true, false, 1.0, (int)MarkerMenuCompletion.MapClosed)]
        // the click ran and opened no menu for the ghost
        [InlineData(true, false, false, 0.1, (int)MarkerMenuCompletion.NotOpened)]
        // the marker never drew
        [InlineData(true, true, false, 10.0, (int)MarkerMenuCompletion.NotDrawn)]
        [InlineData(true, true, false, 9.9, (int)MarkerMenuCompletion.KeepWaiting)]
        public void DecideMarkerMenuCompletion(bool mapOpen, bool armed, bool openForTarget, double elapsed, int expected)
        {
            Assert.Equal((MarkerMenuCompletion)expected, TestCommandFarWatch.DecideMarkerMenuCompletion(
                mapOpen, armed, openForTarget, elapsed, TestCommandFarWatch.MarkerMenuBudgetSeconds));
        }

        // ------------------------------------------------------------ the press

        [Theory]
        [InlineData(true, "Watch", "", null)]
        [InlineData(true, "Stop Watching", null, null)]
        [InlineData(false, "Watch", "Your ship must be landed", "marker-entry-refused:Your ship must be landed")]
        [InlineData(false, "Watch (Inactive)", "", "marker-entry-refused:Watch (Inactive)")]
        [InlineData(false, null, null, "marker-entry-refused:(none)")]
        public void MarkerEntryRefusal_OnlyAnEnabledEntryIsPressed(bool enabled, string label, string reason, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.MarkerEntryRefusal(enabled, label, reason));
        }

        [Fact]
        public void MarkerMenuPayload_NamesTheGhostAndTheEntry()
        {
            List<KeyValuePair<string, string>> p = TestCommandFarWatch.BuildMarkerMenuPayload(
                3, "rec-a", "Kerbal X", "Watch", true, "");
            Assert.Equal("index=3 recId=rec-a ghost=Kerbal X label=Watch enabled=true reason=none",
                TestCommandFarWatch.FormatPayload(p));
            Assert.Equal("index=-1 recId=none ghost=none label=none enabled=false reason=none",
                TestCommandFarWatch.FormatPayload(
                    TestCommandFarWatch.BuildMarkerMenuPayload(-1, null, null, null, false, null)));
        }

        // ------------------------------------------------------------ the marker-side click

        [Theory]
        [InlineData(4, 4, EventType.Repaint, true)]
        [InlineData(4, 4, EventType.Layout, false)]      // one click per arm: the Repaint pass only
        [InlineData(4, 4, EventType.MouseDown, false)]
        [InlineData(4, 5, EventType.Repaint, false)]     // another ghost's marker
        [InlineData(-1, -1, EventType.Repaint, false)]   // not armed (the preview passes -1 too)
        [InlineData(-1, 4, EventType.Repaint, false)]
        public void ShouldRunSeamGhostMarkerClick_TheArmedMarkerOnRepaintOnly(
            int armed, int recordingIndex, EventType type, bool expected)
        {
            Assert.Equal(expected, ParsekFlightMapMarkers.ShouldRunSeamGhostMarkerClick(armed, recordingIndex, type));
        }

        [Fact]
        public void SeamClickLine_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(
                    "Ghost marker seam click: rec=2 key=rec-b label='Kerbal X' screen=(641,360) handled=True",
                    ParsekFlightMapMarkers.FormatSeamGhostMarkerClickLine(2, "rec-b", "Kerbal X", 640.6f, 360.2f, true));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void SeamClick_RunsTheMarkersOwnHandlerInsideTheDrawScope()
        {
            string markers = StripComments(ReadSource("Controllers", "ParsekFlightMapMarkers.cs"));
            int set = markers.IndexOf("drawingMarkerRecordingIndex = recordingIndex;", StringComparison.Ordinal);
            int draw = markers.IndexOf("MapMarkerRenderer.DrawMarkerAtScreen(", set, StringComparison.Ordinal);
            int seam = markers.IndexOf("TryRunSeamGhostMarkerClick(", set, StringComparison.Ordinal);
            int reset = markers.IndexOf("drawingMarkerRecordingIndex = -1;", set, StringComparison.Ordinal);
            Assert.True(set >= 0 && draw > set && seam > draw && reset > seam,
                "the seam click must run after the marker draws and before the drawing scope resets");

            string menu = StripComments(ReadSource("Controllers", "ParsekFlightMapMarkers.GhostMenu.cs"));
            int body = menu.IndexOf("private void TryRunSeamGhostMarkerClick(", StringComparison.Ordinal);
            Assert.True(body >= 0, "TryRunSeamGhostMarkerClick moved");
            int handler = menu.IndexOf("GhostMarkerClickHandlerFor(recordingIndex)", body, StringComparison.Ordinal);
            int context = menu.IndexOf("new MapMarkerRenderer.MarkerClickContext(markerKey, label, 0, screenPos)",
                body, StringComparison.Ordinal);
            Assert.True(handler > body && context > handler,
                "the seam click must call the cached marker click handler with a left click");
            // The handler is the one that decides and opens: the seam never opens the menu itself.
            int openCalls = Regex.Matches(menu, @"\bOpenGhostMarkerMenu\(").Count;
            Assert.Equal(2, openCalls); // the declaration and the click handler's call

            string seam2 = StripComments(ReadSource("TestCommands", "ParsekTestCommandAddon.FarWatch.cs"));
            Assert.Contains("markers.ArmSeamGhostMarkerClick(index);", seam2);
            Assert.Contains("DialogGuiButtonOptionSelectedMethod.Invoke(button, null);", seam2);
            Assert.DoesNotContain("HandleWatchRequest(null", seam2);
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
