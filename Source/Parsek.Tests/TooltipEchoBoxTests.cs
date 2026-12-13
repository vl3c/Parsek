using System;
using System.IO;
using System.Text.RegularExpressions;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pins the pure decision core of <see cref="TooltipEchoBox"/>, the shared bottom
    /// "hovered control help text" strip.
    ///
    /// <para>The Unity-free decisions: what text to render
    /// (<see cref="TooltipEchoBox.ResolveCapturedText"/> - a window-computed manual
    /// override outranks the generic GUI.tooltip, because a window that resolved its own
    /// hover string has already answered more specifically) and how many lines a strip
    /// reserves (<see cref="TooltipEchoBox.NormalizeLines"/> /
    /// <see cref="TooltipEchoBox.ProbeText"/> - the per-window one-or-two line choice,
    /// clamped so an out-of-range value can only ever produce the taller, safer strip).</para>
    ///
    /// <para>The strip emits the same two controls at the same constant size on every
    /// pass, which is the property that keeps the window height and its bottom row from
    /// moving when the pointer crosses a control. That size is measured from a live
    /// <c>GUI.skin</c> and is pinned in-game by <c>LogisticsTooltipEchoImguiTest</c> and
    /// <c>TooltipEchoWrapSizingImguiTest</c>; the marquee motion is pinned headlessly in
    /// <see cref="TooltipMarqueeTests"/>.</para>
    /// </summary>
    public class TooltipEchoBoxTests
    {
        [Fact]
        public void ResolveCapturedText_ManualOverrideWins()
        {
            Assert.Equal("clamped to 8 ghosts",
                TooltipEchoBox.ResolveCapturedText("clamped to 8 ghosts", "generic row tooltip"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ResolveCapturedText_NoOverride_FallsBackToGuiTooltip(string manualOverride)
        {
            Assert.Equal("generic row tooltip",
                TooltipEchoBox.ResolveCapturedText(manualOverride, "generic row tooltip"));
        }

        [Fact]
        public void ResolveCapturedText_NeitherPresent_IsEmptyNotNull()
        {
            // The strip always draws, so an absent tooltip must resolve to the empty
            // string a GUILayout.Label can render, never to null.
            Assert.Equal(string.Empty, TooltipEchoBox.ResolveCapturedText(null, null));
            Assert.Equal(string.Empty, TooltipEchoBox.ResolveCapturedText("", null));
            Assert.Equal(string.Empty, TooltipEchoBox.ResolveCapturedText(null, ""));
        }

        // ------------------------------------------------------------------
        // Strip height (one or two lines)
        // ------------------------------------------------------------------

        // catches: a host typo constructing its strip with a bogus line count - the
        // clamp must fall back to the TALLER (safer, two-line) strip, never invent
        // a third height.
        [Theory]
        [InlineData(TooltipEchoBox.SingleLine, TooltipEchoBox.SingleLine)]
        [InlineData(TooltipEchoBox.DoubleLine, TooltipEchoBox.DoubleLine)]
        [InlineData(0, TooltipEchoBox.DoubleLine)]
        [InlineData(-3, TooltipEchoBox.DoubleLine)]
        [InlineData(99, TooltipEchoBox.DoubleLine)]
        public void NormalizeLines_OnlyOneOrTwo_OtherwiseTaller(int requested, int expected)
        {
            Assert.Equal(expected, TooltipEchoBox.NormalizeLines(requested));
        }

        // catches: the probe text drifting apart from the line count it measures -
        // a one-line strip must measure ONE "Ay" line, a two-line strip exactly two.
        [Fact]
        public void ProbeText_MatchesTheStripHeight()
        {
            Assert.Equal("Ay", TooltipEchoBox.ProbeText(TooltipEchoBox.SingleLine));
            Assert.Equal("Ay\nAy", TooltipEchoBox.ProbeText(TooltipEchoBox.DoubleLine));
            // The clamp applies here too: a bogus count measures the two-line probe,
            // matching what NormalizeLines-fed construction would reserve.
            Assert.Equal("Ay\nAy", TooltipEchoBox.ProbeText(0));
        }

        // catches: an opted-in strip painting its empty box (the Route Trim window's stray
        // box above its buttons), or the opt-in hiding a strip that holds text, or the
        // default strip losing its permanent frame.
        [Theory]
        [InlineData(false, "", true)]
        [InlineData(false, null, true)]
        [InlineData(false, "help", true)]
        [InlineData(true, "", false)]
        [InlineData(true, null, false)]
        [InlineData(true, "help", true)]
        public void ShouldDrawFrame_HidesOnlyAnEmptyOptedInStrip(bool hide, string text, bool expected)
        {
            Assert.Equal(expected, TooltipEchoBox.ShouldDrawFrame(hide, text));
        }

        // catches: the hidden frame changing the strip's control shape. The empty-frame
        // style must be swapped into the same wrapped label call (same height and width
        // options), never drawn as a separate or skipped control.
        [Fact]
        public void EmptyFrame_IsAStyleSwapInsideTheOneWrappedLabel()
        {
            string draw = ReadDrawBody();
            int swap = draw.IndexOf("ShouldDrawFrame(HideEmptyFrame, text) ? wrappedTooltipStyle : emptyFrameStyle",
                StringComparison.Ordinal);
            Assert.True(swap >= 0, "the wrapped label does not swap in emptyFrameStyle");
            int close = draw.IndexOf(");", swap, StringComparison.Ordinal);
            string call = draw.Substring(swap, close - swap);
            Assert.Contains("GUILayout.Height(fixedStripHeight)", call);
            Assert.Contains("GUILayout.ExpandWidth(true)", call);
            Assert.Equal(2, Regex.Matches(draw, @"GUILayout\.Label\(").Count);
        }

        private static string ReadDrawBody()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = File.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "UI", "TooltipEchoBox.cs"));
            src = Regex.Replace(src, @"//[^\n]*", "");
            int start = src.IndexOf("internal void Draw(", StringComparison.Ordinal);
            Assert.True(start >= 0, "TooltipEchoBox.Draw not found");
            int end = src.IndexOf("private float AdvanceScroll(", start, StringComparison.Ordinal);
            Assert.True(end > start, "TooltipEchoBox.AdvanceScroll not found after Draw");
            return src.Substring(start, end - start);
        }

        // catches: the marquee label pinning GUILayout.Width to the measured strip width.
        // A vertical layout group adds a fixed-width child's margins on top of its own
        // padding, so the pinned width asked for 8 px (the stock box margins) more than the
        // window had, and the window grew 8 px on every hover of an overflowing tooltip
        // (the Missions window's long event-chain hover). The marquee label must stretch
        // with a zero minimum width instead, so its text never sizes the window.
        [Fact]
        public void MarqueeLabel_StretchesWithZeroMinWidth_NeverPinsTheMeasuredWidth()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = File.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "UI", "TooltipEchoBox.cs"));
            src = Regex.Replace(src, @"//[^\n]*", "");

            int start = src.IndexOf("internal void Draw(", StringComparison.Ordinal);
            Assert.True(start >= 0, "TooltipEchoBox.Draw not found");
            int end = src.IndexOf("private float AdvanceScroll(", start, StringComparison.Ordinal);
            Assert.True(end > start, "TooltipEchoBox.AdvanceScroll not found after Draw");
            string draw = src.Substring(start, end - start);

            int marquee = draw.IndexOf("nowrapScrollStyle,", StringComparison.Ordinal);
            Assert.True(marquee >= 0, "marquee label (nowrapScrollStyle) not found in Draw");
            int close = draw.IndexOf(");", marquee, StringComparison.Ordinal);
            string call = draw.Substring(marquee, close - marquee);

            Assert.DoesNotContain("GUILayout.Width(", call);
            Assert.Contains("GUILayout.ExpandWidth(true)", call);
            Assert.Contains("GUILayout.MinWidth(0f)", call);
            Assert.DoesNotContain("GUILayout.Width(", draw);
        }
    }
}
