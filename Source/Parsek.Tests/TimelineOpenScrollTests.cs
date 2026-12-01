using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Timeline's open scroll: opening the window scrolls the entry list once so the
    /// "now" divider shows with two rows above it. The offset is measured from the drawn
    /// rows (pure <see cref="TimelineWindowUI.ResolveOpenScrollY"/>); arming happens only
    /// on a closed-to-open transition, and the Kerbals cross-link's own target wins over it.
    /// </summary>
    [Collection("Sequential")]
    public class TimelineOpenScrollTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TimelineOpenScrollTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekSettingsPersistence.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekSettingsPersistence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static List<float> Tops(int count, float first = 4f, float step = 24f)
        {
            var tops = new List<float>(count);
            for (int i = 0; i < count; i++) tops.Add(first + i * step);
            return tops;
        }

        [Fact]
        public void ContextRowsIsTwo()
        {
            Assert.Equal(2, TimelineWindowUI.OpenScrollContextRows);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void TwoOrFewerRowsAboveNow_StaysAtTheTop(int rowsAbove)
        {
            Assert.Equal(0f, TimelineWindowUI.ResolveOpenScrollY(Tops(rowsAbove), 2));
        }

        [Fact]
        public void ManyRowsAboveNow_TheRowTwoAboveTheDividerIsFirstInView()
        {
            // Rows 0..9 at 4, 28, ..., 220: the two rows above the divider are rows 8 and 9,
            // so the list starts at row 8's top.
            var tops = Tops(10);
            Assert.Equal(tops[8], TimelineWindowUI.ResolveOpenScrollY(tops, 2));
        }

        [Fact]
        public void UsesMeasuredRowTops_NotAFixedRowHeight()
        {
            // Mixed heights (a wrapped row, a row with buttons): the measured top is used.
            var tops = new List<float> { 4f, 24f, 70f, 92f, 140f };
            Assert.Equal(92f, TimelineWindowUI.ResolveOpenScrollY(tops, 2));
        }

        [Fact]
        public void ThreeRowsAboveNow_ScrollsPastTheFirstRow()
        {
            var tops = Tops(3);
            Assert.Equal(tops[1], TimelineWindowUI.ResolveOpenScrollY(tops, 2));
        }

        [Fact]
        public void NullOrBadInput_StaysAtTheTop()
        {
            Assert.Equal(0f, TimelineWindowUI.ResolveOpenScrollY(null, 2));
            Assert.Equal(0f, TimelineWindowUI.ResolveOpenScrollY(
                new List<float> { 4f, 10f, float.NaN, 50f }, 2));
            Assert.Equal(0f, TimelineWindowUI.ResolveOpenScrollY(
                new List<float> { 4f, 10f, -5f, 50f }, 2));
        }

        [Fact]
        public void ContextBelowOne_ReadsAsOne()
        {
            var tops = Tops(4);
            Assert.Equal(tops[3], TimelineWindowUI.ResolveOpenScrollY(tops, 0));
        }

        [Fact]
        public void OpeningTheWindow_ArmsTheOpenScroll()
        {
            var window = new TimelineWindowUI(null);
            Assert.False(window.OpenScrollPendingForTesting);
            window.IsOpen = true;
            Assert.True(window.OpenScrollPendingForTesting);
            Assert.Contains(logLines, l => l.Contains("[Timeline]") && l.Contains("Open scroll: armed"));
        }

        [Fact]
        public void OpeningAnOpenWindowAgain_DoesNotReArm()
        {
            var window = new TimelineWindowUI(null);
            window.IsOpen = true;
            window.ScrollToRecording("rec-1"); // consumes the pending open scroll
            Assert.False(window.OpenScrollPendingForTesting);
            logLines.Clear();
            window.IsOpen = true;
            Assert.False(window.OpenScrollPendingForTesting);
            Assert.DoesNotContain(logLines, l => l.Contains("Open scroll: armed"));
        }

        [Fact]
        public void ClosingAndReopening_ArmsAgain()
        {
            var window = new TimelineWindowUI(null);
            window.IsOpen = true;
            window.ScrollToRecording("rec-1"); // consumes the first open scroll
            window.IsOpen = false;
            Assert.False(window.IsOpen);
            Assert.False(window.OpenScrollPendingForTesting);
            window.IsOpen = true;
            Assert.True(window.OpenScrollPendingForTesting);
        }

        [Fact]
        public void CrossLink_WinsOverTheOpenScroll()
        {
            var window = new TimelineWindowUI(null);
            window.IsOpen = true;
            window.ScrollToRecording("rec-1");
            Assert.False(window.OpenScrollPendingForTesting);
            Assert.Contains(logLines, l => l.Contains("[Timeline]")
                && l.Contains("recordingId=rec-1") && l.Contains("droppedOpenScroll=True"));
        }

        [Fact]
        public void CrossLinkOpeningAClosedWindow_DoesNotArmTheOpenScroll()
        {
            var window = new TimelineWindowUI(null);
            window.ScrollToRecording("rec-1");
            Assert.True(window.IsOpen);
            Assert.False(window.OpenScrollPendingForTesting);
            Assert.Contains(logLines, l => l.Contains("droppedOpenScroll=False"));
        }
    }
}
