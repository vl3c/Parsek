using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A click on a Logistics row outside its buttons (<see cref="RowClickArea"/>).</summary>
    public class RowClickAreaTests
    {
        private static readonly Vector2 P = new Vector2(400f, 300f);

        // The window's rows and detail block, without comments.
        private static string WindowCode()
        {
            string ui = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "UI"));
            return SourceScanText.ReadCode(Path.Combine(ui, LogisticsWindowUISourceFiles.Rows))
                + SourceScanText.ReadCode(Path.Combine(ui, LogisticsWindowUISourceFiles.Detail));
        }

        private static bool Click(RowClickArea rows, string pressOn, string releaseOn, Vector2 releaseAt,
            bool pressIn = true, bool releaseIn = true, int button = 0)
        {
            rows.Observe(EventType.MouseDown, button, pressOn, pressIn, P);
            return rows.Observe(EventType.MouseUp, button, releaseOn, releaseIn, releaseAt);
        }

        [Fact]
        public void PressAndReleaseOnOneRow_IsAClick_EveryTime()
        {
            var rows = new RowClickArea();
            Assert.True(Click(rows, "a", "a", P));
            Assert.True(Click(rows, "a", "a", P + new Vector2(3f, 3f)));
            // One release, one click.
            Assert.False(rows.Observe(EventType.MouseUp, 0, "a", true, P));
        }

        // catches: a row that toggles when the player drags the window by it, on another row's
        // press, on a press among the buttons, or on the right mouse button.
        [Fact]
        public void DragsOtherRowsButtonsAndOtherMouseButtons_AreNoClick()
        {
            var rows = new RowClickArea();
            Assert.False(Click(rows, "a", "a", P + new Vector2(6f, 0f)));
            Assert.False(Click(rows, "a", "b", P));
            Assert.False(Click(rows, "a", "a", P, releaseIn: false));
            Assert.False(Click(rows, "b", "b", P, pressIn: false));
            Assert.False(Click(rows, "a", "a", P, button: 1));
            Assert.False(Click(rows, null, null, P));
        }

        // catches: an old press on the row counting after a later one outside its area.
        [Fact]
        public void APressOutsideTheArea_ForgetsTheRowsOlderPress()
        {
            var rows = new RowClickArea();
            rows.Observe(EventType.MouseDown, 0, "a", true, P);
            Assert.False(Click(rows, "a", "a", P, pressIn: false));
        }

        [Theory]
        [InlineData(5f, 5f, true)]
        [InlineData(250f, 20f, false)]  // the Every cell's controls
        [InlineData(299f, 20f, true)]   // Status, between the two
        [InlineData(450f, 20f, false)]  // Interact
        [InlineData(5f, 61f, false)]    // the row below
        public void InArea_IsTheRowWithoutItsControlCells(float x, float y, bool expected)
        {
            var excluded = new[] { new Rect(200f, 0f, 90f, 60f), new Rect(400f, 0f, 100f, 60f) };
            Assert.Equal(expected, RowClickArea.InArea(new Rect(0f, 0f, 500f, 60f), excluded, 2, new Vector2(x, y)));
            Assert.Equal(y < 60f, RowClickArea.InArea(new Rect(0f, 0f, 500f, 60f), excluded, 0, new Vector2(x, y)));
        }

        // catches: a row whose buttons also open it, or a row left out of the change.
        [Fact]
        public void RouteAndCandidateRows_KeepTheirButtonsOutOfTheClick()
        {
            string code = WindowCode();
            Assert.Matches(new Regex(
                @"DrawIntervalCell\(route, leg\);\s*rowClicks\.Exclude\(\);"), code);
            Assert.Matches(new Regex(
                @"BrokenShortReason\(leg\.Status\) : null, leg\);\s*rowClicks\.Exclude\(\);\s*GUILayout\.EndHorizontal\(\);\s*"
                + @"CaptureRevealRow\(route\);\s*if \(rowClicks\.End\(rowKey\)\)\s*ToggleExpanded\(rowKey, route\.Name\);"), code);
            Assert.Matches(new Regex(
                @"DrawCandidateInteractCell\(candidate, name\);\s*rowClicks\.Exclude\(\);\s*GUILayout\.EndHorizontal\(\);\s*"
                + @"if \(rowClicks\.End\(rowKey\)\)\s*ToggleExpanded\(rowKey, name\);"), code);
        }

        // catches: the next run's line back under a long cargo list, or between the Delivers
        // line and the cargo rows it heads.
        [Fact]
        public void TheNextRunLine_LeadsTheDetails_AndDeliversHeadsTheCargoRows()
        {
            string code = WindowCode();
            Assert.Matches(new Regex(
                @"if \(leg\.NextLine != null\)\s*DetailLine\(leg\.NextLine\);\s*"
                + @"DetailLine\(leg\.DeliversLine \?\? LogisticsRoutePresentation\.FormatDeliversEachRun\(null, null\)\);\s*"
                + @"DrawCargoRows\(route, leg\.CargoRows\);"), code);
        }
    }
}
